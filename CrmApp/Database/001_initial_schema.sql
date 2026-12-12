CREATE SCHEMA IF NOT EXISTS clubcrm;

CREATE SEQUENCE IF NOT EXISTS clubcrm.member_number_seq START WITH 1001;
CREATE SEQUENCE IF NOT EXISTS clubcrm.ticket_number_seq START WITH 1001;

CREATE TABLE IF NOT EXISTS clubcrm.members (
	id uuid PRIMARY KEY,
	member_number varchar(24) NOT NULL UNIQUE,
	full_name varchar(100) NOT NULL,
	email varchar(200) NOT NULL UNIQUE,
	company varchar(100),
	phone varchar(40),
	notes varchar(500),
	membership_category varchar(40) NOT NULL DEFAULT 'Standard',
	membership_status varchar(24) NOT NULL DEFAULT 'Active'
		CHECK (membership_status IN ('Active', 'Expiring Soon', 'Expired', 'Inactive', 'Suspended')),
	joined_at timestamptz NOT NULL DEFAULT now(),
	created_at timestamptz NOT NULL DEFAULT now(),
	updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.memberships (
	id uuid PRIMARY KEY,
	member_id uuid NOT NULL UNIQUE REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	category varchar(40) NOT NULL,
	starts_at timestamptz NOT NULL,
	expires_at timestamptz NOT NULL,
	status varchar(24) NOT NULL CHECK (status IN ('Active', 'Expiring Soon', 'Expired', 'Cancelled')),
	fee numeric(12,2) NOT NULL DEFAULT 0 CHECK (fee >= 0),
	created_at timestamptz NOT NULL DEFAULT now(),
	CHECK (expires_at > starts_at)
);

CREATE TABLE IF NOT EXISTS clubcrm.membership_renewals (
	id uuid PRIMARY KEY,
	member_id uuid NOT NULL REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	membership_id uuid NOT NULL REFERENCES clubcrm.memberships(id) ON DELETE RESTRICT,
	payment_id uuid,
	starts_at timestamptz NOT NULL,
	expires_at timestamptz NOT NULL,
	amount numeric(12,2) NOT NULL CHECK (amount >= 0),
	status varchar(20) NOT NULL DEFAULT 'Pending'
		CHECK (status IN ('Pending', 'Completed', 'Cancelled')),
	created_at timestamptz NOT NULL DEFAULT now(),
	CHECK (expires_at > starts_at)
);

ALTER TABLE clubcrm.membership_renewals
	ADD COLUMN IF NOT EXISTS status varchar(20) NOT NULL DEFAULT 'Pending'
	CHECK (status IN ('Pending', 'Completed', 'Cancelled'));

CREATE TABLE IF NOT EXISTS clubcrm.payment_transactions (
	id uuid PRIMARY KEY,
	transaction_reference varchar(40) NOT NULL UNIQUE,
	member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	transaction_type varchar(120) NOT NULL,
	amount numeric(12,2) NOT NULL CHECK (amount > 0),
	status varchar(20) NOT NULL CHECK (status IN ('Pending', 'Completed', 'Failed', 'Refunded')),
	payment_method varchar(40) NOT NULL DEFAULT 'Manual',
	idempotency_key varchar(100) UNIQUE,
	metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
	created_at timestamptz NOT NULL DEFAULT now()
);

ALTER TABLE clubcrm.payment_transactions ALTER COLUMN transaction_type TYPE varchar(120);

DO $constraints$
BEGIN
	IF NOT EXISTS (
		SELECT 1 FROM pg_constraint
		WHERE conname = 'fk_membership_renewals_payment_id'
		  AND conrelid = 'clubcrm.membership_renewals'::regclass
	) THEN
		ALTER TABLE clubcrm.membership_renewals
			ADD CONSTRAINT fk_membership_renewals_payment_id
			FOREIGN KEY (payment_id) REFERENCES clubcrm.payment_transactions(id) ON DELETE RESTRICT;
	END IF;
END
$constraints$;

CREATE TABLE IF NOT EXISTS clubcrm.loyalty_accounts (
	member_id uuid PRIMARY KEY REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	balance integer NOT NULL DEFAULT 0 CHECK (balance >= 0),
	updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.loyalty_transactions (
	id uuid PRIMARY KEY,
	member_id uuid NOT NULL REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	points_change integer NOT NULL CHECK (points_change <> 0),
	reason varchar(160) NOT NULL,
	idempotency_key varchar(100) NOT NULL UNIQUE,
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.gaming_machines (
	id uuid PRIMARY KEY,
	machine_number varchar(32) NOT NULL UNIQUE,
	name varchar(120) NOT NULL,
	venue varchar(120) NOT NULL,
	status varchar(24) NOT NULL CHECK (status IN ('Online', 'In Use', 'Maintenance', 'Offline')),
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.gaming_activities (
	id uuid PRIMARY KEY,
	member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	machine_id uuid REFERENCES clubcrm.gaming_machines(id) ON DELETE SET NULL,
	started_at timestamptz NOT NULL,
	ended_at timestamptz,
	amount numeric(12,2) NOT NULL DEFAULT 0 CHECK (amount >= 0),
	status varchar(24) NOT NULL,
	CHECK (ended_at IS NULL OR ended_at >= started_at)
);

CREATE TABLE IF NOT EXISTS clubcrm.tickets (
	id uuid PRIMARY KEY,
	ticket_number varchar(32) NOT NULL UNIQUE,
	member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	event_name varchar(160) NOT NULL,
	qr_token uuid NOT NULL UNIQUE,
	status varchar(20) NOT NULL CHECK (status IN ('Valid', 'Used', 'Cancelled', 'Refunded')),
	price numeric(12,2) NOT NULL DEFAULT 0 CHECK (price >= 0),
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.rewards (
	id uuid PRIMARY KEY,
	name varchar(120) NOT NULL UNIQUE,
	description varchar(500),
	points_cost integer NOT NULL CHECK (points_cost > 0),
	status varchar(20) NOT NULL DEFAULT 'Active'
);

CREATE TABLE IF NOT EXISTS clubcrm.reward_redemptions (
	id uuid PRIMARY KEY,
	member_id uuid NOT NULL REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	reward_id uuid NOT NULL REFERENCES clubcrm.rewards(id) ON DELETE RESTRICT,
	points_spent integer NOT NULL CHECK (points_spent > 0),
	idempotency_key varchar(100) NOT NULL UNIQUE,
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.promotions (
	id uuid PRIMARY KEY,
	name varchar(120) NOT NULL UNIQUE,
	description varchar(500),
	starts_at timestamptz,
	ends_at timestamptz,
	status varchar(24) NOT NULL,
	CHECK (ends_at IS NULL OR starts_at IS NULL OR ends_at >= starts_at)
);

CREATE TABLE IF NOT EXISTS clubcrm.campaign_members (
	campaign_id uuid NOT NULL,
	member_id uuid NOT NULL REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	status varchar(24) NOT NULL DEFAULT 'Queued',
	PRIMARY KEY (campaign_id, member_id)
);

CREATE TABLE IF NOT EXISTS clubcrm.club_module_records (
	id uuid PRIMARY KEY,
	module_slug varchar(60) NOT NULL,
	name varchar(120) NOT NULL,
	description varchar(500),
	status varchar(40) NOT NULL,
	venue varchar(120),
	scheduled_at timestamptz,
	amount numeric(12,2) CHECK (amount IS NULL OR amount >= 0),
	fields jsonb NOT NULL DEFAULT '{}'::jsonb,
	created_at timestamptz NOT NULL DEFAULT now(),
	updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.roles (
	id uuid PRIMARY KEY,
	name varchar(40) NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS clubcrm.permissions (
	id uuid PRIMARY KEY,
	code varchar(80) NOT NULL UNIQUE,
	description varchar(160) NOT NULL
);

CREATE TABLE IF NOT EXISTS clubcrm.role_permissions (
	role_id uuid NOT NULL REFERENCES clubcrm.roles(id) ON DELETE CASCADE,
	permission_id uuid NOT NULL REFERENCES clubcrm.permissions(id) ON DELETE CASCADE,
	PRIMARY KEY (role_id, permission_id)
);

CREATE TABLE IF NOT EXISTS clubcrm.users (
	id uuid PRIMARY KEY,
	email varchar(200) NOT NULL UNIQUE,
	password_hash varchar(500) NOT NULL,
	display_name varchar(120) NOT NULL,
	is_active boolean NOT NULL DEFAULT true,
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.user_roles (
	user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE CASCADE,
	role_id uuid NOT NULL REFERENCES clubcrm.roles(id) ON DELETE CASCADE,
	PRIMARY KEY (user_id, role_id)
);

CREATE TABLE IF NOT EXISTS clubcrm.audit_logs (
	id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
	table_name varchar(80) NOT NULL,
	record_id uuid,
	operation varchar(10) NOT NULL,
	changed_at timestamptz NOT NULL DEFAULT now(),
	data jsonb NOT NULL DEFAULT '{}'::jsonb
);

CREATE TABLE IF NOT EXISTS clubcrm.notifications (
	id uuid PRIMARY KEY,
	member_id uuid REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
	title varchar(160) NOT NULL,
	body varchar(1000) NOT NULL,
	status varchar(20) NOT NULL DEFAULT 'Queued',
	created_at timestamptz NOT NULL DEFAULT now()
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_members_email_lower ON clubcrm.members (lower(email));
CREATE INDEX IF NOT EXISTS ix_members_status_expires ON clubcrm.members (membership_status, joined_at);
CREATE INDEX IF NOT EXISTS ix_memberships_expiry ON clubcrm.memberships (expires_at, status);
CREATE INDEX IF NOT EXISTS ix_renewals_member_date ON clubcrm.membership_renewals (member_id, created_at DESC);
CREATE UNIQUE INDEX IF NOT EXISTS ux_membership_renewals_one_pending_per_member
	ON clubcrm.membership_renewals (member_id) WHERE status = 'Pending';
CREATE INDEX IF NOT EXISTS ix_payments_created_status ON clubcrm.payment_transactions (created_at DESC, status);
CREATE INDEX IF NOT EXISTS ix_payments_member_date ON clubcrm.payment_transactions (member_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_loyalty_member_date ON clubcrm.loyalty_transactions (member_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_gaming_activity_started ON clubcrm.gaming_activities (started_at DESC);
CREATE INDEX IF NOT EXISTS ix_tickets_member_date ON clubcrm.tickets (member_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_module_slug_created ON clubcrm.club_module_records (module_slug, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_module_fields_gin ON clubcrm.club_module_records USING gin (fields);
CREATE INDEX IF NOT EXISTS ix_audit_changed_at ON clubcrm.audit_logs (changed_at DESC);

CREATE OR REPLACE FUNCTION clubcrm.audit_row_change() RETURNS trigger
LANGUAGE plpgsql AS $function$
BEGIN
	INSERT INTO clubcrm.audit_logs (table_name, record_id, operation, data)
	VALUES (TG_TABLE_NAME, COALESCE(NEW.id, OLD.id), TG_OP,
			jsonb_build_object('before', CASE WHEN TG_OP = 'INSERT' THEN NULL ELSE to_jsonb(OLD) END,
							   'after', CASE WHEN TG_OP = 'DELETE' THEN NULL ELSE to_jsonb(NEW) END));
	RETURN COALESCE(NEW, OLD);
END;
$function$;

DO $body$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'members_audit' AND tgrelid = 'clubcrm.members'::regclass) THEN
		CREATE TRIGGER members_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.members FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'module_records_audit' AND tgrelid = 'clubcrm.club_module_records'::regclass) THEN
		CREATE TRIGGER module_records_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.club_module_records FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgname = 'payments_audit' AND tgrelid = 'clubcrm.payment_transactions'::regclass) THEN
		CREATE TRIGGER payments_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.payment_transactions FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_row_change();
	END IF;
END;
$body$;

CREATE OR REPLACE FUNCTION clubcrm.adjust_loyalty_points(
	p_member_id uuid, p_points integer, p_reason varchar, p_idempotency_key varchar
) RETURNS uuid LANGUAGE plpgsql AS $function$
DECLARE
	transaction_id uuid;
BEGIN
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

CREATE OR REPLACE PROCEDURE clubcrm.adjust_loyalty_points_proc(
	p_member_id uuid, p_points integer, p_reason varchar, p_idempotency_key varchar,
	INOUT p_transaction_id uuid
)
LANGUAGE plpgsql AS $procedure$
BEGIN
	p_transaction_id := clubcrm.adjust_loyalty_points(p_member_id, p_points, p_reason, p_idempotency_key);
END;
$procedure$;

CREATE OR REPLACE PROCEDURE clubcrm.renew_membership_proc(
	p_member_id uuid, p_days integer, p_amount numeric, p_idempotency_key varchar,
	INOUT p_transaction_id uuid
)
LANGUAGE plpgsql AS $procedure$
BEGIN
	p_transaction_id := clubcrm.renew_membership(p_member_id, p_days, p_amount, p_idempotency_key);
END;
$procedure$;

CREATE OR REPLACE VIEW clubcrm.dashboard_summary AS
SELECT
	(SELECT count(*) FROM clubcrm.members) AS total_members,
	(SELECT count(*) FROM clubcrm.members WHERE membership_status = 'Active') AS active_members,
	(SELECT count(*) FROM clubcrm.members WHERE membership_status = 'Expiring Soon') AS expiring_members,
	(SELECT count(*) FROM clubcrm.members WHERE membership_status = 'Expired') AS expired_members,
	(SELECT COALESCE(sum(amount), 0) FROM clubcrm.payment_transactions WHERE status = 'Completed' AND created_at >= date_trunc('month', now())) AS revenue_this_month,
	(SELECT COALESCE(sum(amount), 0) FROM clubcrm.payment_transactions WHERE status = 'Completed' AND created_at >= date_trunc('day', now())) AS revenue_today,
	(SELECT count(*) FROM clubcrm.gaming_activities WHERE started_at >= date_trunc('day', now())) AS gaming_sessions_today,
	(SELECT COALESCE(sum(points_change), 0) FROM clubcrm.loyalty_transactions WHERE points_change > 0) AS loyalty_points_issued,
	(SELECT count(*) FROM clubcrm.gaming_machines WHERE status IN ('Online', 'In Use')) AS machines_online,
	(SELECT count(*) FROM clubcrm.gaming_machines WHERE status = 'Maintenance') AS machines_maintenance,
	(SELECT count(*) FROM clubcrm.gaming_machines WHERE status = 'Offline') AS machines_offline;

INSERT INTO clubcrm.roles (id, name) VALUES
('a0000000-0000-4000-8000-000000000001', 'Administrator'),
('a0000000-0000-4000-8000-000000000002', 'Manager'),
('a0000000-0000-4000-8000-000000000003', 'Staff')
ON CONFLICT (name) DO NOTHING;
