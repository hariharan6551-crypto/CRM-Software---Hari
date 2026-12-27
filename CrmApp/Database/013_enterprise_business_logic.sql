-- CLUBNEX enterprise business rules and operational routines.
-- Additive migration: preserves all existing live rows and schema objects.
BEGIN;

CREATE TABLE IF NOT EXISTS clubcrm.membership_benefit_rules (
  package_id integer PRIMARY KEY REFERENCES clubcrm.membership_packages(id) ON DELETE RESTRICT,
  member_ticket_quota integer NOT NULL DEFAULT 0 CHECK (member_ticket_quota >= 0),
  e_ticket_quota integer NOT NULL DEFAULT 0 CHECK (e_ticket_quota >= 0 AND e_ticket_quota <= member_ticket_quota),
  loyalty_points_per_currency numeric(8,3) NOT NULL DEFAULT 0 CHECK (loyalty_points_per_currency >= 0),
  max_guests_per_visit integer NOT NULL DEFAULT 0 CHECK (max_guests_per_visit >= 0),
  max_bookings_per_day integer NOT NULL DEFAULT 1 CHECK (max_bookings_per_day > 0),
  updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS clubcrm.venue_membership_rules (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  venue_id uuid NOT NULL REFERENCES clubcrm.venues(id) ON DELETE RESTRICT,
  package_id integer REFERENCES clubcrm.membership_packages(id) ON DELETE RESTRICT,
  is_allowed boolean NOT NULL DEFAULT true,
  max_entries_per_day integer NOT NULL DEFAULT 1 CHECK (max_entries_per_day > 0),
  max_guests_per_visit integer NOT NULL DEFAULT 0 CHECK (max_guests_per_visit >= 0),
  opens_at time,
  closes_at time,
  updated_at timestamptz NOT NULL DEFAULT now(),
  UNIQUE (venue_id, package_id)
);

CREATE TABLE IF NOT EXISTS clubcrm.ai_conversations (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE CASCADE,
  venue_id uuid REFERENCES clubcrm.venues(id) ON DELETE SET NULL,
  title varchar(160) NOT NULL DEFAULT 'New conversation',
  created_at timestamptz NOT NULL DEFAULT now(),
  updated_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS clubcrm.ai_messages (
  id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
  conversation_id uuid NOT NULL REFERENCES clubcrm.ai_conversations(id) ON DELETE CASCADE,
  role varchar(16) NOT NULL CHECK (role IN ('user','assistant','tool')),
  content text NOT NULL,
  tool_name varchar(100),
  tool_result jsonb,
  created_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE IF NOT EXISTS clubcrm.ai_action_approvals (
  id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
  conversation_id uuid NOT NULL REFERENCES clubcrm.ai_conversations(id) ON DELETE CASCADE,
  requested_by_user_id uuid NOT NULL REFERENCES clubcrm.users(id) ON DELETE RESTRICT,
  action_name varchar(100) NOT NULL,
  action_payload jsonb NOT NULL,
  status varchar(16) NOT NULL DEFAULT 'Pending' CHECK (status IN ('Pending','Approved','Rejected','Executed','Failed','Expired')),
  approved_by_user_id uuid REFERENCES clubcrm.users(id) ON DELETE SET NULL,
  approved_at timestamptz,
  executed_at timestamptz,
  result jsonb,
  created_at timestamptz NOT NULL DEFAULT now(),
  CHECK ((approved_by_user_id IS NULL) = (approved_at IS NULL))
);

CREATE INDEX IF NOT EXISTS ix_ai_conversations_user_updated ON clubcrm.ai_conversations(user_id, updated_at DESC);
CREATE INDEX IF NOT EXISTS ix_ai_messages_conversation_created ON clubcrm.ai_messages(conversation_id, created_at, id);
CREATE INDEX IF NOT EXISTS ix_ai_approvals_status_created ON clubcrm.ai_action_approvals(status, created_at);
CREATE INDEX IF NOT EXISTS ix_venue_rules_venue_package ON clubcrm.venue_membership_rules(venue_id, package_id);
CREATE INDEX IF NOT EXISTS ix_membership_benefit_rules_package ON clubcrm.membership_benefit_rules(package_id);

CREATE OR REPLACE FUNCTION clubcrm.fn_member_exists_email(p_email text)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS (SELECT 1 FROM clubcrm.members WHERE record_status='LIVE' AND lower(email)=lower(trim(p_email)))
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_exists_phone(p_phone text)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS (SELECT 1 FROM clubcrm.members WHERE record_status='LIVE' AND regexp_replace(coalesce(phone,''),'[^0-9]','','g')=regexp_replace(coalesce(p_phone,''),'[^0-9]','','g') AND nullif(regexp_replace(coalesce(p_phone,''),'[^0-9]','','g'),'') IS NOT NULL)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_is_live(p_member_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS (SELECT 1 FROM clubcrm.members WHERE id=p_member_id AND record_status='LIVE')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_is_test(p_member_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS (SELECT 1 FROM clubcrm.members WHERE id=p_member_id AND record_status='TEST')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_has_active_membership(p_member_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS (SELECT 1 FROM clubcrm.memberships WHERE member_id=p_member_id AND status='Active' AND starts_at<=now() AND expires_at>now())
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_membership_expiry(p_member_id uuid)
RETURNS timestamptz LANGUAGE sql STABLE AS $$
 SELECT max(expires_at) FROM clubcrm.memberships WHERE member_id=p_member_id AND status IN ('Active','Expiring Soon')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_ticket_balance(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT coalesce(sum(CASE operation WHEN 'Earned' THEN quantity WHEN 'AdjustmentCredit' THEN quantity WHEN 'Redeemed' THEN -quantity WHEN 'Expired' THEN -quantity WHEN 'AdjustmentDebit' THEN -quantity ELSE 0 END),0)::bigint FROM clubcrm.member_ticket_ledger WHERE member_id=p_member_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_eticket_balance(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT coalesce(sum(CASE operation WHEN 'Earned' THEN quantity WHEN 'AdjustmentCredit' THEN quantity WHEN 'Redeemed' THEN -quantity WHEN 'Expired' THEN -quantity WHEN 'AdjustmentDebit' THEN -quantity ELSE 0 END),0)::bigint FROM clubcrm.member_ticket_ledger WHERE member_id=p_member_id AND is_electronic
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_loyalty_balance(p_member_id uuid)
RETURNS integer LANGUAGE sql STABLE AS $$
 SELECT coalesce((SELECT balance FROM clubcrm.loyalty_accounts WHERE member_id=p_member_id),0)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_total_spend(p_member_id uuid)
RETURNS numeric LANGUAGE sql STABLE AS $$
 SELECT coalesce(sum(amount),0) FROM clubcrm.payment_transactions WHERE member_id=p_member_id AND status='Completed'
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_payment_count(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.payment_transactions WHERE member_id=p_member_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_booking_count(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.bookings WHERE member_id=p_member_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_visit_count(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.venue_entries WHERE member_id=p_member_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_open_support_count(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.support_tickets WHERE member_id=p_member_id AND status NOT IN ('Resolved','Closed')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_venue_current_occupancy(p_venue_id uuid)
RETURNS integer LANGUAGE sql STABLE AS $$
 SELECT count(*)::integer FROM clubcrm.venue_entries WHERE venue_id=p_venue_id AND exited_at IS NULL
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_venue_capacity_remaining(p_venue_id uuid)
RETURNS integer LANGUAGE sql STABLE AS $$
 SELECT CASE WHEN max_capacity IS NULL THEN NULL ELSE greatest(max_capacity-clubcrm.fn_venue_current_occupancy(id),0) END FROM clubcrm.venues WHERE id=p_venue_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_venue_is_active(p_venue_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT coalesce((SELECT is_active FROM clubcrm.venues WHERE id=p_venue_id),false)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_machine_is_available(p_machine_id uuid,p_start timestamptz,p_end timestamptz)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.gaming_machines m WHERE m.id=p_machine_id AND m.status='Online')
 AND NOT EXISTS(SELECT 1 FROM clubcrm.bookings b WHERE b.machine_id=p_machine_id AND b.status IN ('Pending','Confirmed','In Progress') AND b.starts_at<p_end AND b.ends_at>p_start)
 AND NOT EXISTS(SELECT 1 FROM clubcrm.gaming_activities a WHERE a.machine_id=p_machine_id AND a.ended_at IS NULL)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_can_book(p_member_id uuid,p_machine_id uuid,p_start timestamptz,p_end timestamptz)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT clubcrm.fn_member_is_live(p_member_id) AND clubcrm.fn_member_has_active_membership(p_member_id) AND p_start>now() AND p_end>p_start AND clubcrm.fn_machine_is_available(p_machine_id,p_start,p_end)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_package_is_sellable(p_package_id integer)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.membership_packages WHERE id=p_package_id AND is_active AND NOT is_test AND fee>0 AND currency_code IS NOT NULL)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_payment_is_settled(p_payment_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.payment_transactions WHERE id=p_payment_id AND status='Completed')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_ticket_is_valid(p_ticket_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.tickets WHERE id=p_ticket_id AND status='Valid')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_reward_is_redeemable(p_member_id uuid,p_reward_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.members m JOIN clubcrm.rewards r ON r.id=p_reward_id WHERE m.id=p_member_id AND m.record_status='LIVE' AND m.membership_status='Active' AND r.status='Active' AND NOT r.is_test AND r.points_cost<=clubcrm.fn_member_loyalty_balance(p_member_id) AND (r.valid_from IS NULL OR r.valid_from<=now()) AND (r.valid_until IS NULL OR r.valid_until>=now()))
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_campaign_member_eligible(p_campaign_id uuid,p_member_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.campaigns c JOIN clubcrm.members m ON m.id=p_member_id WHERE c.id=p_campaign_id AND c.status IN ('Draft','Scheduled','Published','Active') AND m.record_status='LIVE' AND (c.audience_tier IS NULL OR c.audience_tier=m.gaming_tier) AND ((c.channel='Email' AND m.enable_email AND m.email IS NOT NULL) OR (c.channel='SMS' AND m.enable_sms AND m.phone IS NOT NULL) OR c.channel NOT IN ('Email','SMS')))
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_user_has_venue_access(p_user_id uuid,p_venue_id uuid)
RETURNS boolean LANGUAGE sql STABLE AS $$
 SELECT EXISTS(SELECT 1 FROM clubcrm.users u WHERE u.id=p_user_id AND u.is_active AND (NOT u.restrict_to_assigned_venues OR EXISTS(SELECT 1 FROM clubcrm.user_venue_access a WHERE a.user_id=u.id AND a.venue_id=p_venue_id AND a.is_allowed AND a.is_active)))
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_draw_entry_count(p_draw_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.draw_entries WHERE draw_id=p_draw_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_active_promotion_count(p_venue_id uuid DEFAULT NULL)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.promotions WHERE is_enabled AND status='Active' AND (starts_at IS NULL OR starts_at<=now()) AND (ends_at IS NULL OR ends_at>=now()) AND (p_venue_id IS NULL OR venue_id IS NULL OR venue_id=p_venue_id)
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_days_until_expiry(p_member_id uuid)
RETURNS integer LANGUAGE sql STABLE AS $$
 SELECT CASE WHEN clubcrm.fn_member_membership_expiry(p_member_id) IS NULL THEN NULL ELSE (clubcrm.fn_member_membership_expiry(p_member_id)::date-current_date)::integer END
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_monthly_spend(p_member_id uuid,p_month date DEFAULT date_trunc('month',current_date)::date)
RETURNS numeric LANGUAGE sql STABLE AS $$
 SELECT coalesce(sum(amount),0) FROM clubcrm.payment_transactions WHERE member_id=p_member_id AND status='Completed' AND created_at>=p_month AND created_at<p_month+interval '1 month'
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_member_summary(p_member_id uuid)
RETURNS jsonb LANGUAGE sql STABLE AS $$
 SELECT jsonb_build_object('member_id',m.id,'member_number',m.member_number,'name',m.full_name,'record_status',m.record_status,'membership_status',m.membership_status,'has_active_membership',clubcrm.fn_member_has_active_membership(m.id),'membership_expires_at',clubcrm.fn_member_membership_expiry(m.id),'ticket_balance',clubcrm.fn_member_ticket_balance(m.id),'e_ticket_balance',clubcrm.fn_member_eticket_balance(m.id),'loyalty_balance',clubcrm.fn_member_loyalty_balance(m.id),'total_spend',clubcrm.fn_member_total_spend(m.id)) FROM clubcrm.members m WHERE m.id=p_member_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_venue_summary(p_venue_id uuid)
RETURNS jsonb LANGUAGE sql STABLE AS $$
 SELECT jsonb_build_object('venue_id',v.id,'venue_name',v.name,'active',v.is_active,'occupancy',clubcrm.fn_venue_current_occupancy(v.id),'capacity',v.max_capacity,'remaining_capacity',clubcrm.fn_venue_capacity_remaining(v.id)) FROM clubcrm.venues v WHERE v.id=p_venue_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_machine_utilization(p_machine_id uuid,p_from timestamptz,p_to timestamptz)
RETURNS numeric LANGUAGE sql STABLE AS $$
 SELECT CASE WHEN p_to<=p_from THEN 0 ELSE round(100.0*coalesce(sum(greatest(0,extract(epoch FROM (least(coalesce(ended_at,p_to),p_to)-greatest(started_at,p_from))))),0)/extract(epoch FROM (p_to-p_from)),2) END FROM clubcrm.gaming_activities WHERE machine_id=p_machine_id AND started_at<p_to AND coalesce(ended_at,p_to)>p_from
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_campaign_recipient_count(p_campaign_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.campaign_deliveries WHERE campaign_id=p_campaign_id
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_pending_notification_count(p_member_id uuid)
RETURNS bigint LANGUAGE sql STABLE AS $$
 SELECT count(*) FROM clubcrm.notifications WHERE member_id=p_member_id AND status IN ('Queued','Pending')
$$;
CREATE OR REPLACE FUNCTION clubcrm.fn_support_resolution_hours_avg(p_venue_id uuid DEFAULT NULL)
RETURNS numeric LANGUAGE sql STABLE AS $$
 SELECT round(avg(extract(epoch FROM (resolved_at-created_at))/3600)::numeric,2) FROM clubcrm.support_tickets WHERE resolved_at IS NOT NULL AND (p_venue_id IS NULL OR venue_id=p_venue_id)
$$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_register_member(
 IN p_member_id uuid, IN p_member_number varchar, IN p_full_name varchar, IN p_email varchar, IN p_phone varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF nullif(trim(p_full_name),'') IS NULL THEN RAISE EXCEPTION 'Member name is required'; END IF;
 IF p_email IS NOT NULL AND clubcrm.fn_member_exists_email(p_email) THEN RAISE EXCEPTION 'A live member already exists with this email'; END IF;
 IF p_phone IS NOT NULL AND clubcrm.fn_member_exists_phone(p_phone) THEN RAISE EXCEPTION 'A live member already exists with this phone number'; END IF;
 INSERT INTO clubcrm.members(id,member_number,full_name,email,phone,membership_status,record_status,created_at,updated_at)
 VALUES(p_member_id,p_member_number,trim(p_full_name),nullif(lower(trim(p_email)),''),nullif(trim(p_phone),''),'Inactive','LIVE',now(),now());
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data) VALUES('members',p_member_id,'JOIN',jsonb_build_object('actor_user_id',p_actor,'member_number',p_member_number));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_record_payment(
 IN p_payment_id uuid, IN p_reference varchar, IN p_member_id uuid, IN p_type varchar, IN p_amount numeric,
 IN p_currency char(3), IN p_method varchar, IN p_status varchar, IN p_idempotency_key varchar)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_amount<=0 OR p_currency !~ '^[A-Z]{3}$' THEN RAISE EXCEPTION 'Invalid payment amount or ISO currency'; END IF;
 IF p_status NOT IN ('Pending','Completed','Failed','Refunded') THEN RAISE EXCEPTION 'Invalid payment status'; END IF;
 IF p_member_id IS NOT NULL AND NOT clubcrm.fn_member_is_live(p_member_id) THEN RAISE EXCEPTION 'Payment requires a LIVE member'; END IF;
 INSERT INTO clubcrm.payment_transactions(id,transaction_reference,member_id,transaction_type,amount,currency_code,status,payment_method,idempotency_key,metadata)
 VALUES(p_payment_id,p_reference,p_member_id,p_type,p_amount,p_currency,p_status,p_method,p_idempotency_key,'{}'::jsonb)
 ON CONFLICT(idempotency_key) DO NOTHING;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_activate_membership(
 IN p_member_id uuid, IN p_package_id integer, IN p_payment_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE pkg record; pay record; v_start timestamptz; v_expiry timestamptz;
BEGIN
 SELECT * INTO pkg FROM clubcrm.membership_packages WHERE id=p_package_id AND clubcrm.fn_package_is_sellable(id) FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Membership package is not active or configured for sale'; END IF;
 SELECT * INTO pay FROM clubcrm.payment_transactions WHERE id=p_payment_id AND member_id=p_member_id FOR UPDATE;
 IF NOT FOUND OR pay.status<>'Completed' OR pay.amount<>pkg.fee OR pay.currency_code<>pkg.currency_code THEN RAISE EXCEPTION 'Verified completed payment matching package fee and currency is required'; END IF;
 IF NOT clubcrm.fn_member_is_live(p_member_id) THEN RAISE EXCEPTION 'Member is not a LIVE record'; END IF;
 IF pay.transaction_type NOT IN ('Membership Join','Membership Renewal') THEN RAISE EXCEPTION 'Payment transaction is not a membership join or renewal'; END IF;
 SELECT CASE WHEN max(expires_at)>now() THEN min(starts_at) ELSE now() END,
        greatest(now(),coalesce(max(expires_at),now()))
 INTO v_start,v_expiry FROM clubcrm.memberships WHERE member_id=p_member_id AND status IN ('Active','Expiring Soon');
 INSERT INTO clubcrm.memberships(id,member_id,category,starts_at,expires_at,status,fee,package_id)
 VALUES(gen_random_uuid(),p_member_id,pkg.category,v_start,v_expiry+make_interval(days=>pkg.duration_days),'Active',pkg.fee,pkg.id)
 ON CONFLICT(member_id) DO UPDATE SET category=excluded.category,starts_at=excluded.starts_at,expires_at=excluded.expires_at,status='Active',fee=excluded.fee,package_id=excluded.package_id;
 UPDATE clubcrm.members SET membership_category=pkg.category,membership_status='Active',approved_by_user_id=p_actor,approved_at=now(),updated_at=now() WHERE id=p_member_id;
 IF EXISTS(SELECT 1 FROM clubcrm.membership_benefit_rules WHERE package_id=p_package_id) THEN
  INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key,approved_by_user_id)
  SELECT gen_random_uuid(),p_member_id,member_ticket_quota,false,'Earned','Membership package benefit','join-'||p_payment_id::text,p_actor
  FROM clubcrm.membership_benefit_rules WHERE package_id=p_package_id AND member_ticket_quota>0
  ON CONFLICT(idempotency_key) DO NOTHING;
  INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key,approved_by_user_id)
  SELECT gen_random_uuid(),p_member_id,e_ticket_quota,true,'Earned','Membership e-ticket benefit','join-et-'||p_payment_id::text,p_actor
  FROM clubcrm.membership_benefit_rules WHERE package_id=p_package_id AND e_ticket_quota>0
  ON CONFLICT(idempotency_key) DO NOTHING;
 END IF;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data) VALUES('memberships',p_member_id,'ACTIVATE',jsonb_build_object('package_id',p_package_id,'payment_id',p_payment_id,'actor_user_id',p_actor));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_issue_member_tickets(IN p_member_id uuid, IN p_quantity integer, IN p_is_electronic boolean, IN p_reason varchar, IN p_key varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_quantity<=0 OR NOT clubcrm.fn_member_has_active_membership(p_member_id) THEN RAISE EXCEPTION 'Positive ticket quantity and active membership required'; END IF;
 INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key,approved_by_user_id)
 VALUES(gen_random_uuid(),p_member_id,p_quantity,p_is_electronic,'Earned',p_reason,p_key,p_actor);
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_redeem_member_tickets(IN p_member_id uuid, IN p_quantity integer, IN p_is_electronic boolean, IN p_reason varchar, IN p_key varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE bal bigint;
BEGIN
 IF p_quantity<=0 THEN RAISE EXCEPTION 'Ticket quantity must be positive'; END IF;
 PERFORM 1 FROM clubcrm.members WHERE id=p_member_id AND record_status='LIVE' FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'LIVE member not found'; END IF;
 IF p_is_electronic THEN bal:=clubcrm.fn_member_eticket_balance(p_member_id); ELSE bal:=clubcrm.fn_member_ticket_balance(p_member_id); END IF;
 IF bal<p_quantity THEN RAISE EXCEPTION 'Insufficient ticket balance'; END IF;
 INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key,approved_by_user_id)
 VALUES(gen_random_uuid(),p_member_id,p_quantity,p_is_electronic,'Redeemed',p_reason,p_key,p_actor);
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_adjust_loyalty_points(IN p_member_id uuid, IN p_points integer, IN p_reason varchar, IN p_key varchar)
LANGUAGE plpgsql AS $$
BEGIN
 PERFORM clubcrm.adjust_loyalty_points(p_member_id,p_points,p_reason,p_key);
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_redeem_reward(IN p_member_id uuid, IN p_reward_id uuid, IN p_key varchar)
LANGUAGE plpgsql AS $$
DECLARE r record; existing_redemption record;
BEGIN
 SELECT * INTO existing_redemption FROM clubcrm.reward_redemptions WHERE idempotency_key=p_key;
 IF FOUND THEN
  IF existing_redemption.member_id=p_member_id AND existing_redemption.reward_id=p_reward_id THEN RETURN; END IF;
  RAISE EXCEPTION 'Reward redemption idempotency key was already used for another request';
 END IF;
 SELECT * INTO r FROM clubcrm.rewards WHERE id=p_reward_id AND status='Active' AND NOT is_test FOR UPDATE;
 IF NOT FOUND OR NOT clubcrm.fn_reward_is_redeemable(p_member_id,p_reward_id) THEN RAISE EXCEPTION 'Reward is unavailable or member has insufficient points'; END IF;
 INSERT INTO clubcrm.reward_redemptions(id,member_id,reward_id,points_spent,idempotency_key)
 VALUES(gen_random_uuid(),p_member_id,p_reward_id,r.points_cost,p_key);
 PERFORM clubcrm.adjust_loyalty_points(p_member_id,-r.points_cost,'Reward redemption: '||r.name,p_key||'-points');
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_checkin_venue(IN p_entry_id uuid, IN p_venue_id uuid, IN p_member_id uuid, IN p_person_name varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE cap integer; current_count integer; v_package integer; rule record; has_rule boolean; daily_count integer;
BEGIN
 IF NOT clubcrm.fn_venue_is_active(p_venue_id) THEN RAISE EXCEPTION 'Venue is inactive'; END IF;
 IF NOT clubcrm.fn_user_has_venue_access(p_actor,p_venue_id) THEN RAISE EXCEPTION 'Operator does not have access to this venue'; END IF;
 IF p_member_id IS NOT NULL THEN
  IF NOT clubcrm.fn_member_has_active_membership(p_member_id) THEN RAISE EXCEPTION 'Member must have an active membership'; END IF;
  SELECT package_id INTO v_package FROM clubcrm.memberships WHERE member_id=p_member_id;
  SELECT * INTO rule FROM clubcrm.venue_membership_rules WHERE venue_id=p_venue_id AND (package_id=v_package OR package_id IS NULL) ORDER BY package_id NULLS LAST LIMIT 1;
  has_rule:=FOUND;
  IF has_rule AND NOT rule.is_allowed THEN RAISE EXCEPTION 'Membership package is not permitted at this venue'; END IF;
  IF has_rule AND rule.opens_at IS NOT NULL AND (localtime<rule.opens_at OR localtime>rule.closes_at) THEN RAISE EXCEPTION 'Venue access is outside configured hours'; END IF;
  IF has_rule THEN
   SELECT count(*) INTO daily_count FROM clubcrm.venue_entries WHERE member_id=p_member_id AND venue_id=p_venue_id AND entered_at::date=current_date;
   IF daily_count>=rule.max_entries_per_day THEN RAISE EXCEPTION 'Configured daily venue entry limit reached'; END IF;
  END IF;
 END IF;
 SELECT max_capacity INTO cap FROM clubcrm.venues WHERE id=p_venue_id FOR UPDATE;
 current_count:=clubcrm.fn_venue_current_occupancy(p_venue_id);
 IF cap IS NOT NULL AND current_count>=cap THEN RAISE EXCEPTION 'Venue capacity reached'; END IF;
 IF p_member_id IS NOT NULL AND EXISTS(SELECT 1 FROM clubcrm.venue_entries WHERE member_id=p_member_id AND venue_id=p_venue_id AND exited_at IS NULL) THEN RAISE EXCEPTION 'Member already checked in'; END IF;
 INSERT INTO clubcrm.venue_entries(id,venue_id,member_id,person_name,access_type,entry_token,entered_at,entered_by_user_id,created_at)
 VALUES(p_entry_id,p_venue_id,p_member_id,p_person_name,CASE WHEN p_member_id IS NULL THEN 'Visitor' ELSE 'Member' END,gen_random_uuid(),now(),p_actor,now());
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_checkout_venue(IN p_entry_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.venue_entries SET exited_at=now(),exited_by_user_id=p_actor WHERE id=p_entry_id AND exited_at IS NULL;
 IF NOT FOUND THEN RAISE EXCEPTION 'Active venue entry not found'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_create_booking(IN p_booking_id uuid, IN p_member_id uuid, IN p_machine_id uuid, IN p_start timestamptz, IN p_end timestamptz, IN p_key varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $booking$
DECLARE v_package_id integer; v_max_bookings integer:=1; v_bookings_today integer;
BEGIN
 PERFORM 1 FROM clubcrm.gaming_machines WHERE id=p_machine_id FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Gaming station does not exist'; END IF;
 IF NOT clubcrm.fn_member_can_book(p_member_id,p_machine_id,p_start,p_end) THEN RAISE EXCEPTION 'Member or station is not eligible for this booking window'; END IF;
 SELECT package_id INTO v_package_id FROM clubcrm.memberships WHERE member_id=p_member_id AND status='Active';
 SELECT max_bookings_per_day INTO v_max_bookings FROM clubcrm.membership_benefit_rules WHERE package_id=v_package_id;
 IF NOT FOUND THEN v_max_bookings:=1; END IF;
 SELECT count(*) INTO v_bookings_today FROM clubcrm.bookings WHERE member_id=p_member_id AND starts_at::date=p_start::date AND status NOT IN ('Cancelled');
 IF v_bookings_today>=v_max_bookings THEN RAISE EXCEPTION 'Membership package daily booking limit reached'; END IF;
 INSERT INTO clubcrm.bookings(id,member_id,machine_id,starts_at,ends_at,status,idempotency_key,created_by_user_id,updated_by_user_id)
 VALUES(p_booking_id,p_member_id,p_machine_id,p_start,p_end,'Pending',p_key,p_actor,p_actor);
END $booking$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_confirm_booking(IN p_booking_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.bookings SET status='Confirmed',updated_by_user_id=p_actor,updated_at=now() WHERE id=p_booking_id AND status='Pending';
 IF NOT FOUND THEN RAISE EXCEPTION 'Only pending bookings can be confirmed'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_cancel_booking(IN p_booking_id uuid, IN p_actor uuid, IN p_reason varchar)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.bookings SET status='Cancelled',notes=concat_ws(' | ',notes,p_reason),updated_by_user_id=p_actor,updated_at=now() WHERE id=p_booking_id AND status IN ('Pending','Confirmed');
 IF NOT FOUND THEN RAISE EXCEPTION 'Booking cannot be cancelled in its current state'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_start_gaming_session(IN p_session_id uuid, IN p_member_id uuid, IN p_machine_id uuid, IN p_booking_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE rate numeric;
BEGIN
 IF NOT clubcrm.fn_member_has_active_membership(p_member_id) THEN RAISE EXCEPTION 'Active membership required to start a session'; END IF;
 SELECT hourly_rate INTO rate FROM clubcrm.gaming_machines WHERE id=p_machine_id AND status='Online' FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Gaming station is not online'; END IF;
 IF EXISTS(SELECT 1 FROM clubcrm.gaming_activities WHERE machine_id=p_machine_id AND ended_at IS NULL) THEN RAISE EXCEPTION 'Gaming station is already occupied'; END IF;
 IF p_booking_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM clubcrm.bookings WHERE id=p_booking_id AND member_id=p_member_id AND machine_id=p_machine_id AND status='Confirmed' AND starts_at<=now() AND ends_at>now()) THEN RAISE EXCEPTION 'A valid confirmed booking is required'; END IF;
 INSERT INTO clubcrm.gaming_activities(id,member_id,machine_id,started_at,amount,status,booking_id,paused_seconds,hourly_rate,started_by_user_id,updated_at)
 VALUES(p_session_id,p_member_id,p_machine_id,now(),0,'Running',p_booking_id,0,rate,p_actor,now());
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_pause_gaming_session(IN p_session_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.gaming_activities SET status='Paused',paused_at=now(),updated_by_user_id=p_actor,updated_at=now() WHERE id=p_session_id AND status='Running' AND ended_at IS NULL;
 IF NOT FOUND THEN RAISE EXCEPTION 'Only a running session can be paused'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_resume_gaming_session(IN p_session_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.gaming_activities SET status='Running',paused_seconds=paused_seconds+greatest(0,extract(epoch FROM (now()-paused_at))::integer),paused_at=NULL,updated_by_user_id=p_actor,updated_at=now()
 WHERE id=p_session_id AND status='Paused' AND ended_at IS NULL AND paused_at IS NOT NULL;
 IF NOT FOUND THEN RAISE EXCEPTION 'Only a paused session can be resumed'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_complete_gaming_session(IN p_session_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE a record; billable_seconds integer;
BEGIN
 SELECT * INTO a FROM clubcrm.gaming_activities WHERE id=p_session_id AND ended_at IS NULL FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Active session not found'; END IF;
 billable_seconds:=greatest(0,extract(epoch FROM (now()-a.started_at))::integer-a.paused_seconds-CASE WHEN a.paused_at IS NOT NULL THEN extract(epoch FROM (now()-a.paused_at))::integer ELSE 0 END);
 UPDATE clubcrm.gaming_activities SET ended_at=now(),status='Completed',amount=round((coalesce(hourly_rate,0)*billable_seconds/3600.0)::numeric,2),completed_by_user_id=p_actor,updated_by_user_id=p_actor,updated_at=now() WHERE id=p_session_id;
 IF a.booking_id IS NOT NULL THEN UPDATE clubcrm.bookings SET status='Completed',updated_by_user_id=p_actor,updated_at=now() WHERE id=a.booking_id; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_create_support_ticket(IN p_ticket_id uuid, IN p_venue_id uuid, IN p_member_id uuid, IN p_name varchar, IN p_email varchar, IN p_category varchar, IN p_subject varchar, IN p_description varchar, IN p_priority varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF NOT clubcrm.fn_venue_is_active(p_venue_id) THEN RAISE EXCEPTION 'Support ticket requires an active venue'; END IF;
 IF p_member_id IS NOT NULL AND NOT clubcrm.fn_member_is_live(p_member_id) THEN RAISE EXCEPTION 'Support ticket member must be LIVE'; END IF;
 INSERT INTO clubcrm.support_tickets(id,venue_id,member_id,customer_name,customer_email,category,subject,description,priority,status,created_by_user_id,created_at,updated_at)
 VALUES(p_ticket_id,p_venue_id,p_member_id,p_name,p_email,p_category,p_subject,p_description,p_priority,'Open',p_actor,now(),now());
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_assign_support_ticket(IN p_ticket_id uuid, IN p_assignee uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE v_venue uuid;
BEGIN
 SELECT venue_id INTO v_venue FROM clubcrm.support_tickets WHERE id=p_ticket_id FOR UPDATE;
 IF NOT FOUND THEN RAISE EXCEPTION 'Support ticket not found'; END IF;
 IF NOT EXISTS(SELECT 1 FROM clubcrm.users WHERE id=p_assignee AND is_active) THEN RAISE EXCEPTION 'Assignee must be an active CRM user'; END IF;
 IF NOT clubcrm.fn_user_has_venue_access(p_assignee,v_venue) THEN RAISE EXCEPTION 'Assignee does not have access to this venue'; END IF;
 UPDATE clubcrm.support_tickets SET assigned_to_user_id=p_assignee,updated_by_user_id=p_actor,updated_at=now() WHERE id=p_ticket_id;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_update_support_ticket_status(IN p_ticket_id uuid, IN p_status varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_status NOT IN ('Open','In Progress','Waiting','Resolved','Closed') THEN RAISE EXCEPTION 'Invalid support ticket status'; END IF;
 UPDATE clubcrm.support_tickets SET status=p_status,updated_by_user_id=p_actor,updated_at=now(),
  resolved_at=CASE WHEN p_status='Resolved' THEN coalesce(resolved_at,now()) ELSE resolved_at END,
  closed_at=CASE WHEN p_status='Closed' THEN coalesce(closed_at,now()) ELSE closed_at END
 WHERE id=p_ticket_id AND status NOT IN ('Closed');
 IF NOT FOUND THEN RAISE EXCEPTION 'Support ticket cannot transition from its current state'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_create_draw_entry(IN p_entry_id uuid, IN p_draw_id uuid, IN p_member_id uuid, IN p_ticket_number varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF NOT clubcrm.fn_member_has_active_membership(p_member_id) THEN RAISE EXCEPTION 'Active membership required for draw entry'; END IF;
 IF clubcrm.fn_member_ticket_balance(p_member_id)<1 THEN RAISE EXCEPTION 'One member ticket is required for draw entry'; END IF;
 IF NOT EXISTS(SELECT 1 FROM clubcrm.draws WHERE id=p_draw_id AND status IN ('Open','Active') AND (scheduled_at IS NULL OR scheduled_at>=now())) THEN RAISE EXCEPTION 'Draw is not accepting entries'; END IF;
 INSERT INTO clubcrm.draw_entries(id,draw_id,member_id,ticket_number,entered_by_user_id,entered_at)
 VALUES(p_entry_id,p_draw_id,p_member_id,p_ticket_number,p_actor,now());
 INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key,approved_by_user_id)
 VALUES(gen_random_uuid(),p_member_id,1,false,'Redeemed','Draw entry ticket','draw-entry-'||p_entry_id::text,p_actor);
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_queue_member_notification(IN p_notification_id uuid, IN p_member_id uuid, IN p_title varchar, IN p_body varchar)
LANGUAGE plpgsql AS $$
BEGIN
 IF NOT clubcrm.fn_member_is_live(p_member_id) THEN RAISE EXCEPTION 'Notifications can only be queued for LIVE members'; END IF;
 INSERT INTO clubcrm.notifications(id,member_id,title,body,status,created_at) VALUES(p_notification_id,p_member_id,p_title,p_body,'Queued',now());
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_expire_memberships()
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.memberships SET status='Expired' WHERE status IN ('Active','Expiring Soon') AND expires_at<=now();
 UPDATE clubcrm.members m SET membership_status='Expired',updated_at=now()
 WHERE m.record_status='LIVE' AND m.membership_status IN ('Active','Expiring Soon')
 AND NOT EXISTS(SELECT 1 FROM clubcrm.memberships ms WHERE ms.member_id=m.id AND ms.status='Active' AND ms.expires_at>now());
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_update_campaign_delivery(IN p_delivery_id uuid, IN p_status varchar, IN p_error varchar DEFAULT NULL)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_status NOT IN ('Queued','Sent','Delivered','Failed','Skipped','Suppressed') THEN RAISE EXCEPTION 'Invalid campaign delivery status'; END IF;
 UPDATE clubcrm.campaign_deliveries SET status=p_status,error_message=p_error,sent_at=CASE WHEN p_status IN ('Sent','Delivered') THEN coalesce(sent_at,now()) ELSE sent_at END
 WHERE id=p_delivery_id;
 IF NOT FOUND THEN RAISE EXCEPTION 'Campaign delivery not found'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_set_promotion_enabled(IN p_promotion_id uuid, IN p_enabled boolean, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.promotions SET is_enabled=p_enabled,status=CASE WHEN p_enabled THEN 'Active' ELSE 'Disabled' END,updated_at=now(),created_by_user_id=coalesce(created_by_user_id,p_actor)
 WHERE id=p_promotion_id AND (ends_at IS NULL OR ends_at>=now());
 IF NOT FOUND THEN RAISE EXCEPTION 'Promotion not found or already expired'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_audit_member_export(IN p_actor uuid, IN p_rows integer, IN p_filter_applied boolean)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_rows<0 THEN RAISE EXCEPTION 'Export row count cannot be negative'; END IF;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data)
 VALUES('members-export',NULL,'EXPORT',jsonb_build_object('actor_user_id',p_actor,'record_count',p_rows,'filter_applied',p_filter_applied));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_reconcile_member_ticket_balances()
LANGUAGE plpgsql AS $$
BEGIN
 IF EXISTS(SELECT 1 FROM clubcrm.members m WHERE m.record_status='LIVE' AND clubcrm.fn_member_ticket_balance(m.id)<0) THEN
  RAISE EXCEPTION 'Ticket ledger reconciliation found a negative balance';
 END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_reconcile_membership_status()
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.members m SET membership_status=CASE
  WHEN EXISTS(SELECT 1 FROM clubcrm.memberships ms WHERE ms.member_id=m.id AND ms.status='Active' AND ms.expires_at<=now()) THEN 'Expired'
  WHEN EXISTS(SELECT 1 FROM clubcrm.memberships ms WHERE ms.member_id=m.id AND ms.status='Active' AND ms.expires_at>now() AND ms.expires_at<=now()+interval '30 days') THEN 'Expiring Soon'
  WHEN EXISTS(SELECT 1 FROM clubcrm.memberships ms WHERE ms.member_id=m.id AND ms.status='Active' AND ms.expires_at>now()+interval '30 days') THEN 'Active'
  ELSE m.membership_status END,updated_at=now()
 WHERE m.record_status='LIVE' AND m.membership_status<>'Inactive';
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_record_login_audit(IN p_user_id uuid, IN p_success boolean, IN p_ip varchar, IN p_user_agent varchar)
LANGUAGE plpgsql AS $$
BEGIN
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data)
 VALUES('login',p_user_id,CASE WHEN p_success THEN 'LOGIN' ELSE 'LOGIN_FAILED' END,jsonb_build_object('ip',p_ip,'user_agent',left(p_user_agent,500),'at',now()));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_archive_old_ai_messages(IN p_before timestamptz)
LANGUAGE plpgsql AS $$
BEGIN
 DELETE FROM clubcrm.ai_messages WHERE created_at<p_before AND conversation_id IN (SELECT id FROM clubcrm.ai_conversations WHERE updated_at<p_before);
 DELETE FROM clubcrm.ai_conversations WHERE updated_at<p_before;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_approve_ai_action(IN p_approval_id uuid, IN p_approver uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.ai_action_approvals SET status='Approved',approved_by_user_id=p_approver,approved_at=now()
 WHERE id=p_approval_id AND status='Pending' AND requested_by_user_id<>p_approver;
 IF NOT FOUND THEN RAISE EXCEPTION 'Approval is missing, expired, or cannot be self-approved'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_finish_ai_action(IN p_approval_id uuid, IN p_result jsonb, IN p_success boolean)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.ai_action_approvals SET status=CASE WHEN p_success THEN 'Executed' ELSE 'Failed' END,result=p_result,executed_at=now()
 WHERE id=p_approval_id AND status='Approved';
 IF NOT FOUND THEN RAISE EXCEPTION 'Only approved actions can be completed'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_add_membership_benefit_rule(IN p_package_id integer, IN p_tickets integer, IN p_etickets integer, IN p_points numeric, IN p_guests integer, IN p_bookings integer)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_etickets>p_tickets THEN RAISE EXCEPTION 'Electronic ticket quota cannot exceed total ticket quota'; END IF;
 INSERT INTO clubcrm.membership_benefit_rules(package_id,member_ticket_quota,e_ticket_quota,loyalty_points_per_currency,max_guests_per_visit,max_bookings_per_day)
 VALUES(p_package_id,p_tickets,p_etickets,p_points,p_guests,p_bookings)
 ON CONFLICT(package_id) DO UPDATE SET member_ticket_quota=excluded.member_ticket_quota,e_ticket_quota=excluded.e_ticket_quota,loyalty_points_per_currency=excluded.loyalty_points_per_currency,max_guests_per_visit=excluded.max_guests_per_visit,max_bookings_per_day=excluded.max_bookings_per_day,updated_at=now();
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_configure_venue_membership_rule(IN p_venue_id uuid, IN p_package_id integer, IN p_allowed boolean, IN p_entries integer, IN p_guests integer, IN p_opens time, IN p_closes time)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_entries<=0 OR p_guests<0 OR (p_opens IS NOT NULL AND p_closes IS NULL) THEN RAISE EXCEPTION 'Invalid venue access rule'; END IF;
 INSERT INTO clubcrm.venue_membership_rules(venue_id,package_id,is_allowed,max_entries_per_day,max_guests_per_visit,opens_at,closes_at)
 VALUES(p_venue_id,p_package_id,p_allowed,p_entries,p_guests,p_opens,p_closes)
 ON CONFLICT(venue_id,package_id) DO UPDATE SET is_allowed=excluded.is_allowed,max_entries_per_day=excluded.max_entries_per_day,max_guests_per_visit=excluded.max_guests_per_visit,opens_at=excluded.opens_at,closes_at=excluded.closes_at,updated_at=now();
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_create_ai_conversation(IN p_conversation_id uuid, IN p_user_id uuid, IN p_venue_id uuid, IN p_title varchar)
LANGUAGE plpgsql AS $$
BEGIN
 IF NOT EXISTS(SELECT 1 FROM clubcrm.users WHERE id=p_user_id AND is_active) THEN RAISE EXCEPTION 'Active CRM user required'; END IF;
 IF p_venue_id IS NOT NULL AND NOT clubcrm.fn_user_has_venue_access(p_user_id,p_venue_id) THEN RAISE EXCEPTION 'User has no access to the selected venue'; END IF;
 INSERT INTO clubcrm.ai_conversations(id,user_id,venue_id,title) VALUES(p_conversation_id,p_user_id, p_venue_id,coalesce(nullif(trim(p_title),''),'New conversation'));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_append_ai_message(IN p_conversation_id uuid, IN p_role varchar, IN p_content text, IN p_tool_name varchar DEFAULT NULL, IN p_tool_result jsonb DEFAULT NULL)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_role NOT IN ('user','assistant','tool') OR length(p_content)>20000 THEN RAISE EXCEPTION 'Invalid AI message'; END IF;
 INSERT INTO clubcrm.ai_messages(conversation_id,role,content,tool_name,tool_result) VALUES(p_conversation_id,p_role,p_content,p_tool_name,p_tool_result);
 UPDATE clubcrm.ai_conversations SET updated_at=now() WHERE id=p_conversation_id;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_request_ai_action(IN p_approval_id uuid, IN p_conversation_id uuid, IN p_user_id uuid, IN p_action varchar, IN p_payload jsonb)
LANGUAGE plpgsql AS $$
BEGIN
 IF NOT EXISTS(SELECT 1 FROM clubcrm.ai_conversations WHERE id=p_conversation_id AND user_id=p_user_id) THEN RAISE EXCEPTION 'Conversation does not belong to current user'; END IF;
 INSERT INTO clubcrm.ai_action_approvals(id,conversation_id,requested_by_user_id,action_name,action_payload,status)
 VALUES(p_approval_id,p_conversation_id,p_user_id,p_action,p_payload,'Pending');
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_recalculate_member_tier(IN p_member_id uuid)
LANGUAGE plpgsql AS $$
DECLARE points integer; tier_name varchar;
BEGIN
 points:=clubcrm.fn_member_loyalty_balance(p_member_id);
 SELECT name INTO tier_name FROM clubcrm.membership_tiers WHERE is_active AND min_points<=points ORDER BY min_points DESC,sort_order DESC LIMIT 1;
 IF tier_name IS NOT NULL THEN
  UPDATE clubcrm.members SET gaming_tier=tier_name,updated_at=now() WHERE id=p_member_id AND record_status='LIVE';
 END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_refresh_expiring_memberships(IN p_days integer DEFAULT 30)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_days<0 OR p_days>365 THEN RAISE EXCEPTION 'Expiry window must be between 0 and 365 days'; END IF;
 UPDATE clubcrm.memberships SET status='Expiring Soon'
 WHERE status='Active' AND expires_at>now() AND expires_at<=now()+make_interval(days=>p_days);
 UPDATE clubcrm.members SET membership_status='Expiring Soon',updated_at=now()
 WHERE record_status='LIVE' AND EXISTS(SELECT 1 FROM clubcrm.memberships ms WHERE ms.member_id=members.id AND ms.status='Expiring Soon');
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_expire_member_tickets(IN p_member_id uuid, IN p_quantity integer, IN p_key varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_quantity<=0 OR clubcrm.fn_member_ticket_balance(p_member_id)<p_quantity THEN RAISE EXCEPTION 'Invalid ticket expiry quantity'; END IF;
 INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key,approved_by_user_id)
 VALUES(gen_random_uuid(),p_member_id,p_quantity,false,'Expired','Configured ticket expiry',p_key,p_actor);
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_mark_payment_refunded(IN p_payment_id uuid, IN p_actor uuid, IN p_reason varchar)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.payment_transactions SET status='Refunded',metadata=metadata||jsonb_build_object('refund_reason',p_reason,'refunded_by_user_id',p_actor::text,'refunded_at',now())
 WHERE id=p_payment_id AND status='Completed';
 IF NOT FOUND THEN RAISE EXCEPTION 'Only completed payments can be refunded'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_update_gaming_machine_status(IN p_machine_id uuid, IN p_status varchar, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_status NOT IN ('Online','In Use','Maintenance','Offline') THEN RAISE EXCEPTION 'Invalid station status'; END IF;
 IF p_status IN ('Maintenance','Offline') AND EXISTS(SELECT 1 FROM clubcrm.gaming_activities WHERE machine_id=p_machine_id AND ended_at IS NULL) THEN RAISE EXCEPTION 'Cannot take a station offline while a session is active'; END IF;
 UPDATE clubcrm.gaming_machines SET status=p_status,updated_by_user_id=p_actor WHERE id=p_machine_id;
 IF NOT FOUND THEN RAISE EXCEPTION 'Gaming station not found'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_cancel_event_ticket(IN p_ticket_id uuid, IN p_actor uuid, IN p_reason varchar)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.tickets SET status='Cancelled',cancelled_at=now(),cancelled_by_user_id=p_actor WHERE id=p_ticket_id AND status='Valid';
 IF NOT FOUND THEN RAISE EXCEPTION 'Only valid tickets can be cancelled'; END IF;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data) VALUES('tickets',p_ticket_id,'CANCEL',jsonb_build_object('actor_user_id',p_actor,'reason',p_reason));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_checkin_event_ticket(IN p_ticket_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.tickets SET status='Used',checked_in_at=now(),checked_in_by_user_id=p_actor WHERE id=p_ticket_id AND status='Valid';
 IF NOT FOUND THEN RAISE EXCEPTION 'Ticket is invalid, cancelled, refunded, or already used'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_refresh_venue_occupancy_audit(IN p_venue_id uuid)
LANGUAGE plpgsql AS $$
BEGIN
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data)
 VALUES('venue_occupancy',p_venue_id,'SNAPSHOT',jsonb_build_object('occupancy',clubcrm.fn_venue_current_occupancy(p_venue_id),'capacity_remaining',clubcrm.fn_venue_capacity_remaining(p_venue_id),'captured_at',now()));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_set_membership_package_active(IN p_package_id integer, IN p_active boolean)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.membership_packages SET is_active=p_active,updated_at=now() WHERE id=p_package_id AND NOT is_test;
 IF NOT FOUND THEN RAISE EXCEPTION 'Package not found or is a TEST package'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_set_reward_active(IN p_reward_id uuid, IN p_active boolean)
LANGUAGE plpgsql AS $$
BEGIN
 UPDATE clubcrm.rewards SET status=CASE WHEN p_active THEN 'Active' ELSE 'Inactive' END,updated_at=now() WHERE id=p_reward_id AND NOT is_test;
 IF NOT FOUND THEN RAISE EXCEPTION 'Reward not found or is a TEST reward'; END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_create_campaign_delivery(IN p_id uuid, IN p_campaign_id uuid, IN p_member_id uuid, IN p_channel varchar, IN p_recipient varchar, IN p_subject varchar, IN p_body text, IN p_is_test boolean)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_is_test THEN
  INSERT INTO clubcrm.campaign_deliveries(id,campaign_id,member_id,channel,recipient,rendered_subject,rendered_body,status,is_test)
  VALUES(p_id,p_campaign_id,p_member_id,p_channel,p_recipient,p_subject,p_body,'Queued',true);
 ELSE
  IF p_member_id IS NULL OR NOT clubcrm.fn_campaign_member_eligible(p_campaign_id,p_member_id) THEN RAISE EXCEPTION 'Member is not eligible or opted out of this campaign channel'; END IF;
  IF NOT EXISTS(SELECT 1 FROM clubcrm.campaigns WHERE id=p_campaign_id AND channel=p_channel) THEN RAISE EXCEPTION 'Delivery channel does not match campaign configuration'; END IF;
  IF p_channel='Email' AND NOT EXISTS(SELECT 1 FROM clubcrm.members WHERE id=p_member_id AND lower(email)=lower(p_recipient) AND enable_email) THEN RAISE EXCEPTION 'Email recipient does not match member opt-in'; END IF;
  IF p_channel='SMS' AND NOT EXISTS(SELECT 1 FROM clubcrm.members WHERE id=p_member_id AND phone=p_recipient AND enable_sms) THEN RAISE EXCEPTION 'SMS recipient does not match member opt-in'; END IF;
  INSERT INTO clubcrm.campaign_deliveries(id,campaign_id,member_id,channel,recipient,rendered_subject,rendered_body,status,is_test)
  VALUES(p_id,p_campaign_id,p_member_id,p_channel,p_recipient,p_subject,p_body,'Queued',false);
 END IF;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_disable_user(IN p_user_id uuid, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 IF p_user_id=p_actor THEN RAISE EXCEPTION 'Users cannot deactivate their own account'; END IF;
 UPDATE clubcrm.users SET is_active=false WHERE id=p_user_id;
 IF NOT FOUND THEN RAISE EXCEPTION 'User not found'; END IF;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data) VALUES('users',p_user_id,'DEACTIVATE',jsonb_build_object('actor_user_id',p_actor));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_set_user_venue_access(IN p_user_id uuid, IN p_venue_id uuid, IN p_allowed boolean, IN p_actor uuid)
LANGUAGE plpgsql AS $$
BEGIN
 INSERT INTO clubcrm.user_venue_access(user_id,venue_id,is_allowed,is_active) VALUES(p_user_id,p_venue_id,p_allowed,true)
 ON CONFLICT(user_id,venue_id) DO UPDATE SET is_allowed=excluded.is_allowed,is_active=true;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data) VALUES('user_venue_access',p_user_id,'ACCESS_CHANGE',jsonb_build_object('venue_id',p_venue_id,'allowed',p_allowed,'actor_user_id',p_actor));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_set_user_permission(IN p_user_id uuid, IN p_permission_code varchar, IN p_allowed boolean, IN p_actor uuid)
LANGUAGE plpgsql AS $$
DECLARE permission_uuid uuid;
BEGIN
 SELECT id INTO permission_uuid FROM clubcrm.permissions WHERE code=p_permission_code AND is_active;
 IF permission_uuid IS NULL THEN RAISE EXCEPTION 'Permission code is not active'; END IF;
 INSERT INTO clubcrm.user_permissions(user_id,permission_id,is_allowed,is_active) VALUES(p_user_id,permission_uuid,p_allowed,true)
 ON CONFLICT(user_id,permission_id) DO UPDATE SET is_allowed=excluded.is_allowed,is_active=true;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data) VALUES('user_permissions',p_user_id,'PERMISSION_CHANGE',jsonb_build_object('permission',p_permission_code,'allowed',p_allowed,'actor_user_id',p_actor));
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_rebuild_member_search_indexes()
LANGUAGE plpgsql AS $$
BEGIN
 ANALYZE clubcrm.members;
 ANALYZE clubcrm.memberships;
 ANALYZE clubcrm.payment_transactions;
 ANALYZE clubcrm.bookings;
 ANALYZE clubcrm.venue_entries;
END $$;

CREATE OR REPLACE PROCEDURE clubcrm.sp_rebuild_operational_statistics()
LANGUAGE plpgsql AS $$
BEGIN
 ANALYZE clubcrm.tickets;
 ANALYZE clubcrm.gaming_activities;
 ANALYZE clubcrm.support_tickets;
 ANALYZE clubcrm.campaign_deliveries;
 ANALYZE clubcrm.draw_entries;
END $$;

-- Row-level audit triggers for configuration and AI approval history.
CREATE OR REPLACE FUNCTION clubcrm.audit_business_rule_change() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE rid uuid;
BEGIN
 rid:=NULLIF(COALESCE(to_jsonb(NEW)->>'id',to_jsonb(OLD)->>'id'),'')::uuid;
 INSERT INTO clubcrm.audit_logs(table_name,record_id,operation,data)
 VALUES(TG_TABLE_NAME,rid,TG_OP,jsonb_build_object('before',CASE WHEN TG_OP='INSERT' THEN NULL ELSE to_jsonb(OLD) END,'after',CASE WHEN TG_OP='DELETE' THEN NULL ELSE to_jsonb(NEW) END));
 IF TG_OP='DELETE' THEN RETURN OLD; END IF;
 RETURN NEW;
END $$;

DROP TRIGGER IF EXISTS membership_benefit_rules_audit ON clubcrm.membership_benefit_rules;
CREATE TRIGGER membership_benefit_rules_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.membership_benefit_rules FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_business_rule_change();
DROP TRIGGER IF EXISTS venue_membership_rules_audit ON clubcrm.venue_membership_rules;
CREATE TRIGGER venue_membership_rules_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.venue_membership_rules FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_business_rule_change();
DROP TRIGGER IF EXISTS ai_action_approvals_audit ON clubcrm.ai_action_approvals;
CREATE TRIGGER ai_action_approvals_audit AFTER INSERT OR UPDATE OR DELETE ON clubcrm.ai_action_approvals FOR EACH ROW EXECUTE FUNCTION clubcrm.audit_business_rule_change();

-- Restrict the application role to the routines/tables needed by application features.
GRANT SELECT, INSERT, UPDATE, DELETE ON clubcrm.membership_benefit_rules, clubcrm.venue_membership_rules,
 clubcrm.ai_conversations, clubcrm.ai_messages, clubcrm.ai_action_approvals TO crm_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA clubcrm TO crm_app;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA clubcrm TO crm_app;
GRANT EXECUTE ON ALL PROCEDURES IN SCHEMA clubcrm TO crm_app;

CREATE OR REPLACE PROCEDURE clubcrm.sp_cursor_refresh_expired_memberships()
LANGUAGE plpgsql AS $cursor$
DECLARE membership_cursor CURSOR FOR SELECT id FROM clubcrm.memberships WHERE status IN ('Active','Expiring Soon') AND expires_at<=now(); v_membership_id uuid;
BEGIN
 OPEN membership_cursor;
 LOOP
  FETCH membership_cursor INTO v_membership_id;
  EXIT WHEN NOT FOUND;
  UPDATE clubcrm.memberships SET status='Expired' WHERE id=v_membership_id;
 END LOOP;
 CLOSE membership_cursor;
 CALL clubcrm.sp_reconcile_membership_status();
END $cursor$;

COMMIT;
