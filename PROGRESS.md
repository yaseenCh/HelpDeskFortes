# PROGRESS

## Phase log

| Phase | Scope | Status |
|---|---|---|
| 1 | Solution bootstrap, projects, references, packages | ✅ |
| 2 | Domain: entities, state machine, business-hours math + unit tests | ✅ |
| 3 | Database: EF Core model, PostgreSQL, InitialCreate migration, seeding | ✅ |
| 4 | AuthN/AuthZ: Entra OIDC, development login, roles, team permissions | ✅ |
| 5 | Core ticketing: list/detail/create/assign/status/priority/notes/history | ✅ |
| 6 | Microsoft Graph: REST client, shared mailbox, threading, CC, attachments, idempotency | ✅ |
| 7 | Worker: polling/reconciliation, jobs, subscription renewal, auto-close, retries | ✅ |
| 8 | Routing: admin rules, engine, seeded SAP keyword rules, audit | ✅ |
| 9 | SLA: policies, calendars/holidays, pause, breach monitor | ✅ |
| 10 | Dashboard + 14 reports + CSV/Excel export | ✅ |
| 11 | Administration area (11 screens incl. mailbox/email-processing/audit) | ✅ |
| 12 | Security hardening: sanitization, tokens, headers/CSP, rate limits, secret scan | ✅ |
| 13 | Docker production deployment: Dockerfiles, compose, Caddy, persistence | ✅ |
| 14 | CI/CD: GitHub Actions (build → tests → integration → E2E → images) | ✅ |
| 15 | End-to-end testing: Playwright suite green | ✅ |
| 16 | Documentation + final verification | ✅ |

## Test status (last full run)

- Unit tests: **68 passed / 0 failed**
- Integration tests (Testcontainers PostgreSQL, incl. the 10 mandated email acceptance scenarios): **29 passed / 0 failed**
- E2E tests (Playwright): **6 passed / 0 failed**
- Docker images `supportdesk-web` / `supportdesk-worker`: build OK; production compose stack verified locally.

## Unresolved / follow-up items

- External setup only (credentials/infrastructure): Entra app registrations, shared mailbox, DNS/TLS domain, production server — see docs/MICROSOFT-365-SETUP.md and the final report.
- Optional enhancements deliberately out of MVP scope: real malware scanner behind `IMalwareScanner`, AI classifier behind `ITicketClassificationService`, Azure Blob `IFileStorage` implementation.
- ADR-013: a divergent stack preference (React / Azure SQL / Bicep) was noted mid-project; delivered per the binding specification, Bicep sample provided under `deploy/azure/`.
