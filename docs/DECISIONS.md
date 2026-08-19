# Architecture Decision Records

## ADR-001 — Modular monolith
One solution, five projects, strict inward dependencies (Domain ← Application ← Infrastructure ← Web/Worker). At ~25 users and 5 consultants, microservices, Kafka, Redis, Elasticsearch and event sourcing would add operational cost with no benefit. The layering keeps a later split possible.

## ADR-002 — PostgreSQL
Cheap, portable, excellent EF Core support (Npgsql), runs identically in Docker on any host. SQL Server was rejected for cost/portability. `xmin` provides free optimistic concurrency tokens.

## ADR-003 — Blazor Web App (interactive server)
Single .NET stack, no Node.js, server-side rendering plus interactive circuits; Bootstrap 5 is vendored into `wwwroot` (no CDN dependency at runtime). Chosen per the product requirement of a complete .NET web application; a React front end would introduce a second toolchain the team does not need.

## ADR-004 — Microsoft Graph via a thin REST client
`IEmailProvider` is the only surface business logic sees. The implementation calls the Graph REST API directly over `HttpClient` with a client-credentials token provider, rather than the large `Microsoft.Graph` SDK: fewer dependencies, fully controllable requests, trivially fakeable in tests, no Azure-hosting SDK anywhere. Replies use `createReply` so Exchange preserves threading headers; draft ids are read before send to capture `internetMessageId`/`conversationId`.

## ADR-005 — Docker & Docker Compose as the deployment baseline
Multi-stage Dockerfiles (non-root runtime), one production compose file with Caddy for automatic HTTPS. Works on any ordinary Docker-capable host; nothing assumes a specific cloud.

## ADR-006 — Object storage abstraction
`IFileStorage` with `LocalFileStorage` and `S3CompatibleFileStorage` (AWS SDK S3 wire protocol → MinIO, AWS S3, Hetzner Object Storage). Attachment bytes never enter PostgreSQL. Azure Blob can be added as another implementation without touching application code.

## ADR-007 — Database-backed background jobs (no Hangfire/Redis)
A `BackgroundJobs` table with optimistic claiming (`Pending→Running` via conditional update), exponential backoff and dedup keys. Jobs survive restarts and are visible/debuggable with plain SQL. Hangfire was rejected as an extra dependency plus dashboard surface for a queue with tiny volume; the worker's hosted services cover scheduling.

## ADR-008 — `IApplicationDbContext` with EF Core in the Application layer
The Application layer depends on EF Core's provider-neutral `DbSet`/LINQ API through an interface, instead of hand-rolled repositories. This keeps queries expressive and testable (the integration suite runs them against real PostgreSQL) while PostgreSQL specifics (Npgsql, `xmin`, migrations) stay in Infrastructure. A pragmatic, widely used trade-off.

## ADR-009 — Email threading algorithm
Match priority: `In-Reply-To` → `References` chain → existing `InternetMessageId` (duplicate) → ticket-number marker in subject → Graph `conversationId` restricted to the same mailbox **and** a sender already participating in the ticket → otherwise new ticket. Subject text alone never merges tickets. Outgoing subjects carry `[SUP-YYYY-NNNNNN]` as an extra fallback.

## ADR-010 — Secure customer actions via signed single-use tokens
"Mark as resolved" links carry an HMAC-SHA256-signed token; only its SHA-256 hash is stored, tokens expire and are single-use, and the action is restricted to Resolve (customers can never Close). No customer accounts are required.

## ADR-011 — SLA in business minutes with pause support
SLA targets are business minutes evaluated against the team's calendar (timezone, weekday windows, holidays); UTC everywhere in storage. `PauseSlaWhenPendingCustomer` stops the resolution clock while waiting on the customer; on resume, the due time is shifted by the paused business minutes. First-run mailbox sync imports only the last 24h so onboarding an old mailbox doesn't create historical tickets.

## ADR-012 — Development authentication
`Auth:Mode=Development` provides a seeded-user login page. It throws at startup outside the `Development` environment, so it can never be enabled in production. Production uses Microsoft Entra ID via standard OpenID Connect (`Microsoft.AspNetCore.Authentication.OpenIdConnect`; no hosting-specific SDK). Admin rights come from the `SupportDesk.Admin` app-role claim (configurable).

## ADR-013 — Received note on an alternative stack (React / Azure SQL / Bicep)
During implementation a stack preference table was received (React+TypeScript front end, T-SQL on Azure SQL, Bicep, Playwright-TS). It directly conflicts with this project's binding requirements (§6 no React/Node, §10 PostgreSQL not SQL Server, §5 cloud-neutral baseline), so the delivered system follows the master specification. Where compatible, the preferences are honored: C#/ASP.NET Core backend, YAML CI/CD (GitHub Actions), Playwright UI tests, .NET test frameworks, and a Bicep sample under `deploy/azure/` for teams standardizing on Azure infrastructure. A stack migration would be a separate project decision.
