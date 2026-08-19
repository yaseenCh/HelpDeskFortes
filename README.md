# 🎫 SupportDesk

<p>
  <a href="https://github.com/yaseenCh/HelpDeskFortes/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/yaseenCh/HelpDeskFortes/actions/workflows/ci.yml/badge.svg"></a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white">
  <img alt="Blazor" src="https://img.shields.io/badge/Blazor-Web%20App-512BD4?logo=blazor&logoColor=white">
  <img alt="PostgreSQL" src="https://img.shields.io/badge/PostgreSQL-16-4169E1?logo=postgresql&logoColor=white">
  <img alt="Docker" src="https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white">
  <img alt="Playwright" src="https://img.shields.io/badge/E2E-Playwright-2EAD33?logo=playwright&logoColor=white">
  <img alt="Tests" src="https://img.shields.io/badge/tests-103%20passing-brightgreen">
</p>

A complete, production-ready support desk / helpdesk web application built with **.NET 10**, **Blazor**, and **PostgreSQL** — a self-hosted Zendesk replacement centered on a Microsoft 365 shared mailbox.

<p align="center">
  <img src="docs/screenshots/dashboard.png" alt="SupportDesk dashboard" width="49%">
  <img src="docs/screenshots/ticket-detail.png" alt="Ticket detail with email timeline" width="49%">
</p>
<p align="center">
  <img src="docs/screenshots/tickets.png" alt="Ticket queue" width="49%">
  <img src="docs/screenshots/reports.png" alt="Reports with CSV/Excel export" width="49%">
</p>

Employees email `support@company.com`; SupportDesk turns every email into a ticket, routes it to the right SAP team, keeps the whole conversation (replies, Reply All, CC, attachments) on one ticket, tracks SLAs against business hours, and gives consultants and administrators a fast, professional web UI.

## Feature highlights

- **Email-first workflow** via Microsoft Graph: incoming email creates tickets, replies thread onto the same ticket (In-Reply-To / References / ticket marker / conversation correlation), true To/CC handling, attachments, automatic acknowledgements, mail-loop protection.
- **Ticket lifecycle**: New → Open → Pending Customer / Pending Internal → Resolved → Closed with a strict state machine, auto-reopen on customer reply, configurable auto-close, secure customer "mark as resolved" links (customers can never Close).
- **Teams & routing**: five seeded SAP teams (FICO, SD, MM, HCM, Technical), database-driven routing rules, team-level authorization enforced server-side.
- **SLA**: policies by team/priority, business-hours calendars with holidays and timezones, first-response and resolution tracking, pause while Pending Customer, breach detection.
- **Operations**: dashboard with KPIs and charts, 14 reports with CSV/Excel export, full-text search, audit log, optimistic concurrency, durable PostgreSQL-backed background jobs, health checks, OpenTelemetry.
- **Cloud-neutral**: runs anywhere Docker runs (Hetzner, AWS, Azure, DigitalOcean, on-prem). Microsoft 365 is reached only through the Graph API; no Azure-hosting SDK anywhere in Domain/Application.

## Architecture

Modular monolith with strict dependency flow:

```
Domain  <-  Application  <-  Infrastructure  <-  Web / Worker
```

| Project | Responsibility |
|---|---|
| `SupportDesk.Domain` | Entities, ticket state machine, business-hours calculation. No external dependencies. |
| `SupportDesk.Application` | Use cases (ticketing, email ingestion, SLA, routing, reports) against abstractions (`IEmailProvider`, `IFileStorage`, `IClock`, `ICurrentUser`, …). |
| `SupportDesk.Infrastructure` | EF Core + PostgreSQL, Microsoft Graph REST client, S3/local file storage, Excel export, job queue. |
| `SupportDesk.Web` | Blazor Web App (interactive server), Entra ID / development auth, JSON API, Graph webhook, health checks. |
| `SupportDesk.Worker` | Mailbox polling & reconciliation, Graph subscription renewal, job processing, SLA monitoring, auto-close, cleanup. |

See [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/DATABASE.md](docs/DATABASE.md) and [docs/DECISIONS.md](docs/DECISIONS.md).

## Repository structure

```
src/                  application projects (Domain, Application, Infrastructure, Web, Worker)
tests/                unit, integration (Testcontainers) and E2E (Playwright) tests
deploy/docker         Caddyfile and deployment notes
deploy/hetzner        Hetzner deployment guide
deploy/azure          Azure deployment guide (+ Bicep sample)
deploy/onprem         on-premises (VMware/Hyper-V) guide
docs/                 architecture, admin/consultant guides, runbook, security, DR
scripts/              backup/restore and secret-scan scripts
```

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Docker + Docker Compose (for PostgreSQL/MinIO and production deployment)

## Local development

```bash
# 1. Start PostgreSQL + MinIO
docker compose up -d

# 2. Build & test
dotnet restore
dotnet build
dotnet test

# 3. Run the web app (Development environment: development login, sample data seeded)
dotnet run --project src/SupportDesk.Web

# Optional: run the background worker in a second terminal
dotnet run --project src/SupportDesk.Worker
```

