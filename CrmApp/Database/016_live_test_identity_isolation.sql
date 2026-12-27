-- Keep LIVE and TEST member identities isolated while enforcing normalized duplicates within each domain.
-- Existing LIVE and TEST rows are checked before these indexes are created.
BEGIN;

ALTER TABLE clubcrm.members
    DROP CONSTRAINT IF EXISTS members_email_key;

DROP INDEX IF EXISTS clubcrm.ux_members_email_lower;

CREATE UNIQUE INDEX IF NOT EXISTS ux_members_email_lower_live
    ON clubcrm.members (lower(email))
    WHERE record_status = 'LIVE' AND email IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_members_email_lower_test
    ON clubcrm.members (lower(email))
    WHERE record_status = 'TEST' AND email IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_members_phone_digits_live
    ON clubcrm.members (regexp_replace(coalesce(phone, ''), '[^0-9]', '', 'g'))
    WHERE record_status = 'LIVE'
      AND phone IS NOT NULL
      AND regexp_replace(coalesce(phone, ''), '[^0-9]', '', 'g') <> '';

COMMIT;
