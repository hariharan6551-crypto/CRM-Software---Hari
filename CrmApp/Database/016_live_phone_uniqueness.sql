-- Enforce normalized phone uniqueness for operational LIVE members.
-- TEST profiles remain outside the LIVE phone constraint.
-- Existing LIVE duplicates must be resolved before applying this migration.
BEGIN;

CREATE UNIQUE INDEX IF NOT EXISTS ux_members_phone_digits_live
    ON clubcrm.members (regexp_replace(coalesce(phone, ''), '[^0-9]', '', 'g'))
    WHERE record_status = 'LIVE'
      AND phone IS NOT NULL
      AND regexp_replace(coalesce(phone, ''), '[^0-9]', '', 'g') <> '';

COMMIT;
