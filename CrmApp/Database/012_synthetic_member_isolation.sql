BEGIN;

ALTER TABLE clubcrm.members
	ADD COLUMN IF NOT EXISTS record_status varchar(8) NOT NULL DEFAULT 'LIVE';

DO $member_test_constraints$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_members_record_status' AND conrelid='clubcrm.members'::regclass) THEN
		ALTER TABLE clubcrm.members ADD CONSTRAINT ck_members_record_status
			CHECK (record_status IN ('LIVE', 'TEST'));
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_members_gaming_tier' AND conrelid='clubcrm.members'::regclass) THEN
		ALTER TABLE clubcrm.members ADD CONSTRAINT ck_members_gaming_tier
			CHECK (gaming_tier IS NULL OR gaming_tier IN ('Bronze', 'Silver', 'Gold', 'Platinum', 'VIP'));
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname='ck_members_card_not_before_birthday' AND conrelid='clubcrm.members'::regclass) THEN
		ALTER TABLE clubcrm.members ADD CONSTRAINT ck_members_card_not_before_birthday
			CHECK (birthday IS NULL OR card_created_date IS NULL OR card_created_date >= birthday);
	END IF;
END
$member_test_constraints$;

CREATE INDEX IF NOT EXISTS ix_members_live_directory
	ON clubcrm.members (created_at DESC, member_number) WHERE record_status='LIVE';
CREATE INDEX IF NOT EXISTS ix_members_live_country_tier
	ON clubcrm.members (country_code, gaming_tier) WHERE record_status='LIVE';
CREATE UNIQUE INDEX IF NOT EXISTS ux_members_test_phone
	ON clubcrm.members (phone) WHERE record_status='TEST' AND phone IS NOT NULL;

CREATE OR REPLACE FUNCTION clubcrm.protect_test_member_records() RETURNS trigger
LANGUAGE plpgsql AS $function$
BEGIN
	IF current_user = 'crm_app' THEN
		IF TG_OP = 'INSERT' AND NEW.record_status <> 'LIVE' THEN
			RAISE EXCEPTION 'The application role cannot create TEST member records' USING ERRCODE = '42501';
		ELSIF TG_OP = 'UPDATE' AND (OLD.record_status = 'TEST' OR NEW.record_status = 'TEST') THEN
			RAISE EXCEPTION 'The application role cannot update TEST member records' USING ERRCODE = '42501';
		ELSIF TG_OP = 'DELETE' AND OLD.record_status = 'TEST' THEN
			RAISE EXCEPTION 'The application role cannot delete TEST member records' USING ERRCODE = '42501';
		END IF;
	END IF;

	IF TG_OP = 'DELETE' THEN
		RETURN OLD;
	END IF;
	RETURN NEW;
END;
$function$;

DO $member_test_guard$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname='members_test_data_guard' AND tgrelid='clubcrm.members'::regclass) THEN
		CREATE TRIGGER members_test_data_guard
			BEFORE INSERT OR UPDATE OR DELETE ON clubcrm.members
			FOR EACH ROW EXECUTE FUNCTION clubcrm.protect_test_member_records();
	END IF;
END
$member_test_guard$;

CREATE OR REPLACE FUNCTION clubcrm.adjust_loyalty_points(
	p_member_id uuid, p_points integer, p_reason varchar, p_idempotency_key varchar
) RETURNS uuid LANGUAGE plpgsql AS $function$
DECLARE
	transaction_id uuid;
BEGIN
	IF NOT EXISTS (SELECT 1 FROM clubcrm.members WHERE id=p_member_id AND record_status='LIVE') THEN
		RAISE EXCEPTION 'Only live member records can receive loyalty adjustments';
	END IF;
	SELECT id INTO transaction_id FROM clubcrm.loyalty_transactions WHERE idempotency_key = p_idempotency_key;
	IF transaction_id IS NOT NULL THEN RETURN transaction_id; END IF;
	IF p_points = 0 THEN RAISE EXCEPTION 'Points change cannot be zero'; END IF;
	INSERT INTO clubcrm.loyalty_accounts (member_id, balance) VALUES (p_member_id, 0) ON CONFLICT (member_id) DO NOTHING;
	UPDATE clubcrm.loyalty_accounts SET balance = balance + p_points, updated_at = now()
	  WHERE member_id = p_member_id AND balance + p_points >= 0;
	IF NOT FOUND THEN RAISE EXCEPTION 'Member not found or insufficient loyalty balance'; END IF;
	transaction_id := md5(p_idempotency_key)::uuid;
	INSERT INTO clubcrm.loyalty_transactions (id, member_id, points_change, reason, idempotency_key)
	  VALUES (transaction_id, p_member_id, p_points, p_reason, p_idempotency_key);
	RETURN transaction_id;
