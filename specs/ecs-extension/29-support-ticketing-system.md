# Support ticketing system for PCARDB and ECS

**Status:** Implemented in code. The schema and support desk menu SQL were applied to the local `ECS` database on 29 November 2026; pilot workflow validation is pending.

## 1. Purpose and terms

An authenticated application employee reports a problem from inside the banking application. A designated **platform support agent** receives it, asks for information if needed, records the fix, and sends the outcome back to that employee. A ticket is a tracked conversation with an owner, status, history, and final resolution. It is **not** a banking transaction or a Maker/Checker approval.

Here, “employee” means a named `Users` login (Admin, Maker, or Checker), not necessarily an entry in the payroll Employee Master. The first release supports users at both PCARDB and ECS branches. Each ticket belongs to the reporting user's `BrCode`; the server obtains that value and the reporter ID from authentication.

### First-release outcomes

- The reporter can create a ticket, see its status and all public replies, answer questions, and reopen a recently resolved issue.
- Support can see a queue across authorised branches, claim/assign a ticket, communicate with the reporter, record private working notes, and publish a resolution.
- The reporter receives an in-app notification containing a link to the ticket when support replies, requests information, or resolves it. The full rectification details remain in the ticket. Optional email sends a brief notice and link.
- Every action is attributable to a named user and recorded in an append-only history.

## 2. Who may do what

| Actor | Scope | Allowed actions |
| --- | --- | --- |
| Reporter (any active society user) | Tickets they created | Create, read, add a public reply, acknowledge a resolution, reopen within the configured window. |
| Society Admin | Tickets for their `BrCode` | Read and add public replies to help their staff; no private support notes or platform assignment controls. This visibility is configurable and should be shown to staff in the form. |
| Platform support agent | Tickets for explicitly assigned branches or approved all-branch scope | View queue, assign, change category/priority, add public replies and private notes, request information, resolve, close. |
| Support lead | Same authorised scope | Reassign, override priority, reopen after the ordinary window, report on performance, manage categories and support assignments. |

Create explicit `SupportAgent` and `SupportLead` permissions. Do not treat society `Admin`, `SuperAdmin`, or `PlatformOnboarding` as automatic support access. Support users need a server-maintained branch allow-list; an all-branch grant is a separate audited privilege. Their operational login can retain its own `BrCode`, but it must never be used as a substitute for the ticket's branch or as an arbitrary browser-selected scope. Every read and write checks both the ticket ID and the actor's allowed branch set. A disabled user remains visible by stored ID and display snapshot in history, but cannot log in.

## 3. How a ticket works

```text
Employee submits -> New -> Assigned -> In progress -> Resolved -> Closed
                                   |           |
                                   v           v
                         Waiting for employee  Waiting for vendor
                                   |
                           Employee replies -> In progress

Resolved -> Reopened -> In progress
```

1. **Submit.** Employee chooses a category and affected module, enters a short title, steps to reproduce, expected and actual result, impact, and optionally a screenshot. The UI warns against entering passwords, full account numbers, Aadhaar numbers, member balances, or other sensitive financial data. Server generates a ticket ID/reference and records the authenticated reporter and `BrCode`. Initial status is `New`.
2. **Triage.** Support receives the ticket in its queue. A support agent claims it or a lead assigns it. Support verifies impact and sets priority. Priority is an operational decision; a reporter may suggest severity but cannot set the final priority. Duplicate tickets can be linked to a primary ticket, with each reporter kept informed.
3. **Investigate.** Support records internal notes and public messages separately. If details are needed, support selects `Waiting for employee` and asks a specific question. The reporter receives a notification. On reply, status returns to `In progress` and the assignee is alerted. `Waiting for vendor` is for a third-party dependency and is visible to the reporter with a plain-language reason.
4. **Resolve.** Support enters a **required employee-facing rectification summary**: what was wrong, what was changed or advised, any action the employee must take, and how the result was checked. A private technical root-cause note may be added separately. Resolution changes status to `Resolved` and creates a notification for the reporter. The support agent can see whether the notification is pending, delivered in-app, or email delivery failed.
5. **Confirm/close.** Reporter can select **Issue fixed** to close, or **Still having trouble** to reopen with a reason. Recommended default: automatically close 7 calendar days after resolution without a reply, but retain the public resolution and allow a support lead to reopen later. Closing does not erase history.

Support may close a ticket as `Duplicate`, `Not reproducible`, or `Withdrawn` only with a public explanation. A reporter can withdraw their own new ticket, with a reason. Priority, assignment, status, and resolution changes must be recorded as events. Block impossible transitions at the API, not only in the UI. Updates use an expected version to prevent two agents overwriting one another.

