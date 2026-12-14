	CREATE SCHEMA IF NOT EXISTS clubnex;

CREATE UNLOGGED TABLE IF NOT EXISTS clubnex.gamer_import_staging (
	gamer_id bigint,
	gamer_name varchar(120),
	member_code varchar(32),
	email varchar(200),
	phone varchar(32),
	pincode varchar(6),
	location_of_gamer varchar(100),
	gamer_pass_card varchar(32),
	card_created_date text,
	renewal_date text,
	gaming_tier_level varchar(20),
	total_point integer,
	total_tickets integer,
	total_etickets integer,
	total_winning_from_draw numeric(12,2),
	enable_sms text,
	enable_email text,
	enable_send_push text,
	enable_door_access text,
	approved_by_whom varchar(120),
	birthday_month text,
	next_tier_level varchar(20),
	package_id integer,
	record_status varchar(8),
	created_at text,
	updated_at text
);

TRUNCATE clubnex.gamer_import_staging;

\copy clubnex.gamer_import_staging FROM 'clubnex_synthetic_gamers_5000.csv' WITH (FORMAT csv, HEADER true)

INSERT INTO clubnex.gamers
	(gamer_name, member_code, email, phone, pincode, location_of_gamer,
	 gamer_pass_card, card_created_date, renewal_date, gaming_tier_level,
	 total_point, total_tickets, total_etickets, total_winning_from_draw,
	 enable_sms, enable_email, enable_send_push, enable_door_access,
	 approved_by_whom, birthday_month, next_tier_level, package_id, record_status)
SELECT
	gamer_name, member_code, email, NULLIF(phone, ''), pincode, location_of_gamer,
	gamer_pass_card, to_date(card_created_date, 'DD-MM-YYYY'), to_date(renewal_date, 'DD-MM-YYYY'), gaming_tier_level,
	total_point, total_tickets, total_etickets, total_winning_from_draw,
	lower(enable_sms) = 'true', lower(enable_email) = 'true', lower(enable_send_push) = 'true', lower(enable_door_access) = 'true',
	approved_by_whom, to_date(birthday_month, 'DD-MM-YYYY'), next_tier_level, package_id, 'TEST'
FROM clubnex.gamer_import_staging
WHERE record_status = 'TEST'
ON CONFLICT (member_code) DO UPDATE
SET gamer_name = EXCLUDED.gamer_name,
	email = EXCLUDED.email,
	phone = EXCLUDED.phone,
	pincode = EXCLUDED.pincode,
	location_of_gamer = EXCLUDED.location_of_gamer,
	gamer_pass_card = EXCLUDED.gamer_pass_card,
	card_created_date = EXCLUDED.card_created_date,
	renewal_date = EXCLUDED.renewal_date,
	gaming_tier_level = EXCLUDED.gaming_tier_level,
	total_point = EXCLUDED.total_point,
	total_tickets = EXCLUDED.total_tickets,
	total_etickets = EXCLUDED.total_etickets,
	total_winning_from_draw = EXCLUDED.total_winning_from_draw,
	enable_sms = EXCLUDED.enable_sms,
	enable_email = EXCLUDED.enable_email,
	enable_send_push = EXCLUDED.enable_send_push,
	enable_door_access = EXCLUDED.enable_door_access,
	approved_by_whom = EXCLUDED.approved_by_whom,
	birthday_month = EXCLUDED.birthday_month,
	next_tier_level = EXCLUDED.next_tier_level,
	package_id = EXCLUDED.package_id,
	record_status = 'TEST',
	updated_at = now();

DO $validate$
DECLARE
	imported bigint;
	invalid bigint;
BEGIN
	SELECT count(*) INTO imported FROM clubnex.gamers WHERE record_status = 'TEST';
	SELECT count(*) INTO invalid FROM clubnex.gamers
	WHERE record_status <> 'TEST' OR renewal_date <= card_created_date
	   OR pincode !~ '^[1-9][0-9]{5}$'
	   OR NOT EXISTS (SELECT 1 FROM clubcrm.membership_packages p WHERE p.id = clubnex.gamers.package_id);
	IF imported < 5000 OR invalid > 0 THEN
		RAISE EXCEPTION 'Synthetic gamer import validation failed: imported=%, invalid=%', imported, invalid;
	END IF;
END
$validate$;
