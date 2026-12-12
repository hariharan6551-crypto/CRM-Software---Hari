ALTER TABLE clubcrm.roles ADD COLUMN IF NOT EXISTS is_active boolean NOT NULL DEFAULT true;
ALTER TABLE clubcrm.permissions ADD COLUMN IF NOT EXISTS is_active boolean NOT NULL DEFAULT true;
ALTER TABLE clubcrm.users ADD COLUMN IF NOT EXISTS restrict_to_assigned_venues boolean NOT NULL DEFAULT false;

CREATE TABLE IF NOT EXISTS clubcrm.module_catalog (
	slug varchar(60) PRIMARY KEY,
	title varchar(120) NOT NULL,
	is_active boolean NOT NULL DEFAULT true
);

CREATE TABLE IF NOT EXISTS clubcrm.venues (
	id uuid PRIMARY KEY,
	name varchar(120) NOT NULL UNIQUE,
	is_active boolean NOT NULL DEFAULT true
);

CREATE TABLE IF NOT EXISTS clubcrm.user_permissions (
	user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE CASCADE,
	permission_id uuid NOT NULL REFERENCES clubcrm.permissions(id) ON DELETE CASCADE,
	is_allowed boolean NOT NULL,
	is_active boolean NOT NULL DEFAULT true,
	PRIMARY KEY (user_id, permission_id)
);

CREATE TABLE IF NOT EXISTS clubcrm.user_venue_access (
	user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE CASCADE,
	venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE CASCADE,
	is_allowed boolean NOT NULL DEFAULT true,
	is_active boolean NOT NULL DEFAULT true,
	PRIMARY KEY (user_id, venue_id)
);

INSERT INTO clubcrm.venues (id, name, is_active)
SELECT md5('venue:' || record.id::text)::uuid, record.name, true
FROM clubcrm.club_module_records AS record
WHERE record.module_slug = 'venues'
ON CONFLICT (name) DO NOTHING;

CREATE OR REPLACE FUNCTION clubcrm.sync_venue_catalog_from_module_record()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
	IF TG_OP = 'DELETE' THEN
		IF OLD.module_slug = 'venues' THEN
			UPDATE clubcrm.venues SET is_active = false WHERE id = md5(OLD.id::text)::uuid;
		END IF;
		RETURN OLD;
	END IF;

	IF TG_OP = 'UPDATE' AND OLD.module_slug = 'venues' AND NEW.module_slug <> 'venues' THEN
		UPDATE clubcrm.venues SET is_active = false WHERE id = md5(OLD.id::text)::uuid;
	END IF;

	IF NEW.module_slug = 'venues' THEN
		INSERT INTO clubcrm.venues (id, name, is_active)
		VALUES (md5(NEW.id::text)::uuid, NEW.name, lower(NEW.status) NOT IN ('inactive', 'archived', 'deleted'))
		ON CONFLICT (id) DO UPDATE
		SET name = EXCLUDED.name, is_active = EXCLUDED.is_active;
	END IF;
	RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER trg_sync_venue_catalog_from_module_record
AFTER INSERT OR UPDATE OF module_slug, name, status OR DELETE
ON clubcrm.club_module_records
FOR EACH ROW
EXECUTE FUNCTION clubcrm.sync_venue_catalog_from_module_record();

