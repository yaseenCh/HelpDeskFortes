# Deploying SupportDesk on Hetzner

The baseline Docker Compose stack runs unchanged on a Hetzner Cloud VM.

1. Create a server (CX22 or larger; Ubuntu 24.04), attach a firewall allowing 22/80/443.
2. Install Docker: `curl -fsSL https://get.docker.com | sh`.
3. Point your DNS A/AAAA record at the server.
4. Follow the standard deployment in `docs/PRODUCTION-RUNBOOK.md` (clone → `.env` → `docker compose -f docker-compose.production.yml up -d --build`).

Options:
- **Volumes**: put `/var/lib/docker/volumes` on a Hetzner Volume for easy resizing/snapshots.
- **Object storage**: instead of the bundled MinIO, use Hetzner Object Storage — set `Storage__S3ServiceUrl=https://<bucket-region>.your-objectstorage.com`, bucket + keys accordingly, and drop the minio services from the compose file.
- **Backups**: enable Hetzner server snapshots *in addition to* the application-level scripts in `scripts/` (snapshots alone are not a substitute for consistent database dumps).
