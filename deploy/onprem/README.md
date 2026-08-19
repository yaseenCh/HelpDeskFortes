# Deploying SupportDesk on-premises (VMware / Hyper-V)

SupportDesk needs only a Linux VM with Docker and outbound HTTPS to `login.microsoftonline.com` and `graph.microsoft.com`.

1. Provision an Ubuntu Server 24.04 VM (2 vCPU / 4 GB RAM / 60 GB disk is comfortable for the initial load).
2. Install Docker (`curl -fsSL https://get.docker.com | sh`).
3. DNS: create an internal (or public) record for the chosen hostname.
4. TLS:
   - Publicly reachable host → the standard stack with Caddy/Let's Encrypt works as-is.
   - Internal-only → give Caddy a certificate from your internal CA instead, e.g. replace the site block in `deploy/docker/Caddyfile` with:
     ```
     {$SUPPORTDESK_DOMAIN} {
         tls /certs/supportdesk.crt /certs/supportdesk.key
         reverse_proxy supportdesk-web:8080
     }
     ```
     and mount the cert directory into the caddy service.
5. Deploy per `docs/PRODUCTION-RUNBOOK.md`.

Notes:
- **GraphWebhook mode requires a publicly reachable HTTPS endpoint.** Internal-only installations should keep `EMAIL_PROCESSING_MODE=Polling` — functionally equivalent, minus push latency.
- Corporate proxy: pass `HTTPS_PROXY` to the web/worker services; if TLS is inspected, build images with your CA (`docker build --secret id=extra_ca,src=/path/ca.pem …` — the Dockerfiles support it) and mount it into the runtime trust store.
- Back up the VM *and* run the application-level backup scripts; test restores.