CREATE TABLE IF NOT EXISTS clubcrm.login_history (
	id uuid PRIMARY KEY,
	user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	email varchar(200) NOT NULL,
	succeeded boolean NOT NULL,
	remote_ip inet,
	user_agent varchar(512),
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_login_history_user_created
	ON clubcrm.login_history (user_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_user_permissions_active
	ON clubcrm.user_permissions (user_id, permission_id) WHERE is_active;
CREATE INDEX IF NOT EXISTS ix_user_venue_access_active
	ON clubcrm.user_venue_access (user_id, venue_id) WHERE is_active;

INSERT INTO clubcrm.roles (id, name, is_active) VALUES
	('a0000000-0000-4000-8000-000000000004', 'Super Administrator', true),
	('a0000000-0000-4000-8000-000000000005', 'Administrator', true),
	('a0000000-0000-4000-8000-000000000006', 'Supervisor', true),
	('a0000000-0000-4000-8000-000000000007', 'Receptionist', true),
	('a0000000-0000-4000-8000-000000000008', 'Cashier', true),
	('a0000000-0000-4000-8000-000000000009', 'Gaming Operator', true),
	('a0000000-0000-4000-8000-000000000010', 'Marketing Staff', true),
	('a0000000-0000-4000-8000-000000000011', 'Reports Viewer', true),
	('a0000000-0000-4000-8000-000000000012', 'Manager', true)
ON CONFLICT (name) DO NOTHING;

INSERT INTO clubcrm.module_catalog (slug, title, is_active) VALUES
	('dashboard', 'Dashboard', true),
	('organization', 'Organization', true),
	('venues', 'Venues', true),
	('members', 'Members', true),
	('memberships', 'Memberships', true),
	('gaming-stations', 'Gaming Stations', true),
	('bookings', 'Bookings', true),
	('gaming-sessions', 'Gaming Sessions', true),
	('tickets-events', 'Tickets & Events', true),
	('rewards', 'Rewards', true),
	('promotions', 'Promotions', true),
	('campaigns', 'Campaigns', true),
	('payments-finance', 'Payments & Finance', true),
	('customer-support', 'Customer Support', true),
	('employees', 'Employees', true),
	('reports-analytics', 'Reports & Analytics', true),
	('website-cms', 'Website CMS', true),
	('users-access', 'Users & Access', true),
	('settings', 'Settings', true)
ON CONFLICT (slug) DO NOTHING;

INSERT INTO clubcrm.permissions (id, code, description, is_active)
SELECT md5(module.slug || '.' || action.name)::uuid,
	   module.slug || '.' || lower(action.name),
	   action.name || ' ' || module.title,
	   true
FROM clubcrm.module_catalog AS module
CROSS JOIN (VALUES ('View'), ('Create'), ('Edit'), ('Delete'), ('Approve'), ('Export'), ('Manage')) AS action(name)
ON CONFLICT (code) DO NOTHING;

INSERT INTO clubcrm.role_permissions (role_id, permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles AS role
CROSS JOIN clubcrm.permissions AS permission
WHERE role.name IN ('Super Administrator', 'Administrator')
  AND permission.is_active
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions (role_id, permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles AS role
JOIN clubcrm.module_catalog AS module ON module.is_active
JOIN clubcrm.permissions AS permission ON permission.code = module.slug || '.view' AND permission.is_active
WHERE (role.name = 'Manager' AND module.slug NOT IN ('users-access', 'settings'))
   OR (role.name = 'Supervisor' AND module.slug IN ('dashboard', 'members', 'memberships', 'bookings', 'gaming-stations', 'gaming-sessions', 'tickets-events', 'customer-support'))
   OR (role.name = 'Receptionist' AND module.slug IN ('dashboard', 'members', 'memberships', 'bookings', 'tickets-events'))
   OR (role.name = 'Cashier' AND module.slug IN ('dashboard', 'members', 'memberships', 'payments-finance'))
   OR (role.name = 'Gaming Operator' AND module.slug IN ('dashboard', 'gaming-stations', 'bookings', 'gaming-sessions'))
   OR (role.name = 'Marketing Staff' AND module.slug IN ('dashboard', 'members', 'rewards', 'promotions', 'campaigns'))
   OR (role.name = 'Reports Viewer' AND module.slug IN ('dashboard', 'reports-analytics'))
ON CONFLICT DO NOTHING;

GRANT SELECT, INSERT, UPDATE ON clubcrm.users, clubcrm.user_roles, clubcrm.roles,
	clubcrm.permissions, clubcrm.role_permissions, clubcrm.user_permissions,
	clubcrm.module_catalog, clubcrm.venues, clubcrm.user_venue_access TO crm_app;
GRANT DELETE ON clubcrm.user_roles, clubcrm.role_permissions,
	clubcrm.user_permissions, clubcrm.user_venue_access TO crm_app;
GRANT SELECT, INSERT ON clubcrm.login_history TO crm_app;
GRANT INSERT ON clubcrm.audit_logs TO crm_app;
GRANT USAGE ON SCHEMA clubcrm TO crm_app;