Open the printed URL and sign in with email + password on the login screen. Seeded accounts (initial password `ChangeMe@123` — change it via **Administration → Consultants**):

| Account | Role / team |
|---|---|
| `admin@systemsltd.com` | Administrator |
| `syed.ahsanali@systemsltd.com` (Ahsan Ali) | Consultant — SAP FICO |
| `zeeshan.azhar@systemsltd.com` (Zeeshan Azhar) | Consultant — SAP SD |
| `kabir.tareen@systemsltd.com` (Kabir Khan) | Consultant — SAP MM |

Authentication modes (`Auth:Mode`): **`Local`** (default — email/password against the user table, PBKDF2 hashes), **`Entra`** (Microsoft Entra ID OIDC), **`Development`** (seeded-user quick login; refused outside the Development environment).

Development seeds: the 5 SAP teams, routing rules, SLA policies, business calendar (Mon–Fri 08:00–17:00 Asia/Dubai), email templates, one admin and five consultants. No fake tickets are ever seeded in production.

### Email in development

Without Microsoft Graph credentials the app uses an inert development email transport: outgoing mail is logged, nothing external is contacted, and `/admin/mailboxes` shows Graph as unconfigured. Configure real Graph credentials (see below) to integrate a real shared mailbox — including in development, where `EmailProcessing:Mode=Polling` avoids needing a public webhook.

## Configuration

Strongly-typed options validated at startup; see `src/SupportDesk.Web/appsettings.json` for the full shape. Key settings:

| Section | Purpose |
|---|---|
| `ConnectionStrings:DefaultConnection` | PostgreSQL connection string |
| `Auth` | `Mode` = `Entra` (production) or `Development`; Entra tenant/client for OIDC login |
| `MicrosoftGraph` | App-registration credentials + webhook `NotificationUrl` |
| `Mailbox:SupportMailbox` | Shared mailbox address (seeded as default mailbox) |
| `EmailProcessing:Mode` | `Polling` (default) or `GraphWebhook` |
| `Storage` | `Local` or `S3` (MinIO/AWS S3/Hetzner Object Storage) |
| `Ticketing` | Ticket prefix, auto-close days, reopen-closed behavior, acknowledgement |
| `Security` | Token signing key, attachment limits, public base URL |

Secrets: use `dotnet user-secrets` / environment variables in development and environment variables / Docker secrets in production. Nothing secret is committed — see `.env.example`.

## Microsoft 365 / Entra setup

Step-by-step instructions (shared mailbox, app registration, Graph permissions, webhook, troubleshooting): [docs/MICROSOFT-365-SETUP.md](docs/MICROSOFT-365-SETUP.md).

## Tests

```bash
dotnet test tests/SupportDesk.UnitTests           # state machine, SLA math, routing, tokens…
dotnet test tests/SupportDesk.IntegrationTests    # real PostgreSQL via Testcontainers, incl. 10 email acceptance scenarios
dotnet test tests/SupportDesk.E2ETests            # Playwright browser tests against the real app
```

Integration and E2E tests start their own PostgreSQL containers; Docker must be running. E2E uses Playwright Chromium (`playwright install chromium` if not present).

## Production deployment (Docker Compose)

```bash
cp .env.example .env        # fill in domain, passwords, Entra/Graph credentials
docker compose -f docker-compose.production.yml up -d --build
```

This starts Caddy (automatic HTTPS), the web app, the worker, PostgreSQL and MinIO with persistent volumes. Migrations are applied automatically at startup (never destructive). Details, upgrade and rollback: [docs/PRODUCTION-RUNBOOK.md](docs/PRODUCTION-RUNBOOK.md); backup/restore: `scripts/` + [docs/DISASTER-RECOVERY.md](docs/DISASTER-RECOVERY.md).

## Health & observability

- `GET /health/live` — process liveness.
- `GET /health/ready` — PostgreSQL, object storage, Graph configuration, worker heartbeat.
- OpenTelemetry traces/metrics; set `OTEL_EXPORTER_OTLP_ENDPOINT` to export.

## Troubleshooting

| Symptom | Check |
|---|---|
| App fails to start with Auth error | `Auth:Mode=Entra` requires `TenantId`/`ClientId`; use `Development` mode locally |
| `/health/ready` degraded: Graph | `MicrosoftGraph` credentials unset — email integration disabled by design |
| `/health/ready` degraded: worker | worker container not running or cannot reach the database |
| No tickets from email | Admin → Mailboxes → *Test Connection* / *Synchronize Now*; Admin → Email Processing for failures |
| Login loop in production | cookie requires HTTPS; ensure the proxy forwards `X-Forwarded-Proto` (Caddy config provided does) |

More: [docs/PRODUCTION-RUNBOOK.md](docs/PRODUCTION-RUNBOOK.md), [docs/ADMIN-GUIDE.md](docs/ADMIN-GUIDE.md), [docs/CONSULTANT-GUIDE.md](docs/CONSULTANT-GUIDE.md), [docs/SECURITY.md](docs/SECURITY.md).
