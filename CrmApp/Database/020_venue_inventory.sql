-- CLUBNEX venue inventory for gaming floor consumables, F&B and merchandise.
-- Additive, venue-scoped stock ledger; POS checkout can consume this stock in a later phase.
BEGIN;
CREATE TABLE IF NOT EXISTS clubcrm.inventory_items (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
 sku varchar(60) NOT NULL,
 name varchar(160) NOT NULL,
 category varchar(30) NOT NULL CHECK(category IN ('Food','Beverage','Merchandise','Gaming Accessory','Consumable','Other')),
 unit varchar(24) NOT NULL DEFAULT 'each',
 sale_price numeric(12,2) NOT NULL DEFAULT 0 CHECK(sale_price>=0),
 cost_price numeric(12,2) NOT NULL DEFAULT 0 CHECK(cost_price>=0),
 quantity_on_hand numeric(14,3) NOT NULL DEFAULT 0 CHECK(quantity_on_hand>=0),
 reorder_level numeric(14,3) NOT NULL DEFAULT 0 CHECK(reorder_level>=0),
 is_active boolean NOT NULL DEFAULT true,
 created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 created_at timestamptz NOT NULL DEFAULT now(),
 updated_at timestamptz NOT NULL DEFAULT now(),
 UNIQUE(venue_id,sku)
);
CREATE TABLE IF NOT EXISTS clubcrm.inventory_movements (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
 item_id uuid NOT NULL REFERENCES clubcrm.inventory_items(id) ON DELETE RESTRICT,
 movement_type varchar(16) NOT NULL CHECK(movement_type IN ('StockIn','StockOut','Adjustment')),
 quantity_change numeric(14,3) NOT NULL CHECK(quantity_change<>0),
 unit_cost numeric(12,2) CHECK(unit_cost IS NULL OR unit_cost>=0),
 reason varchar(300) NOT NULL,
 reference varchar(100),
 created_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 created_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX IF NOT EXISTS ix_inventory_items_venue_active ON clubcrm.inventory_items(venue_id,is_active,name);
CREATE INDEX IF NOT EXISTS ix_inventory_items_low_stock ON clubcrm.inventory_items(venue_id,quantity_on_hand,reorder_level) WHERE is_active;
CREATE INDEX IF NOT EXISTS ix_inventory_movements_item_date ON clubcrm.inventory_movements(item_id,created_at DESC);
INSERT INTO clubcrm.module_catalog(slug,title,is_active) VALUES ('inventory','Inventory & Stock',true)
ON CONFLICT(slug) DO UPDATE SET title=EXCLUDED.title,is_active=true;
INSERT INTO clubcrm.permissions(id,code,description,is_active)
SELECT md5('inventory.'||action.name)::uuid,'inventory.'||action.name,action.description,true
FROM (VALUES ('view','View venue inventory'),('create','Create inventory items'),('edit','Adjust stock and update inventory'),('manage','Manage inventory configuration')) action(name,description)
ON CONFLICT(code) DO UPDATE SET description=EXCLUDED.description,is_active=true;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id,permission.id FROM clubcrm.roles role JOIN clubcrm.permissions permission ON permission.code='inventory.view'
WHERE role.name IN ('Super Administrator','Administrator','Manager','Supervisor','Cashier','Gaming Operator')
ON CONFLICT DO NOTHING;
INSERT INTO clubcrm.role_permissions(role_id,permission_id)
SELECT role.id,permission.id FROM clubcrm.roles role JOIN clubcrm.permissions permission ON permission.code IN ('inventory.create','inventory.edit')
WHERE role.name IN ('Super Administrator','Administrator','Manager','Cashier')
ON CONFLICT DO NOTHING;
GRANT SELECT,INSERT,UPDATE ON clubcrm.inventory_items,clubcrm.inventory_movements TO crm_app;
COMMIT;
