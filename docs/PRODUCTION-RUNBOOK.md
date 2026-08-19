# SupportDesk Production Runbook

Baseline: an ordinary Ubuntu Docker host running `docker-compose.production.yml` (Caddy, web, worker, PostgreSQL, MinIO).

## Deployment

```bash
git clone <repo> supportdesk && cd supportdesk
cp .env.example .env      # domain, passwords, TOKEN_SIGNING_KEY, Entra/Graph credentials
docker compose -f docker-compose.production.yml up -d --build
docker compose -f docker-compose.production.yml ps        # all healthy
curl -fsS https://$SUPPORTDESK_DOMAIN/health/ready
```

DNS must point at the host before first start so Caddy can obtain the Let's Encrypt certificate (ports 80/443 open). Migrations apply automatically and are never destructive.

## Upgrade

```bash
git pull
docker compose -f docker-compose.production.yml build
docker compose -f docker-compose.production.yml up -d     # rolling replace; migrations run on start
```

Watch: `docker compose -f docker-compose.production.yml logs -f supportdesk-web supportdesk-worker`

## Rollback

1. `git checkout <previous-tag>` (or point `SUPPORTDESK_IMAGE_WEB/WORKER` at the previous image tags) and `up -d`.
2. If the newer version added an incompatible migration: restore the database from the pre-upgrade backup (below) **or** `dotnet ef database update <PreviousMigration>` from a machine with the source. Prefer restoring; take a backup before every upgrade.

## Backup & restore

- `./scripts/backup-postgres.sh` — pg_dump (custom format) of the database.
- `./scripts/backup-minio.sh` — mirrors the attachment bucket.
- `./scripts/restore-postgres.sh <dump>` — destructive restore (asks for confirmation).

Recommended schedule: daily automated backups (cron), 30 days retention, and an off-server copy (rclone/scp/object storage in another location). Volumes `postgres-data`, `minio-data`, `caddy-data` hold all state — never run the stack without them.

## Routine operations

| Task | How |
|---|---|
| Restart one service | `docker compose -f docker-compose.production.yml restart supportdesk-web` |
| Web logs / worker logs | `docker compose ... logs -f supportdesk-web` / `supportdesk-worker` |
| DB shell | `docker compose ... exec postgres psql -U supportdesk supportdesk` |
| Health | `/health/live`, `/health/ready` (db, storage, Graph config, worker heartbeat) |
| Email status | Admin → Mailboxes (sync times, subscription expiry, failures) |

## Troubleshooting

**Web container restart-loops** — `docker compose logs supportdesk-web`. Usual causes: missing `.env` value (the compose file fails fast on the critical ones), `Auth:Mode=Entra` without tenant/client id, database not yet healthy (it retries).

**Database issues** — check `docker compose ps postgres` health, disk space (`df -h`), then `docker compose logs postgres`. Connection exhaustion is unlikely at this scale; EF retries transient failures.

**Graph/mail failures** — Admin → Mailboxes → Test Connection; Admin → Email Processing for per-message errors. Expired client secret is the most common cause: create a new secret in Entra, update `.env`, `up -d`. Subscription expired? The worker recreates it automatically in webhook mode; *Renew Subscription* forces it. Polling/reconciliation continues to work regardless of webhooks.

**Stuck background jobs** — inspect: `SELECT "JobType","Status","AttemptCount","LastError" FROM "BackgroundJobs" WHERE "Status" IN (0,1,3) ORDER BY "RunAtUtc";` Jobs abandoned after max attempts remain visible; re-enqueue by setting `Status=0, AttemptCount=0, RunAtUtc=now()` after fixing the cause. A `Running` job from a crashed worker can be reset to `Pending` safely (processing is idempotent).

**Worker heartbeat degraded** — worker container down or cannot reach the database; restart it and check its logs.

**Certificate renewal** — Caddy renews Let's Encrypt automatically (state in `caddy-data`). If it fails, verify DNS and that ports 80/443 reach the host. Entra **client secrets** do expire — track their expiry dates and rotate via `.env`.

## Monitoring

Point `OTEL_EXPORTER_OTLP_ENDPOINT` at your collector for traces/metrics. Wire `/health/ready` into your uptime monitoring. Watch: failed email processing count, SLA breach counts, disk usage of the volumes.

## Security incident basics

1. Isolate: stop public traffic (`docker compose stop caddy`) — data services stay internal-only.
2. Preserve logs (`docker compose logs > incident-$(date +%F).log`) and a DB backup before changing anything.
3. Rotate: Entra/Graph client secrets, `TOKEN_SIGNING_KEY` (invalidates outstanding email links), database and MinIO passwords.
4. Review `AuditLogs` for the window in question.
5. Rebuild containers from a clean checkout, restore data from a known-good backup if integrity is in doubt.