### Suggested categories and priority

| Category | Examples |
| --- | --- |
| Login/access | Cannot sign in, wrong permission, locked account. |
| Member/account | Member data, account lookup, statement display. |
| Loan/deposit | Sanction, disbursement, recovery, FD/RD operation. |
| Transaction/day process | Maker/Checker flow, posting, day begin/end. |
| Reports | Missing or incorrect report output. |
| Payroll/PF | Employee pay and provident fund issues. |
| General/how-to | Guidance, improvement request, other. |

| Priority | Guideline | First response target (illustrative) |
| --- | --- | --- |
| P1 Critical | Production unavailable or suspected incorrect financial posting across users | 1 support hour; immediate escalation |
| P2 High | Essential operation blocked for a branch, with no safe workaround | 4 support hours |
| P3 Normal | Individual issue or a workaround exists | 1 support day |
| P4 Low | How-to or cosmetic improvement | 2 support days |

These targets need an agreed support calendar, time zone (`Asia/Kolkata`), holidays, and staffing before they become service commitments. Do not use the branch's banking business date for ticket creation, response timing, or SLA clocks. Store operational event times separately; optionally capture the branch business date as context for transaction-related problems.

## 4. UI specification

### Employee pages

**Help & Support / My tickets** (`/support-tickets`): a prominent **Raise ticket** action; reference, title, module, status, last update, and unread badge; search and status filter. Default view contains the reporter's own tickets. If society Admin visibility is enabled, provide a clearly labelled **Society tickets** tab.

**Raise ticket** (`/support-tickets/new`): category, module, subject (10–150 characters), description (20–5,000), steps, expected/actual result, impact, relevant application screen/record reference, optional attachment. A context link from a page may prefill only the module and route, never hidden financial data. Show a short privacy warning and a confirmation with the generated reference.

**Ticket detail** (`/support-tickets/{id}`): status and priority, reporter and branch, chronological public conversation, resolution panel, reply box, attachment list, and confirmation/reopen actions. Private notes are never returned to this page. Display notification state and a “last updated” timestamp in local time.

### Support pages

**Support queue** (`/support/queue`): counts for New, unassigned, waiting, overdue, and recently resolved; server-side pagination and filters for branch, category, priority, status, assignee, and age. Each row shows reference, branch, subject, reporter, age, SLA target, last public reply, and assignee. Search by reference and subject. No cross-branch ticket is returned unless the actor's support grant covers that branch.

**Support ticket detail** (`/support/tickets/{id}`): public conversation and a visually distinct private notes tab; assignment, category/priority, status, linked duplicate, relevant module, event history, and resolution form. The **Resolve** action previews the exact text the employee will see. A separate notification status shows delivery attempts without exposing mail secrets. Support reports show volume, age, response time, resolution time, reopen rate, and category trends by authorised branch.

Use the existing Blazor client -> HTTP controller pattern. Add DB-driven menu entries with route-compatible `Menu_Forms.Form_Name` values, including a per-role entry where necessary. Page role attributes aid navigation; controllers enforce the actual permissions.

## 5. Proposed PostgreSQL data model

This is an additive schema. Table/column names are lowercase to match `CSISContext`'s lowercase naming convention. Keep `BrCode` as the operational branch key, distinct from the society directory's `SocietyCode`. IDs below are `numeric(18,0)` to fit existing `decimal` entity IDs. **Use database sequences for new ticket-domain IDs** to support concurrent submissions across branches; this is a deliberate departure from existing `MAX+1`, which can collide when many employees submit simultaneously. The EF model must explicitly map sequence-generated IDs or obtain them in the repository. No EF migration is assumed.

