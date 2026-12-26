-- Import the 5,000 synthetic source gamers into the member domain as TEST records.
-- This migration is additive and idempotent. It never deletes or overwrites LIVE members.
BEGIN;

CREATE TABLE IF NOT EXISTS clubcrm.synthetic_member_source_data (
 source_gamer_id bigint PRIMARY KEY,
 member_id uuid NOT NULL UNIQUE REFERENCES clubcrm.members(id) ON DELETE RESTRICT,
 source_member_code varchar(40) NOT NULL,
 source_renewal_date date NOT NULL,
 source_next_tier varchar(40) NOT NULL,
 source_package_id integer NOT NULL,
 source_record_status varchar(16) NOT NULL CHECK (source_record_status='TEST'),
 source_total_points integer NOT NULL CHECK (source_total_points>=0),
 source_total_tickets integer NOT NULL CHECK (source_total_tickets>=0),
 source_total_etickets integer NOT NULL CHECK (source_total_etickets>=0),
 source_total_draw_winnings numeric(12,2) NOT NULL CHECK (source_total_draw_winnings>=0),
 source_approved_by varchar(120) NOT NULL,
 source_pincode varchar(12) NOT NULL,
 source_location varchar(120) NOT NULL,
 imported_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_synthetic_source_member ON clubcrm.synthetic_member_source_data(member_id);

INSERT INTO clubcrm.members
(id,member_number,full_name,email,phone,notes,membership_category,membership_status,joined_at,created_at,updated_at,city,postal_code,country_code,birthday,gamer_pass_card,card_created_date,gaming_tier,enable_sms,enable_email,enable_push,enable_door_access,record_status)
SELECT md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.member_code,g.gamer_name,lower(g.email),g.phone,
       left('Synthetic TEST import from clubnex.gamers; source_tier='||g.gaming_tier_level||'; source_next_tier='||g.next_tier_level||'; source_package_id='||g.package_id::text,500),
       p.category,'Inactive',g.card_created_date::timestamptz,g.created_at,g.updated_at,
       g.location_of_gamer,g.pincode,'IN',g.birthday_month,g.gamer_pass_card,g.card_created_date,
       CASE WHEN g.gaming_tier_level IN ('Bronze','Silver','Gold','Platinum','VIP') THEN g.gaming_tier_level ELSE NULL END,
       g.enable_sms,g.enable_email,g.enable_send_push,g.enable_door_access,'TEST'
FROM clubnex.gamers g
LEFT JOIN clubcrm.membership_packages p ON p.id=g.package_id
WHERE g.record_status='TEST'
ON CONFLICT (id) DO NOTHING;

INSERT INTO clubcrm.synthetic_member_source_data
(source_gamer_id,member_id,source_member_code,source_renewal_date,source_next_tier,source_package_id,source_record_status,source_total_points,source_total_tickets,source_total_etickets,source_total_draw_winnings,source_approved_by,source_pincode,source_location)
SELECT g.gamer_id,md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.member_code,g.renewal_date,g.next_tier_level,g.package_id,g.record_status,g.total_point,g.total_tickets,g.total_etickets,g.total_winning_from_draw,g.approved_by_whom,g.pincode,g.location_of_gamer
FROM clubnex.gamers g
WHERE g.record_status='TEST'
ON CONFLICT (source_gamer_id) DO NOTHING;

INSERT INTO clubcrm.loyalty_accounts(member_id,balance,updated_at)
SELECT md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.total_point,now()
FROM clubnex.gamers g
WHERE g.record_status='TEST' AND g.total_point>0
ON CONFLICT(member_id) DO NOTHING;

INSERT INTO clubcrm.loyalty_transactions(id,member_id,points_change,reason,idempotency_key)
SELECT md5('clubnex-test-points:'||g.gamer_id::text)::uuid,md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.total_point,'Synthetic TEST import opening balance','synthetic-import-points-'||g.gamer_id::text
FROM clubnex.gamers g
WHERE g.record_status='TEST' AND g.total_point>0
ON CONFLICT(idempotency_key) DO NOTHING;

INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key)
SELECT md5('clubnex-test-ticket:'||g.gamer_id::text)::uuid,md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.total_tickets,false,'Earned','Synthetic TEST import opening ticket balance','synthetic-import-ticket-'||g.gamer_id::text
FROM clubnex.gamers g
WHERE g.record_status='TEST' AND g.total_tickets>0
ON CONFLICT(idempotency_key) DO NOTHING;

INSERT INTO clubcrm.member_ticket_ledger(id,member_id,quantity,is_electronic,operation,reason,idempotency_key)
SELECT md5('clubnex-test-eticket:'||g.gamer_id::text)::uuid,md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.total_etickets,true,'Earned','Synthetic TEST import opening e-ticket balance','synthetic-import-eticket-'||g.gamer_id::text
FROM clubnex.gamers g
WHERE g.record_status='TEST' AND g.total_etickets>0
ON CONFLICT(idempotency_key) DO NOTHING;

INSERT INTO clubcrm.member_draw_winnings(id,member_id,amount,currency_code,draw_reference,status,idempotency_key)
SELECT md5('clubnex-test-winning:'||g.gamer_id::text)::uuid,md5('clubnex-test-member:'||g.gamer_id::text)::uuid,g.total_winning_from_draw,'INR','SYNTHETIC-IMPORT-'||g.gamer_id::text,'Pending','synthetic-import-winning-'||g.gamer_id::text
FROM clubnex.gamers g
WHERE g.record_status='TEST' AND g.total_winning_from_draw>0
ON CONFLICT(idempotency_key) DO NOTHING;

COMMIT;
