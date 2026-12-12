BEGIN;

ALTER TABLE clubcrm.gaming_machines
	ADD COLUMN IF NOT EXISTS hourly_rate numeric(10,2),
	ADD COLUMN IF NOT EXISTS created_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS updated_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL;
DO $machine_rate_constraint$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_gaming_machines_hourly_rate' AND conrelid='clubcrm.gaming_machines'::regclass) THEN
		ALTER TABLE clubcrm.gaming_machines ADD CONSTRAINT ck_gaming_machines_hourly_rate
			CHECK (hourly_rate IS NULL OR hourly_rate >= 0);
	END IF;
END
$machine_rate_constraint$;

CREATE TABLE IF NOT EXISTS clubcrm.bookings (
	id uuid PRIMARY KEY,
	member_id uuid NOT NULL REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	machine_id uuid NOT NULL REFERENCES clubcrm.gaming_machines(id) ON DELETE RESTRICT,
	starts_at timestamptz NOT NULL,
	ends_at timestamptz NOT NULL,
	status varchar(24) NOT NULL DEFAULT 'Pending' CHECK (status IN ('Pending', 'Confirmed', 'In Progress', 'Completed', 'Cancelled')),
	idempotency_key varchar(100) NOT NULL UNIQUE,
	notes varchar(500),
	created_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	updated_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	created_at timestamptz NOT NULL DEFAULT now(),
	updated_at timestamptz NOT NULL DEFAULT now(),
	CHECK (ends_at > starts_at)
);
ALTER TABLE clubcrm.bookings
	ADD COLUMN IF NOT EXISTS updated_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL;
CREATE INDEX IF NOT EXISTS ix_bookings_machine_schedule ON clubcrm.bookings (machine_id, starts_at, ends_at)
	WHERE status IN ('Pending', 'Confirmed', 'In Progress');
CREATE INDEX IF NOT EXISTS ix_bookings_member_history ON clubcrm.bookings (member_id, starts_at DESC);

ALTER TABLE clubcrm.gaming_activities
	ADD COLUMN IF NOT EXISTS booking_id uuid UNIQUE REFERENCES clubcrm.bookings(id) ON DELETE RESTRICT,
	ADD COLUMN IF NOT EXISTS paused_at timestamptz,
	ADD COLUMN IF NOT EXISTS paused_seconds integer NOT NULL DEFAULT 0,
	ADD COLUMN IF NOT EXISTS hourly_rate numeric(10,2),
	ADD COLUMN IF NOT EXISTS started_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS completed_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS updated_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS updated_at timestamptz NOT NULL DEFAULT now();
DO $activity_constraints$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_gaming_activity_session_status' AND conrelid='clubcrm.gaming_activities'::regclass) THEN
		ALTER TABLE clubcrm.gaming_activities ADD CONSTRAINT ck_gaming_activity_session_status
			CHECK (status IN ('Running', 'Paused', 'Completed', 'Cancelled'));
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_gaming_activity_paused_seconds' AND conrelid='clubcrm.gaming_activities'::regclass) THEN
		ALTER TABLE clubcrm.gaming_activities ADD CONSTRAINT ck_gaming_activity_paused_seconds CHECK (paused_seconds >= 0);
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_gaming_activity_hourly_rate' AND conrelid='clubcrm.gaming_activities'::regclass) THEN
		ALTER TABLE clubcrm.gaming_activities ADD CONSTRAINT ck_gaming_activity_hourly_rate CHECK (hourly_rate IS NULL OR hourly_rate >= 0);
	END IF;
END
$activity_constraints$;
CREATE UNIQUE INDEX IF NOT EXISTS ux_gaming_activities_active_machine ON clubcrm.gaming_activities (machine_id)
	WHERE ended_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_gaming_activities_member_history ON clubcrm.gaming_activities (member_id, started_at DESC);

DO $booking_audit$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='bookings_audit' AND tgrelid='clubcrm.bookings'::regclass) THEN
		CREATE TRIGGER bookings_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.bookings
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='gaming_activities_audit' AND tgrelid='clubcrm.gaming_activities'::regclass) THEN
		CREATE TRIGGER gaming_activities_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.gaming_activities
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='gaming_machines_audit' AND tgrelid='clubcrm.gaming_machines'::regclass) THEN
		CREATE TRIGGER gaming_machines_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.gaming_machines
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
END
$booking_audit$;

GRANT SELECT, INSERT, UPDATE ON clubcrm.bookings TO crm_app;
GRANT SELECT, INSERT, UPDATE ON clubcrm.gaming_activities TO crm_app;
GRANT SELECT, INSERT, UPDATE ON clubcrm.gaming_machines TO crm_app;
GRANT INSERT ON clubcrm.notifications TO crm_app;
GRANT INSERT ON clubcrm.audit_logs TO crm_app;

COMMIT;
