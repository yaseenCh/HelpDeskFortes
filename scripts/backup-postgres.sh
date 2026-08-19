#!/usr/bin/env bash
# Dumps the SupportDesk PostgreSQL database from the production compose stack.
# Usage: ./scripts/backup-postgres.sh [output-dir]
set -euo pipefail
OUT_DIR="${1:-./backups}"
STAMP="$(date -u +%Y%m%d-%H%M%S)"
mkdir -p "$OUT_DIR"

docker compose -f docker-compose.production.yml exec -T postgres \
  pg_dump -U "${POSTGRES_USER:-supportdesk}" -Fc "${POSTGRES_DB:-supportdesk}" \
  > "$OUT_DIR/supportdesk-$STAMP.dump"

echo "Backup written to $OUT_DIR/supportdesk-$STAMP.dump"
echo "Copy this file off the server (e.g. rclone/scp) and prune old backups per your retention policy."
