BEGIN;

CREATE TABLE IF NOT EXISTS clubcrm.support_tickets (
	id uuid PRIMARY KEY,
	member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
	customer_name varchar(120) NOT NULL,
	customer_email varchar(200),
	category varchar(60) NOT NULL,
	subject varchar(160) NOT NULL,
	description varchar(3000) NOT NULL,
	priority varchar(16) NOT NULL DEFAULT 'Normal'
		CHECK (priority IN ('Low', 'Normal', 'High', 'Urgent')),
	status varchar(20) NOT NULL DEFAULT 'Open'
		CHECK (status IN ('Open', 'In Progress', 'Waiting', 'Resolved', 'Closed')),
	assigned_to_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
	updated_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	created_at timestamptz NOT NULL DEFAULT now(),
	updated_at timestamptz NOT NULL DEFAULT now(),
	resolved_at timestamptz,
	closed_at timestamptz
);

CREATE TABLE IF NOT EXISTS clubcrm.support_ticket_comments (
	id uuid PRIMARY KEY,
	ticket_id uuid NOT NULL REFERENCES clubcrm.support_tickets(id) ON DELETE RESTRICT,
	author_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
	body varchar(3000) NOT NULL,
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_support_tickets_venue_status_updated
	ON clubcrm.support_tickets (venue_id, status, updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_support_tickets_member_history
	ON clubcrm.support_tickets (member_id, created_at DESC) WHERE member_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_support_tickets_assignee_status
	ON clubcrm.support_tickets (assigned_to_user_id, status, updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_support_comments_ticket_history
	ON clubcrm.support_ticket_comments (ticket_id, created_at, id);

DO $support_audit$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='support_tickets_audit' AND tgrelid='clubcrm.support_tickets'::regclass) THEN
		CREATE TRIGGER support_tickets_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.support_tickets
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='support_ticket_comments_audit' AND tgrelid='clubcrm.support_ticket_comments'::regclass) THEN
		CREATE TRIGGER support_ticket_comments_audit AFTER INSERT ON clubcrm.support_ticket_comments
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
END
$support_audit$;

GRANT SELECT, INSERT, UPDATE ON clubcrm.support_tickets TO crm_app;
GRANT SELECT, INSERT ON clubcrm.support_ticket_comments TO crm_app;
GRANT INSERT ON clubcrm.audit_logs TO crm_app;

COMMIT;
