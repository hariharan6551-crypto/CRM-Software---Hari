BEGIN;

ALTER TABLE clubcrm.venues
	ADD COLUMN IF NOT EXISTS max_capacity integer;
DO $venue_capacity_constraint$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_venues_max_capacity' AND conrelid='clubcrm.venues'::regclass) THEN
		ALTER TABLE clubcrm.venues ADD CONSTRAINT ck_venues_max_capacity
			CHECK (max_capacity IS NULL OR max_capacity > 0);
	END IF;
END
$venue_capacity_constraint$;

CREATE TABLE IF NOT EXISTS clubcrm.venue_entries (
	id uuid PRIMARY KEY,
	venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
	member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	host_member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	person_name varchar(120) NOT NULL,
	access_type varchar(24) NOT NULL CHECK (access_type IN ('Member', 'Guest', 'Visitor', 'Day Pass', 'Event Attendee', 'Temporary Access')),
	entry_token uuid NOT NULL UNIQUE,
	entered_at timestamptz NOT NULL DEFAULT now(),
	entered_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
	exited_at timestamptz,
	exited_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	notes varchar(500),
	created_at timestamptz NOT NULL DEFAULT now(),
	CHECK (exited_at IS NULL OR exited_at >= entered_at),
	CHECK ((access_type = 'Member' AND member_id IS NOT NULL) OR (access_type <> 'Member' AND member_id IS NULL)),
	CHECK ((access_type <> 'Guest') OR host_member_id IS NOT NULL)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_venue_entries_active_member
	ON clubcrm.venue_entries (venue_id, member_id)
	WHERE member_id IS NOT NULL AND exited_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_venue_entries_occupancy
	ON clubcrm.venue_entries (venue_id, entered_at DESC) WHERE exited_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_venue_entries_daily_admissions
	ON clubcrm.venue_entries (venue_id, entered_at DESC);
CREATE INDEX IF NOT EXISTS ix_venue_entries_member_history
	ON clubcrm.venue_entries (member_id, entered_at DESC) WHERE member_id IS NOT NULL;

DO $venue_entry_audit$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='venue_entries_audit' AND tgrelid='clubcrm.venue_entries'::regclass) THEN
		CREATE TRIGGER venue_entries_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.venue_entries
			FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
END
$venue_entry_audit$;

INSERT INTO clubcrm.permissions (id, code, description, is_active)
SELECT md5('venues.' || action.name)::uuid,
	   'venues.' || lower(action.name),
	action.name || ' Venue Entry', true
FROM (VALUES ('View'), ('Create'), ('Edit'), ('Manage')) AS action(name)
ON CONFLICT (code) DO UPDATE SET is_active=true;

INSERT INTO clubcrm.role_permissions (role_id, permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles AS role
JOIN clubcrm.permissions AS permission ON permission.code LIKE 'venues.%' AND permission.is_active
WHERE role.name IN ('Super Administrator', 'Administrator')
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions (role_id, permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles AS role
JOIN clubcrm.permissions AS permission
  ON permission.code = 'venues.view' AND permission.is_active
WHERE role.name IN ('Manager', 'Supervisor', 'Receptionist')
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions (role_id, permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles AS role
JOIN clubcrm.permissions AS permission
  ON permission.code IN ('venues.create', 'venues.edit') AND permission.is_active
WHERE role.name IN ('Manager', 'Supervisor', 'Receptionist')
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions (role_id, permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles AS role
JOIN clubcrm.permissions AS permission
  ON permission.code IN ('bookings.create', 'bookings.edit', 'gaming-sessions.create', 'gaming-sessions.edit')
 AND permission.is_active
WHERE role.name = 'Gaming Operator'
ON CONFLICT DO NOTHING;

GRANT SELECT, INSERT, UPDATE ON clubcrm.venue_entries TO crm_app;
GRANT SELECT, INSERT, UPDATE ON clubcrm.venues TO crm_app;
GRANT INSERT ON clubcrm.audit_logs TO crm_app;

COMMIT;
