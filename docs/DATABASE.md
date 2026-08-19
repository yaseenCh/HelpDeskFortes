# SupportDesk Database

PostgreSQL, managed exclusively through EF Core migrations (`src/SupportDesk.Infrastructure/Migrations`). All timestamps are `timestamptz` (UTC, `DateTimeOffset`). GUID primary keys everywhere; the user-facing ticket identifier is the unique `TicketNumber` (`SUP-2026-000001`).

## Conventions

- **Audit columns** (`CreatedAtUtc`, `CreatedBy`, `ModifiedAtUtc`, `ModifiedBy`) on all master data and tickets.
- **Soft delete** (`IsDeleted`, `DeletedAtUtc`, `DeletedBy`) on Users, SupportTeams, RoutingRules, SlaPolicies, EmailMailboxes and TicketAttachments. Ticket communications are never deleted, soft or hard; queries filter soft-deleted rows explicitly (no global query filters — predictable SQL).
- **Optimistic concurrency**: `Tickets` maps PostgreSQL's `xmin` system column as its row version; stale writes surface as HTTP 409 / a friendly conflict message.

## Tables

### Identity & teams
| Table | Notes |
|---|---|
| `Users` | Internal consultants/admins. Unique `Email`; `ExternalObjectId` = Entra oid. Requesters are *not* users. |
| `Roles`, `UserRoles` | `Admin`, `Consultant`; many-to-many with composite PK. |
| `SupportTeams` | Unique `Name`; optional mailbox and business calendar override. |
| `SupportTeamMembers` | Composite PK (team, user); drives team-level authorization. |

### Tickets
| Table | Notes |
|---|---|
| `Tickets` | Status/priority enums, requester, team, assignee, mailbox, first-response/resolved/closed timestamps, `LastCustomerActivityAtUtc` (auto-close basis), `PreviousTicketId` (closed-ticket follow-ups), `ReopenCount`, xmin row version. Indexes: unique `TicketNumber`; `Status`; `(SupportTeamId, Status)`; `AssignedToUserId`; `RequesterEmail`; `CreatedAtUtc`; `LastActivityAtUtc`. |
| `TicketMessages` | Incoming / outgoing / internal note. Raw + sanitized HTML + plain text, RFC-5322 ids (`InternetMessageId`, `InReplyTo`, `References`), Graph ids. **Unique `(MailboxId, GraphMessageId)`** enforces ingestion idempotency; indexes on `InternetMessageId`, `GraphConversationId`, `TicketId`. |
| `TicketMessageRecipients` | To/Cc/Bcc per message — true CC storage. |
| `TicketParticipants` | Requester + CC people per ticket; unique `(TicketId, Email)`. |
| `TicketAttachments` | Metadata + `StorageKey` into IFileStorage; binaries never in the DB; scan status field for future malware scanning. |
| `TicketStatusHistory` / `TicketAssignmentHistory` / `TicketPriorityHistory` | Complete immutable change history. |
| `Tags`, `TicketTags` | Unique tag names; composite-PK join. |

### Routing & SLA
| Table | Notes |
|---|---|
| `RoutingRules`, `RoutingRuleConditions` | Priority-ordered; conditions ANDed (field × operator × value; `ContainsAny` uses `;`-separated lists). |
| `SlaPolicies` | Optional team and/or priority scope; business-minute targets; most specific wins. |
| `TicketSla` | 1:1 snapshot per ticket: due/actual timestamps, breach flags, pause bookkeeping (`PausedAtUtc`, `TotalPausedMinutes`). Indexed due dates for breach sweeps. |
| `BusinessCalendars`, `BusinessHours`, `BusinessHolidays` | IANA timezone, per-weekday windows (unique per day), holiday dates (unique per calendar). |

### Email integration
| Table | Notes |
|---|---|
| `EmailMailboxes` | Shared mailboxes; unique address; last sync/in/out timestamps for the admin screen. |
| `EmailSubscriptions` | Graph subscription id (unique), `ClientState` secret, expiry, renewal bookkeeping. |
| `EmailSyncStates` | Persisted delta link per mailbox/folder; unique `(MailboxId, FolderName)`. |
| `EmailProcessingLogs` | One row per seen message — idempotency + admin diagnostics; unique `(MailboxId, GraphMessageId)`; status Pending/Processed/Duplicate/IgnoredAutomated/Failed with attempts and next-retry. |
| `EmailTemplates` | Keyed templates (`Acknowledgement`, `ResolvedNotification`, …) with `{{Variable}}` placeholders. |

### System
| Table | Notes |
|---|---|
| `SecureActionTokens` | SHA-256 hash of customer action tokens (never plaintext), action type, expiry, single-use timestamp. |
| `AuditLogs` | Actor/action/entity/old/new/trace id; indexed by timestamp and entity. |
| `BackgroundJobs` | Durable queue: type, JSON payload, status, attempts, `RunAtUtc`, `DedupKey` (unique among pending). |
| `SystemSettings` | Runtime-editable settings overriding configured defaults. |
| `TicketSequences` | Per-year counters behind concurrency-safe ticket numbers (`INSERT … ON CONFLICT … RETURNING`). |

## Migrations

- Applied automatically at startup when `Database:ApplyMigrationsAtStartup=true` (default); both web and worker apply them idempotently, never destructively — the database is never dropped or recreated automatically.
- Add a migration: `dotnet ef migrations add <Name> --project src/SupportDesk.Infrastructure --startup-project src/SupportDesk.Infrastructure`.
- Rollback strategy: roll back the *application* first (previous image), then, only if the schema change is incompatible, `dotnet ef database update <PreviousMigration>` against the database, or restore from backup (see PRODUCTION-RUNBOOK.md). Prefer additive, backwards-compatible migrations.
