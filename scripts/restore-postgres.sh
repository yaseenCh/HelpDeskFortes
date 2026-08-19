#!/usr/bin/env bash
# Restores a pg_dump custom-format backup into the production compose stack.
# DANGER: overwrites the current database. Usage: ./scripts/restore-postgres.sh <dump-file>
set -euo pipefail
DUMP="${1:?Usage: restore-postgres.sh <dump-file>}"

read -r -p "This will OVERWRITE database '${POSTGRES_DB:-supportdesk}'. Type 'restore' to continue: " confirm
[ "$confirm" = "restore" ] || { echo "Aborted."; exit 1; }

docker compose -f docker-compose.production.yml exec -T postgres \
  pg_restore -U "${POSTGRES_USER:-supportdesk}" -d "${POSTGRES_DB:-supportdesk}" --clean --if-exists \
  < "$DUMP"

echo "Restore complete. Restart the app containers:"
echo "  docker compose -f docker-compose.production.yml restart supportdesk-web supportdesk-worker"
