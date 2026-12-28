-- CLUBNEX workforce operations for gaming clubs and entertainment venues.
-- Additive migration: attendance, shift roster and operational task tracking.
BEGIN;

CREATE TABLE IF NOT EXISTS clubcrm.staff_shifts (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
    staff_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    role_title varchar(100) NOT NULL,
    starts_at timestamptz NOT NULL,
    ends_at timestamptz NOT NULL,
    status varchar(20) NOT NULL DEFAULT 'Scheduled'
        CHECK (status IN ('Scheduled','Confirmed','Completed','Cancelled')),
    notes varchar(500),
    created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    CHECK (ends_at > starts_at)
);

CREATE TABLE IF NOT EXISTS clubcrm.staff_attendance (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
    staff_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    shift_id uuid REFERENCES clubcrm.staff_shifts(id) ON DELETE SET NULL,
    check_in_at timestamptz NOT NULL DEFAULT now(),
    check_out_at timestamptz,
    check_in_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    check_out_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    notes varchar(500),
    CHECK (check_out_at IS NULL OR check_out_at >= check_in_at)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_staff_attendance_one_open_shift
    ON clubcrm.staff_attendance(staff_user_id) WHERE check_out_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_staff_attendance_venue_day
    ON clubcrm.staff_attendance(venue_id, check_in_at DESC);
CREATE INDEX IF NOT EXISTS ix_staff_attendance_staff_day
    ON clubcrm.staff_attendance(staff_user_id, check_in_at DESC);
CREATE INDEX IF NOT EXISTS ix_staff_shifts_venue_start
    ON clubcrm.staff_shifts(venue_id, starts_at);
CREATE INDEX IF NOT EXISTS ix_staff_shifts_user_start
    ON clubcrm.staff_shifts(staff_user_id, starts_at);

CREATE TABLE IF NOT EXISTS clubcrm.staff_tasks (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
    assigned_to_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    title varchar(160) NOT NULL,
    description varchar(2000),
    priority varchar(16) NOT NULL DEFAULT 'Normal'
        CHECK (priority IN ('Low','Normal','High','Urgent')),
    status varchar(20) NOT NULL DEFAULT 'Open'
        CHECK (status IN ('Open','In Progress','Blocked','Completed','Cancelled')),
    due_at timestamptz,
    created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    completed_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_staff_tasks_venue_status_due
    ON clubcrm.staff_tasks(venue_id, status, due_at);
CREATE INDEX IF NOT EXISTS ix_staff_tasks_assignee_status_due
    ON clubcrm.staff_tasks(assigned_to_user_id, status, due_at);

INSERT INTO clubcrm.module_catalog(slug,title,is_active)
VALUES ('workforce','Workforce & Staff Operations',true)
ON CONFLICT (slug) DO UPDATE SET title=EXCLUDED.title, is_active=true;

INSERT INTO clubcrm.permissions(id,code,description,is_active)
SELECT md5('workforce.'||action.name)::uuid,
       'workforce.'||action.name,
       action.description,
       true
FROM (VALUES
 ('view','View workforce operations'),
 ('create','Create shifts and staff tasks'),
 ('edit','Update attendance and task status'),
 ('delete','Cancel workforce records'),
 ('manage','Manage workforce configuration')
) AS action(name,description)
ON CONFLICT (code) DO UPDATE SET description=EXCLUDED.description,is_active=true;

INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles role
JOIN clubcrm.permissions permission ON permission.code='workforce.view'
WHERE role.name IN ('Super Administrator','Administrator','Manager','Supervisor')
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles role
JOIN clubcrm.permissions permission ON permission.code IN ('workforce.create','workforce.edit')
WHERE role.name IN ('Super Administrator','Administrator','Manager')
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id, permission.id
FROM clubcrm.roles role
JOIN clubcrm.permissions permission ON permission.code='workforce.edit'
WHERE role.name IN ('Super Administrator','Administrator','Manager','Supervisor','Receptionist','Cashier','Gaming Operator','Marketing Staff')
ON CONFLICT DO NOTHING;

GRANT SELECT, INSERT, UPDATE ON clubcrm.staff_shifts, clubcrm.staff_attendance, clubcrm.staff_tasks TO crm_app;
GRANT USAGE ON SCHEMA clubcrm TO crm_app;

COMMIT;
