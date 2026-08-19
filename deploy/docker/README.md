# Docker deployment assets

- `Caddyfile` — reverse proxy with automatic Let's Encrypt HTTPS; the domain comes from `SUPPORTDESK_DOMAIN` in `.env`. Mounted read-only by `docker-compose.production.yml`.
- Dockerfiles live next to their projects: `src/SupportDesk.Web/Dockerfile`, `src/SupportDesk.Worker/Dockerfile` (multi-stage, non-root runtime, health checks; optional `extra_ca` build secret for TLS-inspecting proxies).
- Compose files at the repository root: `docker-compose.yml` (local dev: PostgreSQL + MinIO) and `docker-compose.production.yml` (full stack).

For nginx instead of Caddy, terminate TLS in nginx (certbot for Let's Encrypt) and proxy to `supportdesk-web:8080`, forwarding `Host`, `X-Forwarded-For` and `X-Forwarded-Proto`, with WebSocket upgrade headers for `/_blazor`.
