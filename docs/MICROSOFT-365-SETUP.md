# Microsoft 365 / Entra ID Setup

This guide connects SupportDesk to your tenant: staff sign-in (Entra ID) and the shared support mailbox (Microsoft Graph). Never put real secrets in this repository — use environment variables / `.env`.

## 1. Create the shared mailbox

1. Microsoft 365 admin center → **Teams & groups → Shared mailboxes → Add**.
2. Name: *Support*, email: `support@company.com` (any address works; configure it as `Mailbox:SupportMailbox`).
3. No license is required for a shared mailbox under 50 GB.

## 2. App registration for Microsoft Graph (mail integration)

1. Entra admin center → **App registrations → New registration** — e.g. `SupportDesk-Graph`. Single tenant. No redirect URI needed (app-only).
2. **API permissions → Microsoft Graph → Application permissions**:
   - `Mail.ReadWrite` (read incoming mail, create reply drafts)
   - `Mail.Send` (send from the shared mailbox)
   - Click **Grant admin consent**.
3. **Certificates & secrets → New client secret** — note the value once; store it as `MicrosoftGraph:ClientSecret` (env var `MicrosoftGraph__ClientSecret`). Set a calendar reminder before its expiry (see PRODUCTION-RUNBOOK).
4. Record: **Directory (tenant) ID** → `MicrosoftGraph:TenantId`, **Application (client) ID** → `MicrosoftGraph:ClientId`.

## 3. Restrict the app to the support mailbox (strongly recommended)

Application `Mail.*` permissions cover *all* mailboxes unless scoped. In Exchange Online PowerShell:

```powershell
New-ApplicationAccessPolicy -AppId <ClientId> -PolicyScopeGroupId support-scope@company.com `
  -AccessRight RestrictAccess -Description "SupportDesk: support mailbox only"
# support-scope@company.com is a mail-enabled security group containing support@company.com
Test-ApplicationAccessPolicy -AppId <ClientId> -Identity support@company.com   # -> Granted
Test-ApplicationAccessPolicy -AppId <ClientId> -Identity ceo@company.com       # -> Denied
```

## 4. App registration for staff sign-in (OpenID Connect)

You may reuse the Graph app or create a second one (`SupportDesk-Login`):

1. **Authentication → Add platform → Web**, redirect URI: `https://<your-domain>/signin-oidc`.
2. Enable **ID tokens**.
3. Create a client secret → `Auth:ClientSecret`.
4. **App roles → Create app role**: display name *SupportDesk Administrator*, value `SupportDesk.Admin`, allowed member types *Users/Groups*. Assign it to your admins under **Enterprise applications → Users and groups**. Everyone else who signs in becomes a Consultant.
5. Configure `Auth:TenantId`, `Auth:ClientId`, `Auth:ClientSecret`, `Auth:Mode=Entra`.

## 5. Configure SupportDesk

Production compose: fill `.env` (see `.env.example`). Local development with a real tenant: `dotnet user-secrets set "MicrosoftGraph:TenantId" ...` etc. in `src/SupportDesk.Web` (and mirror to the worker via environment variables).

## 6. Webhook vs polling

- **Polling** (`EmailProcessing:Mode=Polling`, default): the worker delta-syncs the inbox every `PollingIntervalSeconds`. No public endpoint needed — use this for development and small installations.
- **GraphWebhook** (`EmailProcessing:Mode=GraphWebhook`): Graph pushes change notifications to `https://<your-domain>/api/integrations/microsoft-graph/notifications` (`MicrosoftGraph:NotificationUrl`; the production compose file wires it from `SUPPORTDESK_DOMAIN`). The endpoint must be publicly reachable over valid HTTPS. The worker creates/renews subscriptions automatically and the delta reconciliation keeps running as a safety net, so no mail is lost if a notification is missed.

Note: the very first synchronization of a mailbox imports only the previous 24 hours, so onboarding an old mailbox does not convert its history into tickets.

## 7. Test the integration

1. **Connection**: Admin → Mailboxes → *Test Connection* (should report OK; also visible in `/health/ready`).
2. **Incoming**: send a mail from a personal account to the support address → *Synchronize Now* (or wait for polling) → a ticket appears; the sender receives the acknowledgement with the ticket number.
3. **Outgoing**: reply from the ticket → the mail arrives *from the shared mailbox address*.
4. **CC**: add a CC on a reply → both recipients get the mail; a Reply All from the customer lands on the same ticket with CC preserved.
5. **Threading**: reply to the acknowledgement from the customer side → same ticket, no duplicate.
6. **Subscription** (webhook mode): Admin → Mailboxes shows the subscription id and expiry; *Renew Subscription* extends it.

## 8. Troubleshooting

| Symptom | Likely cause / fix |
|---|---|
| Token request fails (AADSTS…) | wrong tenant/client id, expired secret, or secret pasted with whitespace |
| `403 Forbidden` from Graph | admin consent missing, or the ApplicationAccessPolicy excludes the mailbox |
| `404` on the mailbox | address typo in `Mailbox:SupportMailbox`, or mailbox not yet provisioned |
| Subscription creation fails | `NotificationUrl` not publicly reachable / invalid certificate; Graph validates it synchronously |
| Notifications arrive but no tickets | check Admin → Email Processing for failed rows; the reconciliation sweep will also pick messages up |
| Duplicate tickets suspected | check `EmailProcessingLogs` — the unique `(mailbox, message)` constraint makes true duplicates impossible; "duplicates" are usually separate new threads without headers |
