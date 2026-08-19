# SupportDesk Administrator Guide

Administrators see everything consultants see plus the **Administration** section in the sidebar.

## Dashboard
Cards (New/Open/Pending/Resolved/Closed/Unassigned/SLA at risk/SLA breached) click through to filtered ticket lists. KPIs (first response, resolution, SLA compliance, reopen rate, backlog, age) and charts respect the period/team/consultant/priority filters at the top.

## Consultants (`/admin/consultants`)
Create and edit users, toggle the **Administrator** role, activate/deactivate accounts and manage **team memberships** (checkboxes). Consultants only ever see tickets of teams they belong to, tickets assigned to them, and unrouted tickets — enforced on the server. With Entra login, accounts are also auto-provisioned at first sign-in; admin rights then follow the `SupportDesk.Admin` app role.

## Support Teams (`/admin/teams`)
Create/edit/deactivate teams, set an optional dedicated mailbox and description. Members are managed on the Consultants page. Team ids are never hardcoded — add more teams freely.

## Mailboxes (`/admin/mailboxes`)
Per mailbox: connection status, last synchronization, last incoming/outgoing mail, Graph subscription and its expiry, failed-processing count. Actions: **Test Connection**, **Synchronize Now**, **Renew Subscription**. A warning banner appears while Microsoft Graph credentials are not configured.

## Routing Rules (`/admin/routing`)
Rules run in ascending priority; the first rule whose conditions **all** match assigns the destination team. Fields: Sender, SenderDomain, Recipient, Subject, Body, SubjectOrBody. Operators: Equals, Contains, ContainsAny (`;`-separated list), StartsWith, EndsWith. Unmatched mail stays unrouted and is visible to everyone until triaged.

## SLA Policies (`/admin/sla`)
Targets in **business minutes** against the team's calendar. Scope by team and/or priority; most specific enabled policy wins. Changing a ticket's team or priority re-applies the matching policy.

## Business Hours & Holidays (`/admin/business-hours`)
Timezone (IANA id, e.g. `Asia/Dubai`), working window per weekday, holiday list. Storage stays UTC; the calendar only drives SLA math and display.

## Email Templates (`/admin/templates`)
Acknowledgement, resolved/closed notifications, signature. Variables: `{{TicketNumber}} {{CustomerName}} {{Subject}} {{ConsultantName}} {{SupportTeam}} {{ResolveLink}}` — values are HTML-encoded on render.

## Tags (`/admin/tags`) — create/delete colored tags.

## System Settings (`/admin/settings`)
Runtime settings that override configuration defaults: `AutoCloseResolvedAfterDays` (0 disables), `ReopenClosedTicketOnCustomerReply` (False ⇒ replies to closed tickets create a linked follow-up ticket), `SendAutomaticAcknowledgement`, `PauseSlaWhenPendingCustomer`, `TicketPrefix`.

## Email Processing (`/admin/email-processing`)
Every seen email with status Processed / Duplicate / IgnoredAutomated / Failed, attempts, error text, link to the created ticket, and a **Retry** button for failures. The worker also retries failures automatically with backoff.

## Audit Logs (`/admin/audit`)
Immutable trail (actor, action, entity, old/new value, trace id) covering ticket lifecycle, emails, notes, routing, SLA, settings, team and consultant changes. Filter by entity; paginated.

## Reports (`/reports`)
Fourteen reports with date/team filters and CSV / Excel export. Exports are capped at 5 000 rows per file to protect the database.
