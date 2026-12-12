BEGIN;

ALTER TABLE clubcrm.membership_packages
	ADD COLUMN IF NOT EXISTS is_test boolean NOT NULL DEFAULT false,
	ADD COLUMN IF NOT EXISTS currency_code char(3);
UPDATE clubcrm.membership_packages SET is_test=true WHERE name LIKE 'TEST %';
DO $package_currency_constraint$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_membership_packages_currency_code' AND conrelid='clubcrm.membership_packages'::regclass) THEN
		ALTER TABLE clubcrm.membership_packages ADD CONSTRAINT ck_membership_packages_currency_code
			CHECK (currency_code IS NULL OR currency_code ~ '^[A-Z]{3}$');
	END IF;
END
$package_currency_constraint$;
SELECT setval(pg_get_serial_sequence('clubcrm.membership_packages', 'id'),
	COALESCE(MAX(id), 1), MAX(id) IS NOT NULL)
FROM clubcrm.membership_packages;
ALTER TABLE clubcrm.loyalty_transactions
	ADD COLUMN IF NOT EXISTS approved_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL;
ALTER TABLE clubcrm.reward_redemptions
	ADD COLUMN IF NOT EXISTS approved_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
	ADD COLUMN IF NOT EXISTS is_test boolean NOT NULL DEFAULT false;
ALTER TABLE clubcrm.rewards
	ADD COLUMN IF NOT EXISTS is_test boolean NOT NULL DEFAULT false;

GRANT UPDATE (status, payment_method, metadata, currency_code)
	ON clubcrm.payment_transactions TO crm_app;
GRANT UPDATE (status) ON clubcrm.membership_renewals TO crm_app;
GRANT UPDATE (approved_by_user_id) ON clubcrm.loyalty_transactions TO crm_app;
GRANT INSERT ON clubcrm.reward_redemptions TO crm_app;

COMMIT;