END;
$function$;

CREATE OR REPLACE FUNCTION clubcrm.renew_membership(
	p_member_id uuid, p_days integer, p_amount numeric, p_idempotency_key varchar
) RETURNS uuid LANGUAGE plpgsql AS $function$
DECLARE
	existing_payment uuid;
	current_membership clubcrm.memberships%ROWTYPE;
	renewal_start timestamptz;
	renewal_end timestamptz;
	transaction_id uuid := md5(p_idempotency_key)::uuid;
BEGIN
	IF NOT EXISTS (SELECT 1 FROM clubcrm.members WHERE id=p_member_id AND record_status='LIVE') THEN
		RAISE EXCEPTION 'Only live member records can be renewed';
	END IF;
	SELECT id INTO existing_payment FROM clubcrm.payment_transactions WHERE idempotency_key = p_idempotency_key;
	IF existing_payment IS NOT NULL THEN RETURN existing_payment; END IF;
	IF p_days <= 0 OR p_amount <= 0 OR p_idempotency_key IS NULL OR length(p_idempotency_key) = 0 THEN
		RAISE EXCEPTION 'Invalid renewal duration, amount, or idempotency key';
	END IF;
	SELECT * INTO current_membership FROM clubcrm.memberships WHERE member_id = p_member_id FOR UPDATE;
	IF NOT FOUND THEN RAISE EXCEPTION 'Membership not found'; END IF;
	SELECT id INTO existing_payment FROM clubcrm.payment_transactions WHERE idempotency_key = p_idempotency_key;
	IF existing_payment IS NOT NULL THEN RETURN existing_payment; END IF;
	IF EXISTS (SELECT 1 FROM clubcrm.membership_renewals WHERE member_id = p_member_id AND status = 'Pending') THEN
		RAISE EXCEPTION 'A membership renewal is already pending for this member';
	END IF;
	renewal_start := GREATEST(current_membership.expires_at, now());
	renewal_end := renewal_start + make_interval(days => p_days);
	INSERT INTO clubcrm.payment_transactions (id, transaction_reference, member_id, transaction_type, amount, status, payment_method, idempotency_key)
	  VALUES (transaction_id, 'TXN-' || upper(substr(replace(transaction_id::text, '-', ''), 1, 16)), p_member_id, 'Membership Renewal', p_amount, 'Pending', 'Manual', p_idempotency_key);
	INSERT INTO clubcrm.membership_renewals (id, member_id, membership_id, payment_id, starts_at, expires_at, amount, status)
	  VALUES (md5(p_idempotency_key || ':renewal')::uuid, p_member_id, current_membership.id, transaction_id, renewal_start, renewal_end, p_amount, 'Pending');
	RETURN transaction_id;
END;
$function$;

CREATE OR REPLACE VIEW clubcrm.dashboard_summary AS
SELECT
	(SELECT count(*) FROM clubcrm.members WHERE record_status='LIVE') AS total_members,
	(SELECT count(*) FROM clubcrm.members WHERE record_status='LIVE' AND membership_status='Active') AS active_members,
	(SELECT count(*) FROM clubcrm.members WHERE record_status='LIVE' AND membership_status='Expiring Soon') AS expiring_members,
	(SELECT count(*) FROM clubcrm.members WHERE record_status='LIVE' AND membership_status='Expired') AS expired_members,
	(SELECT COALESCE(sum(amount), 0) FROM clubcrm.payment_transactions WHERE status='Completed' AND created_at >= date_trunc('month', now())) AS revenue_this_month,
	(SELECT COALESCE(sum(amount), 0) FROM clubcrm.payment_transactions WHERE status='Completed' AND created_at >= date_trunc('day', now())) AS revenue_today,
	(SELECT count(*) FROM clubcrm.gaming_activities WHERE started_at >= date_trunc('day', now())) AS gaming_sessions_today,
	(SELECT COALESCE(sum(points_change), 0) FROM clubcrm.loyalty_transactions WHERE points_change > 0) AS loyalty_points_issued,
	(SELECT count(*) FROM clubcrm.gaming_machines WHERE status IN ('Online', 'In Use')) AS machines_online,
	(SELECT count(*) FROM clubcrm.gaming_machines WHERE status='Maintenance') AS machines_maintenance,
	(SELECT count(*) FROM clubcrm.gaming_machines WHERE status='Offline') AS machines_offline;

COMMENT ON COLUMN clubcrm.members.record_status IS
	'LIVE application members or isolated TEST-only generated records. TEST rows are hidden from operational member queries and immutable to crm_app.';

COMMIT;