```sql
-- Proposed DDL; review names, grants, retention, and deployment before applying.
CREATE SEQUENCE support_ticket_id_seq;
CREATE SEQUENCE support_message_id_seq;
CREATE SEQUENCE support_event_id_seq;
CREATE SEQUENCE support_notification_id_seq;

CREATE TABLE support_ticket (
  id numeric(18,0) PRIMARY KEY DEFAULT nextval('support_ticket_id_seq'),
  brcode text NOT NULL,
  reporter_user_id numeric(18,0) NOT NULL,
  client_request_id uuid NOT NULL,
  reporter_name_snapshot text NOT NULL,
  subject varchar(150) NOT NULL,
  description text NOT NULL,
  category varchar(40) NOT NULL,
  module varchar(80) NOT NULL,
  steps text,
  expected_result text,
  actual_result text,
  impact text,
  record_reference varchar(200),
  status varchar(24) NOT NULL DEFAULT 'New',
  priority varchar(12) NOT NULL DEFAULT 'P3',
  assignee_user_id numeric(18,0),
  duplicate_of_ticket_id numeric(18,0) REFERENCES support_ticket(id),
  resolution_summary text,
  resolution_at timestamp without time zone,
  closed_at timestamp without time zone,
  created_at timestamp without time zone NOT NULL,
  updated_at timestamp without time zone NOT NULL,
  first_response_at timestamp without time zone,
  due_first_response_at timestamp without time zone,
  due_resolution_at timestamp without time zone,
  version integer NOT NULL DEFAULT 1,
  ticket_delete boolean NOT NULL DEFAULT false,
  CONSTRAINT support_ticket_status_ck CHECK
    (status IN ('New','Assigned','InProgress','WaitingEmployee','WaitingVendor','Resolved','Closed','Reopened')),
  CONSTRAINT support_ticket_priority_ck CHECK (priority IN ('P1','P2','P3','P4')),
  CONSTRAINT support_ticket_resolution_ck CHECK
    (status NOT IN ('Resolved','Closed') OR resolution_summary IS NOT NULL)
);
CREATE INDEX support_ticket_reporter_ix ON support_ticket (brcode, reporter_user_id, updated_at DESC);
CREATE UNIQUE INDEX support_ticket_request_ux ON support_ticket (reporter_user_id, client_request_id);
CREATE INDEX support_ticket_queue_ix ON support_ticket (status, priority, updated_at DESC) WHERE ticket_delete = false;
CREATE INDEX support_ticket_branch_queue_ix ON support_ticket (brcode, status, updated_at DESC) WHERE ticket_delete = false;
CREATE INDEX support_ticket_assignee_ix ON support_ticket (assignee_user_id, status, updated_at DESC);

CREATE TABLE support_message (
  id numeric(18,0) PRIMARY KEY DEFAULT nextval('support_message_id_seq'),
  ticket_id numeric(18,0) NOT NULL REFERENCES support_ticket(id),
  brcode text NOT NULL,
  author_user_id numeric(18,0) NOT NULL,
  author_name_snapshot text NOT NULL,
  visibility varchar(8) NOT NULL CHECK (visibility IN ('Public','Internal')),
  body text NOT NULL,
  created_at timestamp without time zone NOT NULL,
  message_delete boolean NOT NULL DEFAULT false
);
CREATE INDEX support_message_thread_ix ON support_message (brcode, ticket_id, created_at, id);

CREATE TABLE support_event (
  id numeric(18,0) PRIMARY KEY DEFAULT nextval('support_event_id_seq'),
  ticket_id numeric(18,0) NOT NULL REFERENCES support_ticket(id),
  brcode text NOT NULL,
  actor_user_id numeric(18,0),
  actor_name_snapshot text,
  event_type varchar(40) NOT NULL,
  old_value text,
  new_value text,
  occurred_at timestamp without time zone NOT NULL
);
CREATE INDEX support_event_ticket_ix ON support_event (brcode, ticket_id, occurred_at, id);

CREATE TABLE support_notification (
  id numeric(18,0) PRIMARY KEY DEFAULT nextval('support_notification_id_seq'),
  ticket_id numeric(18,0) NOT NULL REFERENCES support_ticket(id),
  brcode text NOT NULL,
  recipient_user_id numeric(18,0) NOT NULL,
  event_id numeric(18,0) NOT NULL REFERENCES support_event(id),
  kind varchar(40) NOT NULL,
  created_at timestamp without time zone NOT NULL,
  read_at timestamp without time zone,
  email_status varchar(12) NOT NULL DEFAULT 'NotQueued'
    CHECK (email_status IN ('NotQueued','Pending','Sent','Failed')),
  email_attempts integer NOT NULL DEFAULT 0,
  email_last_attempt_at timestamp without time zone,
  email_error_code varchar(80),
  UNIQUE (recipient_user_id, event_id, kind)
);
CREATE INDEX support_notification_inbox_ix ON support_notification (recipient_user_id, read_at, created_at DESC);

CREATE TABLE support_agent_scope (
  user_id numeric(18,0) NOT NULL,
  brcode text NOT NULL,
  granted_by_user_id numeric(18,0) NOT NULL,
  granted_at timestamp without time zone NOT NULL,
  revoked_at timestamp without time zone,
  PRIMARY KEY (user_id, brcode, granted_at)
);
CREATE UNIQUE INDEX support_agent_scope_active_ux ON support_agent_scope (user_id, brcode) WHERE revoked_at IS NULL;
```

