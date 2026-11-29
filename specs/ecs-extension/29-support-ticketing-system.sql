-- Apply only after reviewing on the target PostgreSQL development database.
-- Additive ticket-domain schema. No banking tables or business-day logic change.
BEGIN;

CREATE SEQUENCE IF NOT EXISTS support_ticket_id_seq;
CREATE SEQUENCE IF NOT EXISTS support_message_id_seq;
CREATE SEQUENCE IF NOT EXISTS support_event_id_seq;
CREATE SEQUENCE IF NOT EXISTS support_notification_id_seq;

CREATE TABLE IF NOT EXISTS support_ticket (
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
CREATE INDEX IF NOT EXISTS support_ticket_reporter_ix ON support_ticket (brcode, reporter_user_id, updated_at DESC);
CREATE UNIQUE INDEX IF NOT EXISTS support_ticket_request_ux ON support_ticket (reporter_user_id, client_request_id);
CREATE INDEX IF NOT EXISTS support_ticket_queue_ix ON support_ticket (status, priority, updated_at DESC) WHERE ticket_delete = false;
CREATE INDEX IF NOT EXISTS support_ticket_branch_queue_ix ON support_ticket (brcode, status, updated_at DESC) WHERE ticket_delete = false;
CREATE INDEX IF NOT EXISTS support_ticket_assignee_ix ON support_ticket (assignee_user_id, status, updated_at DESC);

CREATE TABLE IF NOT EXISTS support_message (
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
CREATE INDEX IF NOT EXISTS support_message_thread_ix ON support_message (brcode, ticket_id, created_at, id);

CREATE TABLE IF NOT EXISTS support_event (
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
CREATE INDEX IF NOT EXISTS support_event_ticket_ix ON support_event (brcode, ticket_id, occurred_at, id);

CREATE TABLE IF NOT EXISTS support_notification (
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
CREATE INDEX IF NOT EXISTS support_notification_inbox_ix ON support_notification (recipient_user_id, read_at, created_at DESC);

CREATE TABLE IF NOT EXISTS support_agent_scope (
    user_id numeric(18,0) NOT NULL,
    brcode text NOT NULL,
    granted_by_user_id numeric(18,0) NOT NULL,
    granted_at timestamp without time zone NOT NULL,
    revoked_at timestamp without time zone,
    PRIMARY KEY (user_id, brcode, granted_at)
);
CREATE UNIQUE INDEX IF NOT EXISTS support_agent_scope_active_ux ON support_agent_scope (user_id, brcode) WHERE revoked_at IS NULL;

COMMIT;

-- Provision named support users through the platform user-management page, then
-- grant specific branches in a reviewed operation. A '*' grant is for named leads only.
-- Example (replace IDs and branch; do not execute verbatim):
-- INSERT INTO support_agent_scope (user_id, brcode, granted_by_user_id, granted_at)
-- VALUES (123, '11005', 456, (now() AT TIME ZONE 'UTC'));
