BEGIN;
CREATE TABLE IF NOT EXISTS clubcrm.pos_refunds (
 id uuid PRIMARY KEY DEFAULT gen_random_uuid(), order_id uuid NOT NULL UNIQUE REFERENCES clubcrm.pos_orders(id) ON DELETE RESTRICT,
 amount numeric(12,2) NOT NULL CHECK(amount>0), reason varchar(500) NOT NULL,
 restock_items boolean NOT NULL DEFAULT true, recorded_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
 created_at timestamptz NOT NULL DEFAULT now());
CREATE INDEX IF NOT EXISTS ix_pos_refunds_date ON clubcrm.pos_refunds(created_at DESC);
GRANT SELECT,INSERT ON clubcrm.pos_refunds TO crm_app;
GRANT UPDATE(status) ON clubcrm.payment_transactions TO crm_app;
COMMIT;