`support_ticket.id` also supplies the readable reference, for example `TKT-00001234`; no second counter is needed. `support_message` holds the conversation, while `support_event` records state changes even if no message was sent. Save a status change, event, public resolution message, and notification together in one database transaction. Never silently delete audit rows. `ticket_delete`/`message_delete` match existing soft-delete conventions but should be reserved for administrator-controlled exceptional removal; ordinary closure changes status only.

For the first release, support categories can be a server-defined list. Add a `support_category` reference table when staff need to edit categories. Attachments are an optional second phase: store only metadata and an opaque private object key in `support_attachment` (`id`, `ticket_id`, `brcode`, `uploaded_by_user_id`, `file_name`, `mime_type`, `size_bytes`, `storage_key`, `created_at`), with authenticated download through the host. Do not serve ticket files from public `wwwroot/uploads`. Limit file type and size, scan files, and strip image metadata where practical.

Operational timestamps should be generated by the server from one time source and stored consistently as UTC values in these `timestamp without time zone` columns, then displayed in `Asia/Kolkata`. This follows the current `DateTime` mapping without confusing support time with banking business dates. If the project later adopts `timestamptz`, migrate all ticket timestamps together and update the EF mapping.

Before applying the DDL, verify the exact live `users.id` type, `BrCode` length/collation, DB privileges, and existing sequence naming. Add foreign keys to `users` only after checking the deployed schema and retention policy; historical tickets must survive account deactivation. Scope joins on both `ticket_id` and `brcode` even though ticket IDs are globally unique.

## 6. API and implementation placement

| Layer | Proposed responsibility |
| --- | --- |
| `Infin8.Coapp.Models` / `.Dto` | Ticket, message, event, notification, scope entities; list/detail/create/reply/resolve DTOs. Do not expose internal notes in employee DTOs. |
| `Infin8.Coapp.Repository` | `DbSet`s, repositories and `IUnitOfWork` wiring; every query checks actor scope and `BrCode`. |
| `Infin8.Coapp.BusinessLogic` | Ticket transition rules, validation, assignment, response and resolution, atomic event/notification creation. |
| `Infin8.Coapp.UI/Controllers` | Authenticated ticket APIs and authorization policies. Resolve actor ID, role, and branch from server-side identity; reject forged branch, reporter, assignee or status values. |
| `Infin8.Coapp.UI.Client` | Employee and support pages using `HttpClient`, unread badge, paging and accessible forms. |

Suggested route set: `GET/POST api/support/tickets`, `GET api/support/tickets/{id}`, `POST api/support/tickets/{id}/messages`, `POST api/support/tickets/{id}/assign`, `POST api/support/tickets/{id}/status`, `POST api/support/tickets/{id}/resolve`, `POST api/support/tickets/{id}/acknowledge`, `POST api/support/tickets/{id}/reopen`, `GET api/support/notifications`, and `POST api/support/notifications/{id}/read`. Separate employee and support DTO/query paths if that makes private-note exclusion easier to prove. Mutating requests should include `version`; return a conflict response if the record changed since it was loaded. Use same-origin/CSRF protection consistent with cookie authentication.

## 7. Notification delivery

The database notification is the reliable source for the in-app bell and unread count. Creating it in the same transaction as the public action ensures the employee can see the result even if email is unavailable. An email worker may read pending notifications and send to the current, verified `Users.Email`; do not trust an address supplied in a ticket. Email subject: `Ticket TKT-00001234 updated`. Body: short status, neutral summary, and an authenticated link. Do not include sensitive ticket descriptions, account data, attachments, or private notes. Record send attempts and safe error codes. A provider “sent” result does not prove delivery or reading. If email is not configured, in-app notification still works.

The reporter gets notifications for assignment, information request, public support reply, resolution, and closure. The assigned support agent gets one for employee replies and reopen. Avoid notifying a user about their own action. Group repeated updates where practical so a busy ticket does not flood mail. On resolution, show the complete public rectification summary in the ticket even after the ticket closes.

## 8. Security and banking constraints

