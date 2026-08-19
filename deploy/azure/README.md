# Deploying SupportDesk on Azure

SupportDesk is cloud-neutral; on Azure the simplest supported path is the same Docker Compose stack on a Linux VM.

## Option A — Ubuntu VM (recommended, matches the baseline)
1. Create an Ubuntu 24.04 VM (e.g. `Standard_B2s`), open ports 80/443 in its NSG.
2. Install Docker, point DNS at the public IP, then follow `docs/PRODUCTION-RUNBOOK.md`.
3. `main.bicep` in this folder provisions the VM, NSG and networking (`az deployment group create -g <rg> -f main.bicep -p adminPublicKey="$(cat ~/.ssh/id_ed25519.pub)"`).

## Option B — managed services
The containers also run on Azure Container Apps / App Service for Containers with:
- **Azure Database for PostgreSQL Flexible Server** — set `ConnectionStrings__DefaultConnection` accordingly (SupportDesk is plain PostgreSQL; nothing changes).
- **Attachments**: keep MinIO on a container, use any S3-compatible endpoint, or add an `AzureBlobFileStorage` implementation of `IFileStorage` (the abstraction exists for exactly this; keep it in Infrastructure).
- TLS/ingress from the platform instead of Caddy.

No application code changes are required for either option; only configuration. Microsoft Graph/Entra configuration is identical everywhere (`docs/MICROSOFT-365-SETUP.md`).
