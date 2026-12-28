-- CLUBNEX member engagement: call history, follow-ups and birthday reminders.
-- This module is for gaming-club member retention and venue communications.
BEGIN;

CREATE TABLE IF NOT EXISTS clubcrm.member_interactions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    member_id uuid NOT NULL REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
    staff_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
    interaction_type varchar(20) NOT NULL
        CHECK (interaction_type IN ('Call','Email','SMS','WhatsApp','Visit','Note')),
    subject varchar(160) NOT NULL,
    notes varchar(3000),
    occurred_at timestamptz NOT NULL DEFAULT now(),
    follow_up_at timestamptz,
    follow_up_status varchar(16) NOT NULL DEFAULT 'None'
        CHECK (follow_up_status IN ('None','Pending','Completed','Cancelled')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_member_interactions_member_date
    ON clubcrm.member_interactions(member_id, occurred_at DESC);
CREATE INDEX IF NOT EXISTS ix_member_interactions_followup
    ON clubcrm.member_interactions(follow_up_at)
    WHERE follow_up_status='Pending' AND follow_up_at IS NOT NULL;

INSERT INTO clubcrm.module_catalog(slug,title,is_active)
VALUES ('member-engagement','Member Engagement',true)
ON CONFLICT (slug) DO UPDATE SET title=EXCLUDED.title,is_active=true;

INSERT INTO clubcrm.permissions(id,code,description,is_active)
SELECT md5('member-engagement.'||action.name)::uuid,
       'member-engagement.'||action.name,action.description,true
FROM (VALUES
 ('view','View member engagement history and reminders'),
 ('create','Log member interactions and follow-ups'),
 ('edit','Update member follow-up status'),
 ('manage','Manage member engagement')
) action(name,description)
ON CONFLICT (code) DO UPDATE SET description=EXCLUDED.description,is_active=true;

INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id,permission.id FROM clubcrm.roles role
JOIN clubcrm.permissions permission ON permission.code='member-engagement.view'
WHERE role.name IN ('Super Administrator','Administrator','Manager','Supervisor','Marketing Staff')
ON CONFLICT DO NOTHING;

INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id,permission.id FROM clubcrm.roles role
JOIN clubcrm.permissions permission ON permission.code IN ('member-engagement.create','member-engagement.edit')
WHERE role.name IN ('Super Administrator','Administrator','Manager','Marketing Staff')
ON CONFLICT DO NOTHING;

GRANT SELECT,INSERT,UPDATE ON clubcrm.member_interactions TO crm_app;
COMMIT;
