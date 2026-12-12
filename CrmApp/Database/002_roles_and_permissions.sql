DO $roles$
BEGIN
	IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'crm_master') THEN
		EXECUTE 'CREATE ROLE crm_master LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT';
	END IF;
	IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'crm_app') THEN
		EXECUTE 'CREATE ROLE crm_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT';
	END IF;
END
$roles$;

ALTER ROLE crm_master WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;
ALTER ROLE crm_app WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT;

GRANT CONNECT, CREATE ON DATABASE clubconnect_crm TO crm_master;
GRANT CONNECT ON DATABASE clubconnect_crm TO crm_app;
ALTER SCHEMA clubcrm OWNER TO crm_master;
GRANT USAGE ON SCHEMA clubcrm TO crm_app;

DO $ownership$
DECLARE
	object_record record;
BEGIN
	FOR object_record IN
		SELECT c.relkind, n.nspname, c.relname
		FROM pg_class c
		JOIN pg_namespace n ON n.oid = c.relnamespace
		WHERE n.nspname = 'clubcrm' AND c.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')
	LOOP
		CASE object_record.relkind
			WHEN 'v' THEN EXECUTE format('ALTER VIEW %I.%I OWNER TO crm_master', object_record.nspname, object_record.relname);
			WHEN 'm' THEN EXECUTE format('ALTER MATERIALIZED VIEW %I.%I OWNER TO crm_master', object_record.nspname, object_record.relname);
			WHEN 'S' THEN
				IF NOT EXISTS (
					SELECT 1 FROM pg_depend
					WHERE classid = 'pg_class'::regclass
					  AND objid = to_regclass(format('%I.%I', object_record.nspname, object_record.relname))
					  AND refclassid = 'pg_class'::regclass
					  AND deptype IN ('a', 'i')
				) THEN
					EXECUTE format('ALTER SEQUENCE %I.%I OWNER TO crm_master', object_record.nspname, object_record.relname);
				END IF;
			WHEN 'f' THEN EXECUTE format('ALTER FOREIGN TABLE %I.%I OWNER TO crm_master', object_record.nspname, object_record.relname);
			ELSE EXECUTE format('ALTER TABLE %I.%I OWNER TO crm_master', object_record.nspname, object_record.relname);
		END CASE;
	END LOOP;

	FOR object_record IN
		SELECT p.oid, p.prokind
		FROM pg_proc p
		JOIN pg_namespace n ON n.oid = p.pronamespace
		WHERE n.nspname = 'clubcrm' AND p.prokind IN ('f', 'p')
	LOOP
		IF object_record.prokind = 'p' THEN
			EXECUTE format('ALTER PROCEDURE %s OWNER TO crm_master', object_record.oid::regprocedure);
		ELSE
			EXECUTE format('ALTER FUNCTION %s OWNER TO crm_master', object_record.oid::regprocedure);
		END IF;
	END LOOP;
END
$ownership$;

REVOKE ALL PRIVILEGES ON ALL TABLES IN SCHEMA clubcrm FROM crm_app;
GRANT SELECT ON ALL TABLES IN SCHEMA clubcrm TO crm_app;
GRANT INSERT, UPDATE ON TABLE clubcrm.members, clubcrm.memberships TO crm_app;
GRANT INSERT ON TABLE clubcrm.membership_renewals, clubcrm.payment_transactions,
	clubcrm.loyalty_transactions, clubcrm.users, clubcrm.user_roles, clubcrm.audit_logs TO crm_app;
GRANT INSERT, UPDATE ON TABLE clubcrm.loyalty_accounts TO crm_app;
GRANT INSERT, UPDATE, DELETE ON TABLE clubcrm.club_module_records TO crm_app;
REVOKE ALL PRIVILEGES ON ALL SEQUENCES IN SCHEMA clubcrm FROM crm_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA clubcrm TO crm_app;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA clubcrm TO crm_app;
GRANT EXECUTE ON ALL PROCEDURES IN SCHEMA clubcrm TO crm_app;

ALTER DEFAULT PRIVILEGES FOR ROLE crm_master IN SCHEMA clubcrm
	GRANT SELECT ON TABLES TO crm_app;
ALTER DEFAULT PRIVILEGES FOR ROLE crm_master IN SCHEMA clubcrm
	GRANT USAGE, SELECT ON SEQUENCES TO crm_app;
ALTER DEFAULT PRIVILEGES FOR ROLE crm_master IN SCHEMA clubcrm
	GRANT EXECUTE ON FUNCTIONS TO crm_app;
ALTER DEFAULT PRIVILEGES FOR ROLE crm_master IN SCHEMA clubcrm
	GRANT EXECUTE ON ROUTINES TO crm_app;
