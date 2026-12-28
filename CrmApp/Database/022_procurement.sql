BEGIN;
CREATE TABLE IF NOT EXISTS clubcrm.suppliers (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
 supplier_code varchar(40) NOT NULL, name varchar(160) NOT NULL, contact_name varchar(120), email varchar(200), phone varchar(40),
 address text, tax_registration_number varchar(40), is_active boolean NOT NULL DEFAULT true,
 created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT, created_at timestamptz NOT NULL DEFAULT now(),
 UNIQUE(venue_id,supplier_code));
CREATE TABLE IF NOT EXISTS clubcrm.purchase_orders (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), order_number varchar(40) NOT NULL UNIQUE,
 venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
 supplier_id uuid NOT NULL REFERENCES clubcrm.suppliers(id) ON DELETE RESTRICT,
 status varchar(16) NOT NULL DEFAULT 'Draft' CHECK(status IN ('Draft','Ordered','PartiallyReceived','Received','Cancelled')),
 expected_at date, supplier_invoice_number varchar(80), notes varchar(1000),
 subtotal numeric(12,2) NOT NULL DEFAULT 0 CHECK(subtotal>=0),
 created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 received_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 received_at timestamptz, created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now());
CREATE TABLE IF NOT EXISTS clubcrm.purchase_order_items (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), purchase_order_id uuid NOT NULL REFERENCES clubcrm.purchase_orders(id) ON DELETE RESTRICT,
 item_id uuid NOT NULL REFERENCES clubcrm.inventory_items(id) ON DELETE RESTRICT,
 item_name_snapshot varchar(160) NOT NULL, sku_snapshot varchar(60) NOT NULL,
 quantity_ordered numeric(14,3) NOT NULL CHECK(quantity_ordered>0),
 quantity_received numeric(14,3) NOT NULL DEFAULT 0 CHECK(quantity_received>=0 AND quantity_received<=quantity_ordered),
 unit_cost numeric(12,2) NOT NULL CHECK(unit_cost>=0), line_total numeric(12,2) NOT NULL CHECK(line_total>=0),
 UNIQUE(purchase_order_id,item_id));
CREATE INDEX IF NOT EXISTS ix_suppliers_venue_active ON clubcrm.suppliers(venue_id,is_active,name);
CREATE INDEX IF NOT EXISTS ix_purchase_orders_venue_date ON clubcrm.purchase_orders(venue_id,created_at DESC);
CREATE INDEX IF NOT EXISTS ix_purchase_order_items_order ON clubcrm.purchase_order_items(purchase_order_id);
INSERT INTO clubcrm.module_catalog(slug,title,is_active) VALUES ('procurement','Suppliers & Purchasing',true)
ON CONFLICT(slug) DO UPDATE SET title=EXCLUDED.title,is_active=true;
INSERT INTO clubcrm.permissions(id,code,description,is_active)
SELECT md5('procurement.'||a.name)::uuid,'procurement.'||a.name,a.description,true
FROM (VALUES ('view','View suppliers and purchase orders'),('create','Create suppliers and purchase orders'),('edit','Edit draft purchase orders'),('approve','Receive purchase orders into stock'),('manage','Manage procurement settings')) a(name,description)
ON CONFLICT(code) DO UPDATE SET description=EXCLUDED.description,is_active=true;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT r.id,p.id FROM clubcrm.roles r JOIN clubcrm.permissions p ON p.code='procurement.view'
WHERE r.name IN ('Super Administrator','Administrator','Manager','Supervisor','Cashier') ON CONFLICT DO NOTHING;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT r.id,p.id FROM clubcrm.roles r JOIN clubcrm.permissions p ON p.code IN ('procurement.create','procurement.edit','procurement.approve')
WHERE r.name IN ('Super Administrator','Administrator','Manager') ON CONFLICT DO NOTHING;
GRANT SELECT,INSERT,UPDATE ON clubcrm.suppliers,clubcrm.purchase_orders,clubcrm.purchase_order_items TO crm_app;
COMMIT;