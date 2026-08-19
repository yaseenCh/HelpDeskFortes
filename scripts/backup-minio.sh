#!/usr/bin/env bash
# Mirrors the attachment bucket to a local directory using the MinIO client.
# Usage: ./scripts/backup-minio.sh [output-dir]
set -euo pipefail
OUT_DIR="${1:-./backups/attachments}"
mkdir -p "$OUT_DIR"

docker run --rm --network "$(basename "$PWD")_default" \
  -v "$(realpath "$OUT_DIR")":/backup \
  -e MC_HOST_src="http://${MINIO_ROOT_USER:-supportdesk}:${MINIO_ROOT_PASSWORD:?Set MINIO_ROOT_PASSWORD}@minio:9000" \
  minio/mc mirror src/"${MINIO_BUCKET:-supportdesk-attachments}" /backup

echo "Attachment mirror complete: $OUT_DIR"