- Authorize every endpoint on the server and recheck the `Users` account state. A society user sees only their own tickets, or their branch's tickets under the explicit Admin policy. A support user sees only granted branches. Never accept `BrCode`, reporter ID, or visibility from the client as authority.
- Keep internal notes out of employee list/detail APIs, notification text, exports, and email. Validate every referenced ticket and attachment by ID **and** `BrCode`/scope.
- Ticket content may contain sensitive financial information despite warnings. Limit who can read it, redact on request through a controlled process, define retention (proposed: 3 years, subject to the institution's policy), and keep access logs. Do not place descriptions in application logs.
- Ticketing must not alter a loan, deposit, voucher, business date, or Maker/Checker workflow. If a fix requires a financial correction, perform it through the authorised banking flow and reference its approved transaction ID in the ticket. Support agents do not gain transaction approval rights.
- Make schema changes additive and coordinate the SQL with deployment. Pilot with two branches to verify cross-branch isolation, then roll out. Existing PCARDB behavior must remain usable.

## 9. Delivery plan and acceptance checks

1. **Foundation:** agree support roles, branch grants, categories, privacy policy, and support hours; apply reviewed additive SQL; implement server authorization and ticket lifecycle.
2. **Employee experience:** create/list/detail/reply/acknowledge/reopen pages and in-app notifications. Add menu records for existing society roles.
3. **Support desk:** queue, assignment, internal notes, resolution preview, filters, event history, and support menus.
4. **Pilot:** use two test branches, named employees and support users; validate permissions, notification delivery, concurrent updates, and closure/reopen. Add email and attachments after their security and operations are tested.

Acceptance examples:

- Employee A creates a ticket; employee B in the same branch cannot read it unless authorised as society Admin. An employee in another branch cannot access it by changing the URL or request body.
- An agent without a branch grant cannot see that branch in queue, detail, search, attachment, notification, or export APIs.
- Resolution requires a public rectification summary. The employee sees the exact text in their ticket and an in-app notification; an email failure does not hide the result.
- A private note never appears in employee responses, email, export, or notification payloads.
- A double click, retry, or two simultaneous support updates does not duplicate a transition or overwrite the newer state; event and notification records remain consistent.
- Reopen restores active work and alerts the assignee. Closing leaves the thread and resolution readable.
- Ticket dates use real elapsed support time; banking business date changes do not change ticket age or SLA calculations.

## 10. Decisions to confirm before implementation

1. Should a society Admin see every employee's ticket, or only tickets explicitly shared with that Admin? **Recommended:** branch-wide Admin visibility, clearly disclosed in the raise-ticket form.
2. Who on your team will hold `SupportAgent` and `SupportLead`, and should support access cover every branch or an allow-list? **Recommended:** allow-list by default; all-branch only for named leads.
3. Is in-app delivery sufficient for the first pilot, and which mailbox/provider will send optional email? **Recommended:** in-app first; email after sender and recipient verification.
4. What are staffed support hours, holidays, escalation contact, and desired SLA targets? The table above is an initial proposal.
5. What retention period and attachment types are permitted for potentially sensitive ticket content?

## Repository references

- `CLAUDE.md` — active architecture, EF conventions, UI/menu integration, and database constraints.
- `specs/ecs-extension/19-multi-society-login-and-access-plan.md` — society access and tenant isolation.
- `specs/ecs-extension/28-user-management.md` — current named-user management.
- `specs/ecs-extension/26-society-admin-email-onboarding.md` — mail configuration and delivery caveats.

## Implementation notes (29 November 2026)

- `29-support-ticketing-system.sql` and `29-support-ticketing-system-menu.sql` were applied to the local `ECS` database on 29 November 2026. Other databases still need separate review and deployment. The left rail's persistent `?` opens My tickets, and the top bar's **Report an issue** opens the raise-ticket form. The menu script adds the role-filtered support desk queue.
- The first release implements ticket creation, scoped list/detail, public and private replies, triage, claim/assignment, status transitions, resolution, acknowledgement, reopen, withdrawal, duplicate closure, event history, and in-app notifications. The client supplies a request UUID for idempotent ticket creation; later updates use `version` for optimistic concurrency.
- When a linked primary ticket gets a public support update, each duplicate ticket receives a neutral public status message and notification. The primary ticket's text is not copied across reporters.
- `SupportAgent` and `SupportLead` are distinct user roles. Provision active support users through platform user management, then add reviewed branch grants in `support_agent_scope`. A `*` grant is an explicit all-branch privilege intended only for named leads. Society Admins have branch-wide ticket visibility, disclosed on the form.
- The seven-calendar-day auto-close worker is present but disabled until the schema is deployed. Enable it with `SupportTickets__AutoCloseEnabled=true` after the pilot database is ready.
- Email, attachments, staffed-hour SLA due dates, and broad support analytics await the decisions in §10. The in-app notification and ticket history work without email.
