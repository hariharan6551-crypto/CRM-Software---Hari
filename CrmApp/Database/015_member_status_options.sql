-- Extend operational member status values used by the Edit Member workflow.
-- Existing Expiring Soon / Expired values remain valid for backwards compatibility.
ALTER TABLE clubcrm.members
    DROP CONSTRAINT IF EXISTS members_membership_status_check;

ALTER TABLE clubcrm.members
    ADD CONSTRAINT members_membership_status_check
    CHECK (membership_status IN (
        'Active', 'Inactive', 'Suspended', 'Self-Excluded', 'Partial-Excluded',
        'Expiring Soon', 'Expired'
    ));

COMMENT ON COLUMN clubcrm.members.membership_status IS
    'Operational member status. Self-Excluded and Partial-Excluded are explicit access-restriction states.';
