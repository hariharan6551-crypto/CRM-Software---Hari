BEGIN;

ALTER TABLE clubcrm.club_module_records
	ADD COLUMN IF NOT EXISTS event_category varchar(80),
	ADD COLUMN IF NOT EXISTS event_capacity integer,
	ADD COLUMN IF NOT EXISTS currency_code char(3);

DO $event_constraints$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_module_event_capacity' AND conrelid='clubcrm.club_module_records'::regclass) THEN
		ALTER TABLE clubcrm.club_module_records ADD CONSTRAINT ck_module_event_capacity
			CHECK (event_capacity IS NULL OR event_capacity > 0);
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_module_event_currency' AND conrelid='clubcrm.club_module_records'::regclass) THEN
		ALTER TABLE clubcrm.club_module_records ADD CONSTRAINT ck_module_event_currency
			CHECK (currency_code IS NULL OR currency_code ~ '^[A-Z]{3}$');
	END IF;
END
$event_constraints$;

ALTER TABLE clubcrm.tickets
	ADD COLUMN IF NOT EXISTS event_record_id uuid REFERENCES clubcrm.club_module_records(id) ON DELETE RESTRICT,
	ADD COLUMN IF NOT EXISTS payment_id uuid REFERENCES clubcrm.payment_transactions(id) ON DELETE RESTRICT,
	ADD COLUMN IF NOT EXISTS idempotency_key varchar(100),
	ADD COLUMN IF NOT EXISTS issued_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS checked_in_at timestamptz,
	ADD COLUMN IF NOT EXISTS checked_in_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS cancelled_at timestamptz,
	ADD COLUMN IF NOT EXISTS cancelled_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS refunded_at timestamptz,
	ADD COLUMN IF NOT EXISTS refunded_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_tickets_idempotency_key
	ON clubcrm.tickets (idempotency_key) WHERE idempotency_key IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_tickets_event_status ON clubcrm.tickets (event_record_id, status, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_tickets_checkin_created ON clubcrm.tickets (event_record_id, checked_in_at DESC) WHERE checked_in_at IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_module_event_calendar ON clubcrm.club_module_records (scheduled_at, status)
	WHERE module_slug='tickets-events';

DO $ticket_audit$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='tickets_audit' AND tgrelid='clubcrm.tickets'::regclass) THEN
		CREATE TRIGGER tickets_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.tickets
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
END
$ticket_audit$;

GRANT SELECT, INSERT, UPDATE ON clubcrm.tickets TO crm_app;
GRANT SELECT, INSERT, UPDATE ON clubcrm.club_module_records TO crm_app;
GRANT UPDATE (status, metadata) ON clubcrm.payment_transactions TO crm_app;
GRANT INSERT ON clubcrm.audit_logs TO crm_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA clubcrm TO crm_app;

COMMIT;
