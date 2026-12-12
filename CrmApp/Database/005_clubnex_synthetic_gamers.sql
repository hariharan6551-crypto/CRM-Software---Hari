BEGIN;

CREATE SCHEMA IF NOT EXISTS clubnex;

CREATE TABLE IF NOT EXISTS clubnex.gaming_tier_rules (
	gaming_tier_level varchar(20) PRIMARY KEY
		CHECK (gaming_tier_level IN ('Bronze', 'Silver', 'Gold', 'Platinum', 'Diamond')),
	minimum_points integer NOT NULL CHECK (minimum_points >= 0),
	next_tier_level varchar(20)
		REFERENCES clubnex.gaming_tier_rules(gaming_tier_level) DEFERRABLE INITIALLY DEFERRED,
	is_active boolean NOT NULL DEFAULT true,
	UNIQUE (minimum_points)
);

INSERT INTO clubnex.gaming_tier_rules
	(gaming_tier_level, minimum_points, next_tier_level, is_active)
VALUES
	('Bronze', 0, 'Silver', true),
	('Silver', 1000, 'Gold', true),
	('Gold', 2000, 'Platinum', true),
	('Platinum', 3000, 'Diamond', true),
	('Diamond', 4000, 'Diamond', true)
ON CONFLICT (gaming_tier_level) DO UPDATE
SET minimum_points = EXCLUDED.minimum_points,
	next_tier_level = EXCLUDED.next_tier_level,
	is_active = EXCLUDED.is_active;

INSERT INTO clubcrm.membership_packages
	(id, name, category, fee, duration_days, is_active, is_test)
VALUES
	(1, 'TEST Bronze Monthly', 'Bronze', 299, 30, true, true),
	(2, 'TEST Silver Quarterly', 'Silver', 799, 90, true, true),
	(3, 'TEST Gold Half-Year', 'Gold', 1499, 180, true, true),
	(4, 'TEST Platinum Annual', 'Platinum', 2499, 365, true, true),
	(5, 'TEST Diamond Annual', 'Diamond', 3999, 365, true, true)
ON CONFLICT (id) DO UPDATE
SET name = EXCLUDED.name,
	category = EXCLUDED.category,
	fee = EXCLUDED.fee,
	duration_days = EXCLUDED.duration_days,
	is_active = EXCLUDED.is_active,
	is_test = true;

SELECT setval(pg_get_serial_sequence('clubcrm.membership_packages', 'id'),
	COALESCE(MAX(id), 1), MAX(id) IS NOT NULL)
FROM clubcrm.membership_packages;

CREATE TABLE IF NOT EXISTS clubnex.gamers (
	gamer_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
	gamer_name varchar(120) NOT NULL,
	member_code varchar(32) NOT NULL UNIQUE,
	email varchar(200) UNIQUE,
	phone varchar(32),
	pincode varchar(6) NOT NULL CHECK (pincode ~ '^[1-9][0-9]{5}$'),
	location_of_gamer varchar(100) NOT NULL,
	gamer_pass_card varchar(32) NOT NULL UNIQUE,
	card_created_date date NOT NULL,
	renewal_date date NOT NULL,
	gaming_tier_level varchar(20) NOT NULL,
	total_point integer NOT NULL DEFAULT 0 CHECK (total_point >= 0),
	total_tickets integer NOT NULL DEFAULT 0 CHECK (total_tickets >= 0),
	total_etickets integer NOT NULL DEFAULT 0 CHECK (total_etickets >= 0),
	total_winning_from_draw numeric(12,2) NOT NULL DEFAULT 0 CHECK (total_winning_from_draw >= 0),
	enable_sms boolean NOT NULL DEFAULT false,
	enable_email boolean NOT NULL DEFAULT false,
	enable_send_push boolean NOT NULL DEFAULT false,
	enable_door_access boolean NOT NULL DEFAULT false,
	approved_by_whom varchar(120) NOT NULL,
	birthday_month date NOT NULL,
	next_tier_level varchar(20) NOT NULL,
	package_id integer NOT NULL REFERENCES clubcrm.membership_packages(id) ON DELETE RESTRICT,
	record_status varchar(8) NOT NULL DEFAULT 'TEST' CHECK (record_status = 'TEST'),
	created_at timestamptz NOT NULL DEFAULT now(),
	updated_at timestamptz NOT NULL DEFAULT now(),
	CHECK (renewal_date > card_created_date)
);

