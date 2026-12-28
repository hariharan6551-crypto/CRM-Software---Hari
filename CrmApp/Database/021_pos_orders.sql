-- CLUBNEX point-of-sale orders for venue F&B and merchandise.
-- Cashier-confirmed transactions only; no payment gateway is implied by this migration.
BEGIN;
CREATE TABLE IF NOT EXISTS clubcrm.pos_orders (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 order_number varchar(40) NOT NULL UNIQUE,
 venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
 member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
 currency_code char(3) NOT NULL CHECK(currency_code ~ '^[A-Z]{3}$'),
 subtotal numeric(12,2) NOT NULL CHECK(subtotal>=0),
 tax_amount numeric(12,2) NOT NULL DEFAULT 0 CHECK(tax_amount>=0),
 discount_amount numeric(12,2) NOT NULL DEFAULT 0 CHECK(discount_amount>=0),
 total_amount numeric(12,2) NOT NULL CHECK(total_amount>0),
 payment_method varchar(20) NOT NULL CHECK(payment_method IN ('Cash','Card','UPI')),
 status varchar(16) NOT NULL DEFAULT 'Paid' CHECK(status IN ('Paid','Voided','Refunded')),
 created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 paid_at timestamptz NOT NULL DEFAULT now(),
 created_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS clubcrm.pos_order_items (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 order_id uuid NOT NULL REFERENCES clubcrm.pos_orders(id) ON DELETE RESTRICT,
 item_id uuid NOT NULL REFERENCES clubcrm.inventory_items(id) ON DELETE RESTRICT,
 item_name_snapshot varchar(160) NOT NULL,
 sku_snapshot varchar(60) NOT NULL,
 quantity numeric(14,3) NOT NULL CHECK(quantity>0),
 unit_price numeric(12,2) NOT NULL CHECK(unit_price>=0),
 line_total numeric(12,2) NOT NULL CHECK(line_total>=0)
);
CREATE INDEX IF NOT EXISTS ix_pos_orders_venue_paid ON clubcrm.pos_orders(venue_id,paid_at DESC);
CREATE INDEX IF NOT EXISTS ix_pos_orders_member_paid ON clubcrm.pos_orders(member_id,paid_at DESC);
CREATE INDEX IF NOT EXISTS ix_pos_order_items_order ON clubcrm.pos_order_items(order_id);
INSERT INTO clubcrm.module_catalog(slug,title,is_active) VALUES ('pos','POS & F&B Sales',true)
ON CONFLICT(slug) DO UPDATE SET title=EXCLUDED.title,is_active=true;
INSERT INTO clubcrm.permissions(id,code,description,is_active)
SELECT md5('pos.'||action.name)::uuid,'pos.'||action.name,action.description,true
FROM (VALUES ('view','View point-of-sale orders'),('create','Create venue POS sales'),('approve','Confirm POS payment'),('manage','Manage POS operations')) action(name,description)
ON CONFLICT(code) DO UPDATE SET description=EXCLUDED.description,is_active=true;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id,permission.id FROM clubcrm.roles role JOIN clubcrm.permissions permission ON permission.code='pos.view'
WHERE role.name IN ('Super Administrator','Administrator','Manager','Supervisor','Cashier')
ON CONFLICT DO NOTHING;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id,permission.id FROM clubcrm.roles role JOIN clubcrm.permissions permission ON permission.code IN ('pos.create','pos.approve')
WHERE role.name IN ('Super Administrator','Administrator','Manager','Cashier')
ON CONFLICT DO NOTHING;
GRANT SELECT,INSERT,UPDATE ON clubcrm.pos_orders,clubcrm.pos_order_items TO crm_app;
GRANT INSERT ON clubcrm.payment_transactions TO crm_app;
COMMIT;
