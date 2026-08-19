# SupportDesk Architecture

## System context

```mermaid
flowchart LR
    E[Employee] -- email --> M[(Microsoft 365\nshared mailbox)]
    M -- Graph API\nwebhook + delta sync --> SD[SupportDesk]
    C[Consultant / Admin] -- browser (Blazor) --> SD
    SD -- outgoing mail\nGraph sendMail/createReply --> M
    SD --- PG[(PostgreSQL)]
    SD --- S3[(S3-compatible storage\nMinIO / S3 / Hetzner)]
    IDP[Microsoft Entra ID] -- OpenID Connect --> SD
```

## Component architecture

Modular monolith; dependencies point inward only:

```mermaid
flowchart TB
    subgraph Hosts
        Web[SupportDesk.Web\nBlazor + API + webhook]
        Worker[SupportDesk.Worker\nbackground processing]
    end
    Infra[SupportDesk.Infrastructure\nEF Core/Npgsql · Graph REST client · S3/local storage · jobs · Excel]
    App[SupportDesk.Application\nservices + abstractions + options]
    Domain[SupportDesk.Domain\nentities · state machine · business-hours math]

    Web --> Infra
    Worker --> Infra
    Infra --> App
    App --> Domain
```

Key abstractions the Application layer depends on (implemented in Infrastructure):
`IEmailProvider`, `IGraphSubscriptionManager`, `IFileStorage`, `IMalwareScanner`,
`ITicketNumberGenerator`, `IHtmlSanitizerService`, `IBackgroundJobService`, `IClock`,
`ICurrentUser`, `ITicketClassificationService`, `IExcelExporter`, `IApplicationDbContext`.

The Domain has **no** package references; the Application references EF Core's
provider-neutral API only (see ADR-008). Nothing in Domain/Application knows about
PostgreSQL, Microsoft Graph, Docker, MinIO, Azure, AWS or HTTP.

## Request flow (consultant reply)

```mermaid
sequenceDiagram
    participant B as Browser (Blazor circuit)
    participant TS as TicketService
    participant EP as IEmailProvider (Graph)
    participant DB as PostgreSQL
    B->>TS: ReplyAsync(ticket, body, cc, attachments, newStatus)
    TS->>DB: load ticket (+SLA, participants), verify team access & row version
    TS->>EP: createReply → patch subject/body/recipients → attach files → send
    EP-->>TS: providerMessageId, internetMessageId, conversationId
    TS->>DB: store outgoing TicketMessage + recipients + attachments,\nfirst-response SLA, optional status transition, audit — one transaction
    TS-->>B: updated timeline
```

## Email ingestion flow

Both ingestion paths funnel into the same idempotent `EmailIngestionService`:

```mermaid
flowchart TB
    subgraph Production [GraphWebhook mode]
        G[Graph change notification] --> WH[Webhook endpoint\nvalidate clientState, fast 202]
        WH --> J[(BackgroundJobs table)]
        J --> W[Worker JobProcessor]
    end
    subgraph Dev/Fallback [Polling / reconciliation]
        T[Timer] --> DS[Delta sync per mailbox\npersisted delta link]
    end
    W --> ING[EmailIngestionService]
    DS --> ING
    ING --> DUP{Duplicate?\nGraphMessageId / InternetMessageId}
    DUP -- yes --> LOG[(EmailProcessingLogs)]
    DUP -- no --> AUTO{Automated mail?\nAuto-Submitted, bounce, OOF}
    AUTO -- yes --> LOG
    AUTO -- no --> MATCH{Thread match?}
    MATCH -- "In-Reply-To → References →\nticket marker → conversation id" --> APPEND[Append message\nauto-reopen, CC/participants]
    MATCH -- none --> NEW[Create ticket\nroute → SLA → acknowledge]
```

Threading never merges unrelated mail on subject alone; Graph conversation
correlation additionally requires the sender to already participate in the ticket.

## Data model overview

Aggregates: **Ticket** (messages, recipients, participants, attachments, status/assignment/priority history, SLA snapshot, tags) · **SupportTeam** (members, mailbox, calendar) · **RoutingRule** (conditions) · **SlaPolicy** · **BusinessCalendar** (hours, holidays) · **EmailMailbox** (subscriptions, sync state, processing log) · **User/Role** · cross-cutting: AuditLogs, BackgroundJobs, SecureActionTokens, SystemSettings, EmailTemplates. Full schema: [DATABASE.md](DATABASE.md).

## Security boundaries

- Browser ⇄ Web: cookie auth (Entra OIDC or dev-only login), HTTPS, CSRF protection, security headers/CSP, rate limiting.
- Webhook: anonymous but validated by per-subscription `clientState` secret; does no processing inline.
- Customer resolve links: single-use HMAC-signed tokens (hash-only storage); can only Resolve.
- Team-level authorization is applied inside Application services (never only in the UI).
- Incoming email HTML is sanitized before storage/rendering; attachments are validated, stored outside the database and served download-only.

## Background processing

The worker runs independent hosted services: mailbox polling/reconciliation, durable job processing (optimistic claim, exponential backoff), Graph subscription renewal, SLA breach monitoring + heartbeat, and maintenance (auto-close, failed-email retry, token cleanup). Jobs live in PostgreSQL and survive restarts; every operation is idempotent so webhook + reconciliation overlap is harmless.

## Deployment architecture

```mermaid
flowchart TB
    I[Internet] --> Caddy[Caddy\nautomatic HTTPS]
    Caddy --> WebC[supportdesk-web]
    WebC --> PGC[(postgres volume)]
    WebC --> MinIO[(minio volume)]
    WorkerC[supportdesk-worker] --> PGC
    WorkerC --> MinIO
    WebC -. Graph API .-> M365[Microsoft 365]
    WorkerC -. Graph API .-> M365
```

The same containers run unchanged on any Docker host (Hetzner, AWS, Azure, DigitalOcean, on-prem VMware/Hyper-V). Provider notes live under `deploy/`.
