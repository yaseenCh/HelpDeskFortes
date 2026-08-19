# SupportDesk Consultant Guide

## Signing in
Production: **Sign in with your Microsoft work account** (Entra ID). Development: pick a user on the development login screen. You see tickets of your teams, tickets assigned to you, and new unrouted tickets.

## Dashboard
Live counts and your queue health. Click any card to jump to that ticket view.

## Ticket queues (`/tickets`)
Views: All, My Tickets, My Team, Unassigned, New, Open, Pending Customer, Pending Internal, Resolved, Closed, SLA At Risk, SLA Breached. Filter by team/priority, sort, page size, and search (number, subject, requester, email body). Status and priority are always shown with icon + text, breaches with a red **Breached** badge.

## Working a ticket
The detail page shows a header (number, subject, status, priority, SLA badges), the full **timeline** (incoming mail, replies, internal notes, status/assignment/priority changes — color-coded), and a side panel (status buttons, priority, team, assignee, SLA dates, participants).

- **Assign**: pick team/assignee → *Apply assignment*. Assigning a New ticket opens it. You must be a member of the target team (admins excepted).
- **Reply**: the Reply tab emails the requester **from the shared support mailbox** (your name is recorded internally). Adjust To, add **CC** recipients (they receive real email and stay on the ticket), attach files, and choose *Send & Keep*, *Send & Pending Customer* or *Send & Resolve*. Replies keep email threading, add the ticket number to the subject, and include the customer's secure "mark as resolved" link.
- **Internal Note**: the yellow tab. Notes are never emailed and are visible only to consultants/admins.
- **Status**: allowed next statuses appear as buttons (state machine enforced). *Resolved* means you believe it's fixed — the customer can still reply and the ticket reopens automatically. *Closed* is final archival; only staff can close, and resolved tickets auto-close after the configured quiet period.
- **Priority**: Low / Normal / High / Critical — changing it re-applies the SLA policy.
- **Conflicts**: if a colleague changed the ticket meanwhile you get a friendly conflict message — the page reloads the current state; re-apply your change.

## Email behavior worth knowing
- Customer replies (including Reply All) always land on the same ticket; CC changes never fork a new ticket.
- Replies to a Resolved ticket reopen it automatically; replies to a Closed ticket reopen it or open a linked follow-up ticket, per system settings.
- Auto-replies/out-of-office/bounces are detected and never create tickets or acknowledgement loops.
- Attachments are scanned for size/type rules; executables are rejected.

## Search
The ticket list search covers ticket number, subject, requester name/email and message bodies.

## SLA
The side panel shows first-response and resolution due times; *Pending Customer* pauses the resolution clock (when enabled). Breached tickets appear in the **SLA Breached** view and on the dashboard.