ALTER TABLE clubnex.gamers
	ALTER COLUMN gamer_name SET NOT NULL,
	ALTER COLUMN record_status SET DEFAULT 'TEST';

CREATE INDEX IF NOT EXISTS ix_clubnex_gamers_name ON clubnex.gamers (gamer_name);
CREATE INDEX IF NOT EXISTS ix_clubnex_gamers_location ON clubnex.gamers (location_of_gamer);
CREATE INDEX IF NOT EXISTS ix_clubnex_gamers_tier ON clubnex.gamers (gaming_tier_level);
CREATE INDEX IF NOT EXISTS ix_clubnex_gamers_renewal ON clubnex.gamers (renewal_date);
CREATE INDEX IF NOT EXISTS ix_clubnex_gamers_member_code ON clubnex.gamers (member_code);
CREATE UNIQUE INDEX IF NOT EXISTS ux_clubnex_gamers_card ON clubnex.gamers (gamer_pass_card);

WITH source AS (
	SELECT g.i AS i,
		('TEST-CLB-' || lpad(g.i::text, 5, '0')) AS member_code,
		('TEST-CRD-' || lpad(g.i::text, 6, '0')) AS pass_card,
		(ARRAY[
			'Arun','Priya','Karthik','Suresh','Nandhini','Vignesh','Divya','Mohamed','Santhosh','Harini',
			'HariDhanu','Meena','Raghav','Keerthana','Balaji','Shankar','Janani','Ajith','Deepika','Dinesh',
			'Madhavi','Praveen','Lakshmi','Rahul','Kavya','Siva','Poornima','Arvind','Selvi','Manoj',
			'Gokul','Krithika','Madhan','Preethi','Arul','Thenmozhi','Sridhar','Bhavya','Ganesh','Revathi',
			'Joseph','Ayesha','Naveen','Swetha','Imran','Kanishka','Yogesh','Anitha','Rakesh','Sangeetha'
		])[((g.i - 1) % 50) + 1] || ' ' ||
		(ARRAY[
			'Kumar','Dharshini','Raj','Babu','Devi','Warrior','Lakshmi','Ashik','Krishnan','Raman',
			'Seenu','Nayak','Iyer','Sri','Subramanian','Murugan','Venkatesh','Kannan','Ramesh','Raja',
			'Chandran','Narayanan','Nair','Menon','Perumal','Anandan','Das','Pillai','Reddy','Sharma',
			'Mishra','Bose','Patel','Gupta','Singh','Khan','Thomas','Joseph','Naidu','Yadav',
			'Moorthy','Selvam','Pandian','Balakrishnan','Prasad','Sundaram','Vel','Chatterjee','Ghosh','Mukherjee',
			'Ramachandran','Kesavan','Gopal','Venkat','Arumugam','Mahesh','Roshan','Hassan','Rahman','Mustafa',
			'Srinivasan','Parameswaran','Vijayan','Sankar','Mani','Durai','Kathir','Vinoth','Senthil','Giri',
			'Saravanan','Marimuthu','Rajendran','Hari','Palanisamy','Karthikeyan','Varma','Kapoor','Malhotra','Mehta',
			'Jain','Arora','Tiwari','Dubey','Saxena','Pandey','Bhatt','Trivedi','Kulkarni','Deshmukh',
			'Patil','Joshi','Shinde','More','Nambiar','Kurian','George','Varghese','Abraham','Mathew'
		])[(((g.i - 1) / 50) % 100) + 1] AS gamer_name,
		(ARRAY['600001','600021','600028','600034','600040','600045','600052','600059','600064','600071',
			   '600082','600089','600096','600103','600110','600117','600124','600131','600140','600150'])[((g.i - 1) % 20) + 1] AS pincode,
		(ARRAY['Chennai','Coimbatore','Madurai','Salem','Trichy','Tirunelveli','Vellore','Erode','Sivagangai','Dindigul',
			   'Karur','Thanjavur','Tiruppur','Nagercoil','Velachery','Tambaram','Ambattur','Avadi','Pudukkottai','Kanchipuram'])[((g.i - 1) % 20) + 1] AS city,
		DATE '2026-08-07' + ((g.i - 1) % 180) AS card_date,
		DATE '2026-08-07' + ((g.i - 1) % 180) + ((30 + (g.i % 335))) AS renewal,
		(500 + ((g.i * 79) % 4501)) AS points,
		((g.i * 17) % 500) AS tickets,
		((g.i * 29) % 300) AS etickets,
		((g.i * 137) % 5001)::numeric(12,2) / 10 AS winnings,
		(g.i % 2 = 1) AS sms,
		(g.i % 3 <> 0) AS email_preference,
		(g.i % 5 = 0) AS push_preference,
		(g.i % 4 <> 0) AS door_preference,
		((g.i % 365) + 1) AS birthday_day,
		((g.i % 12) + 1) AS birthday_month,
		((g.i % 5) + 1) AS package
	FROM generate_series(1, 5000) AS g(i)
), prepared AS (
	SELECT source.*, rule.gaming_tier_level, rule.next_tier_level
	FROM source
	JOIN clubnex.gaming_tier_rules rule
	  ON rule.minimum_points <= source.points
	 AND NOT EXISTS (
		SELECT 1 FROM clubnex.gaming_tier_rules higher
		WHERE higher.is_active AND higher.minimum_points <= source.points
		  AND higher.minimum_points > rule.minimum_points
	 )
	WHERE rule.is_active
)
INSERT INTO clubnex.gamers
	(gamer_name, member_code, email, phone, pincode, location_of_gamer,
	 gamer_pass_card, card_created_date, renewal_date, gaming_tier_level,
	 total_point, total_tickets, total_etickets, total_winning_from_draw,
	 enable_sms, enable_email, enable_send_push, enable_door_access,
	 approved_by_whom, birthday_month, next_tier_level, package_id, record_status)
