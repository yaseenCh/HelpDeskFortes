# SupportDesk Security

## Authentication
- **Staff**: Microsoft Entra ID via standard OpenID Connect (authorization code + PKCE, ID tokens only, no tokens persisted). Cookie session: HttpOnly, Secure (outside development), SameSite=Lax, 10h sliding.
- **Development login** exists only when `Auth:Mode=Development` *and* the environment is `Development`; any other combination refuses to start. No local passwords exist anywhere.
- **Customers** never authenticate. Their only interactive surface is the single-purpose resolve link (below).

## Authorization
- Roles `Admin` and `Consultant` enforced by ASP.NET Core policies; every admin page/endpoint requires the Admin role; the global fallback policy requires authentication for everything not explicitly public.
- **Team-level access is enforced in the Application layer** (`TicketAuthorizationService`) on every query and command — consultants reach only their teams' tickets, their own assignments, and unrouted tickets. UI visibility is never the only control.
- Admin membership from Entra follows the `SupportDesk.Admin` app-role claim; local role assignments are managed on the Consultants page and audited.

## Secure customer actions
Resolve links carry an HMAC-SHA256-signed token (`Security:TokenSigningKey`, required outside development): single-use, expiring (default 14 days), only the SHA-256 hash stored, constant-time comparisons, no personal data in the token. The token authorizes exactly one transition — **Resolve**. Closing is impossible for external users by construction. The endpoint is rate limited.

## Email content safety
- Incoming HTML is sanitized (allow-list; scripts, iframes, objects, forms, event handlers and `javascript:` URIs removed) before storage and rendering; raw HTML is kept separately and never rendered.
- Rendering happens under a restrictive CSP (`script-src 'self'`, `frame-ancestors 'none'`), with `X-Content-Type-Options`, `X-Frame-Options: DENY`, `Referrer-Policy` and `Permissions-Policy` set on every response.
- Mail-loop protection: Auto-Submitted/Precedence/X-Auto-Response-Suppress headers, bounce/no-reply senders and OOF subjects never trigger tickets or acknowledgements; they are recorded for diagnostics.

## Attachments
Size limit (`Security:MaxAttachmentSizeMb`), extension deny-list (executables/scripts), MIME sanity checks, filename sanitization (path components and dangerous characters stripped), storage-key validation preventing path traversal, binaries kept in object storage (never the DB), downloads authorized per ticket and served as `application/octet-stream` attachments (never rendered inline, never executed). `IMalwareScanner` is the seam for a real scanner (e.g. ClamAV); the default records content as unscanned.

## Webhook
The Graph notification endpoint is anonymous by necessity but validates the per-subscription `clientState` secret (constant-time) before accepting anything, does no processing inline (fast 202 + durable job), is rate limited, and ignores malformed payloads.

## Transport & headers
HSTS + HTTPS redirection outside development; production TLS terminates at Caddy with automatic Let's Encrypt. CSRF: antiforgery is active for interactive endpoints; the JSON API is cookie-authenticated with SameSite=Lax and non-GET endpoints validated server-side.

## Rate limiting
Fixed-window limits per client IP on the API (300/min), the public resolve endpoint (30/min) and the webhook (600/min).

## Secrets
No secrets in the repository (CI runs `scripts/check-secrets.sh`; `.env` is git-ignored, `.env.example` documents shape only). Development: `dotnet user-secrets`/environment variables. Production: environment variables or Docker secrets; no cloud-specific secret manager required. Rotate Entra/Graph client secrets before expiry; rotating `TOKEN_SIGNING_KEY` invalidates outstanding email links only.

## Graph permissions / least privilege
Application permissions limited to `Mail.ReadWrite` + `Mail.Send`, scoped to the support mailbox with an Exchange ApplicationAccessPolicy (see MICROSOFT-365-SETUP.md). SupportDesk never reads other mailboxes.

## Auditing & concurrency
Immutable `AuditLogs` (actor, action, entity, old/new, trace id) for the full ticket lifecycle, settings and admin changes; trace ids correlate with OpenTelemetry. Ticket writes use PostgreSQL `xmin` optimistic concurrency — lost updates are rejected (HTTP 409 / friendly conflict message), never silently overwritten. Errors never expose stack traces in production responses (trace id only).

## Network layout
Only Caddy is published (80/443). PostgreSQL and MinIO listen exclusively on the internal compose network. Containers run as non-root.

## Residual risks / recommendations
- Enable a real malware scanner behind `IMalwareScanner` if untrusted attachments are a concern.
- Consider IP allow-listing or an auth proxy in front of `/admin` for defense in depth.
- Keep base images updated (`docker compose build --pull` on upgrades); CI audits NuGet packages for known vulnerabilities.
