# Disaster Recovery

State lives in three Docker volumes — `postgres-data` (all tickets/configuration), `minio-data` (attachments), `caddy-data` (TLS certificates, recreatable) — plus the `.env` file. With current backups of the first two and a copy of `.env`, the whole system can be rebuilt from scratch in minutes.

**Prerequisite for everything below: working backups** (`scripts/backup-postgres.sh`, `scripts/backup-minio.sh`, run daily, copied off-server; keep `.env` in your secret manager). Test a restore quarterly.

## Scenario: application/server failure (host still intact)
`docker compose -f docker-compose.production.yml up -d` recreates containers against the existing volumes. Nothing is lost; migrations re-verify on start.

## Scenario: lost Docker host
1. Provision a new Docker host; point DNS at it.
2. Clone the repository, restore `.env` from your secret store.
3. `docker compose -f docker-compose.production.yml up -d --build` (fresh empty volumes; migrations create the schema).
4. `./scripts/restore-postgres.sh <latest-dump>`.
5. Restore attachments into MinIO: `docker run --rm --network <project>_default -v /path/to/backup:/backup -e MC_HOST_dst=http://USER:PASS@minio:9000 minio/mc mirror /backup dst/supportdesk-attachments`.
6. Restart web+worker; verify `/health/ready`, sign-in, and Mailboxes → Test Connection. Caddy obtains a fresh certificate automatically.

## Scenario: database corruption
1. `docker compose stop supportdesk-web supportdesk-worker` (stop writers).
2. Restore the last good dump with `./scripts/restore-postgres.sh`.
3. Start the apps. Emails that arrived after the backup are **not lost**: the delta reconciliation re-fetches recent inbox messages, and idempotent ingestion recreates missing tickets/messages (dedupe prevents doubles for anything already restored).

## Scenario: object-storage failure
Database and tickets are unaffected; attachment downloads fail. Recreate the bucket (compose `minio-init` does it) and mirror the attachment backup back. Attachments received after the last backup are gone from storage but their emails remain in the mailbox for manual recovery.

## Scenario: expired/compromised Graph credentials
Symptoms: mail stops flowing, Mailboxes screen shows failures, `/health/ready` still OK (config present). Create a new client secret in Entra, update `.env`, `docker compose up -d supportdesk-web supportdesk-worker`. Reconciliation catches up on everything received while credentials were dead — no email is lost (it stayed in the mailbox).

## Scenario: mailbox integration failure (Graph outage, broken subscription)
No action usually required: webhook mode falls back to periodic delta reconciliation automatically, and subscriptions are recreated when Graph returns. For a long outage, mail simply queues in the mailbox and is ingested on recovery. Use Admin → Mailboxes → Synchronize Now to force a sweep.

## Recovery objectives
With daily backups: RPO ≤ 24h for configuration/history (effectively near-zero for email-borne tickets thanks to mailbox reconciliation), RTO ≈ 30–60 minutes for a full host rebuild.