SELECT
	gamer_name, member_code,
	lower(replace(gamer_name, ' ', '.')) || '.' || lpad(i::text, 5, '0') || '@test.clubnex.invalid',
	'+91 90000 ' || lpad(i::text, 5, '0'),
	pincode, city,
	pass_card, card_date, renewal, gaming_tier_level,
	points, tickets, etickets, winnings,
	sms, email_preference, push_preference, door_preference,
	'TEST-APPROVER-HARIDHANU', make_date(2000, birthday_month, least(birthday_day, 28)),
	next_tier_level, package, 'TEST'
FROM prepared
ON CONFLICT (member_code) DO UPDATE
SET gamer_name = EXCLUDED.gamer_name,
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

CREATE OR REPLACE VIEW clubnex.vw_gamers AS
SELECT * FROM clubnex.gamers;

CREATE TABLE IF NOT EXISTS clubnex.gamer_mutations (
	mutation_id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
	gamer_id bigint NOT NULL REFERENCES clubnex.gamers(gamer_id) ON DELETE RESTRICT,
	operation varchar(20) NOT NULL,
	old_value jsonb NOT NULL,
	new_value jsonb NOT NULL,
	approved_by varchar(120) NOT NULL,
	idempotency_key varchar(100) NOT NULL UNIQUE,
	created_at timestamptz NOT NULL DEFAULT now()
);

GRANT USAGE ON SCHEMA clubnex TO crm_app;
GRANT SELECT ON clubnex.gaming_tier_rules, clubnex.gamers, clubnex.gamer_mutations, clubnex.vw_gamers TO crm_app;
GRANT INSERT, UPDATE ON clubnex.gamers, clubnex.gamer_mutations TO crm_app;
GRANT USAGE, SELECT ON SEQUENCE clubnex.gamers_gamer_id_seq, clubnex.gamer_mutations_mutation_id_seq TO crm_app;

COMMIT;
