BEGIN;
CREATE TABLE IF NOT EXISTS clubcrm.data_protection_keys_preview (
 friendly_name varchar(256) PRIMARY KEY,
 xml_data text NOT NULL,
 updated_at timestamptz NOT NULL DEFAULT now()
);
GRANT SELECT,INSERT,UPDATE ON clubcrm.data_protection_keys_preview TO crm_app;
COMMIT;