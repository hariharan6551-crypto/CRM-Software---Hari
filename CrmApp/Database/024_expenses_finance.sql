BEGIN;
CREATE TABLE IF NOT EXISTS clubcrm.expenses (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 expense_number varchar(40) NOT NULL UNIQUE,
 venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
 category varchar(40) NOT NULL CHECK(category IN ('Rent','Utilities','Payroll','F&B Purchases','Gaming Equipment','Maintenance','Marketing','Supplies','Events','Other')),
 description varchar(240) NOT NULL, vendor_name varchar(160) NOT NULL,
 amount numeric(12,2) NOT NULL CHECK(amount>0), currency_code char(3) NOT NULL DEFAULT 'INR' CHECK(currency_code ~ '^[A-Z]{3}$'),
 payment_method varchar(24) NOT NULL CHECK(payment_method IN ('Cash','Bank Transfer','Card','UPI')),
 expense_date date NOT NULL, reference varchar(100),
 status varchar(16) NOT NULL DEFAULT 'Draft' CHECK(status IN ('Draft','Approved','Paid','Rejected')),
 created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 approved_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 paid_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 approved_at timestamptz,paid_at timestamptz,created_at timestamptz NOT NULL DEFAULT now(),updated_at timestamptz NOT NULL DEFAULT now());
CREATE INDEX IF NOT EXISTS ix_expenses_venue_date ON clubcrm.expenses(venue_id,expense_date DESC);
CREATE INDEX IF NOT EXISTS ix_expenses_status_date ON clubcrm.expenses(status,expense_date DESC);
INSERT INTO clubcrm.permissions(id,code,description,is_active)
SELECT md5('payments-finance.'||a.name)::uuid,'payments-finance.'||a.name,a.description,true
FROM (VALUES ('view','View payments and finance'),('create','Create venue expenses'),('approve','Approve and pay venue expenses')) a(name,description)
ON CONFLICT(code) DO UPDATE SET description=EXCLUDED.description,is_active=true;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT r.id,p.id FROM clubcrm.roles r JOIN clubcrm.permissions p ON p.code IN ('payments-finance.create','payments-finance.approve')
WHERE r.name IN ('Super Administrator','Administrator','Manager') ON CONFLICT DO NOTHING;
GRANT SELECT,INSERT,UPDATE ON clubcrm.expenses TO crm_app;
COMMIT;