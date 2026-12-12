using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class VenueAccessStore(NpgsqlDataSource dataSource)
{
    public static readonly string[] AccessTypes = ["Member", "Guest", "Visitor", "Temporary Access"];

    public async Task<VenueAccessPageViewModel> GetPageAsync(VenueAccessScope scope, bool canManageCapacity,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var venues = new List<VenueOccupancyRow>();
        await using (var command = new NpgsqlCommand("""
            SELECT venue.id, venue.name, venue.max_capacity,
                   count(entry.id) FILTER (WHERE entry.exited_at IS NULL),
                   count(entry.id) FILTER (WHERE entry.entered_at >= current_date
                       AND entry.access_type IN ('Guest', 'Visitor', 'Temporary Access')),
                   CASE WHEN venue.max_capacity > 0 THEN
                       count(entry.id) FILTER (WHERE entry.exited_at IS NULL) * 100.0 / venue.max_capacity
                   ELSE NULL END
            FROM clubcrm.venues AS venue
            LEFT JOIN clubcrm.venue_entries AS entry ON entry.venue_id = venue.id
            WHERE venue.is_active AND (@restricted = false OR venue.name = ANY(@allowed_venues))
            GROUP BY venue.id, venue.name, venue.max_capacity
            ORDER BY venue.name;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                venues.Add(new VenueOccupancyRow(reader.GetGuid(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2), reader.GetInt64(3), reader.GetInt64(4),
                    reader.IsDBNull(5) ? null : reader.GetDecimal(5)));
            }
        }

        var activeEntries = new List<VenueEntryRow>();
        await using (var command = new NpgsqlCommand("""
            SELECT entry.id, venue.name, entry.person_name, entry.access_type, member.member_number,
                   entry.entered_at, staff.display_name
            FROM clubcrm.venue_entries AS entry
            JOIN clubcrm.venues AS venue ON venue.id = entry.venue_id
            LEFT JOIN clubcrm.members AS member ON member.id = entry.member_id
            JOIN clubcrm.users AS staff ON staff.id = entry.entered_by_user_id
            WHERE entry.exited_at IS NULL AND (@restricted = false OR venue.name = ANY(@allowed_venues))
            ORDER BY entry.entered_at DESC LIMIT 200;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                activeEntries.Add(new VenueEntryRow(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
                    reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.GetFieldValue<DateTimeOffset>(5), reader.GetString(6)));
            }
        }

        return new VenueAccessPageViewModel
        {
            Venues = venues,
            ActiveEntries = activeEntries,
            AccessTypes = AccessTypes,
            CanManageCapacity = canManageCapacity
        };
    }

    public async Task<Guid> CheckInAsync(VenueEntryInput input, Guid actorId, VenueAccessScope scope,
        CancellationToken cancellationToken)
    {
        if (!AccessTypes.Contains(input.AccessType, StringComparer.Ordinal))
            throw new InvalidOperationException("Only member, guest, visitor, and temporary access admissions are enabled. Day passes and event tickets require verified payment or ticket integrations.");
        if (scope.IsRestricted && !scope.AllowedVenueNames.Contains(input.Venue, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("You do not have entry access to this venue.");

        var memberNumber = Normalize(input.MemberNumber);
        var hostMemberNumber = Normalize(input.HostMemberNumber);
        string personName;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid venueId;
        int capacity;
        await using (var venueCommand = new NpgsqlCommand("""
            SELECT id, max_capacity FROM clubcrm.venues
            WHERE name = @venue AND is_active AND max_capacity IS NOT NULL
              AND (@restricted = false OR name = ANY(@allowed_venues))
            FOR UPDATE;
            """, connection, transaction))
        {
            venueCommand.Parameters.AddWithValue("venue", input.Venue);
            AddScope(venueCommand, scope);
            await using var reader = await venueCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("This venue is inactive, outside your access, or has no configured capacity. Configure a positive capacity first.");
            venueId = reader.GetGuid(0);
            capacity = reader.GetInt32(1);
        }

        Guid? memberId = null;
        Guid? hostMemberId = null;
        if (input.AccessType == "Member")
        {
            if (string.IsNullOrWhiteSpace(memberNumber)) throw new InvalidOperationException("Enter the member number for member check-in.");
            await using var memberCommand = new NpgsqlCommand("""
                SELECT member.id, member.full_name
                FROM clubcrm.members AS member
                JOIN clubcrm.memberships AS membership ON membership.member_id = member.id
                WHERE member.member_number = @member_number AND member.record_status = 'LIVE'
                  AND member.membership_status IN ('Active', 'Expiring Soon')
                  AND membership.status IN ('Active', 'Expiring Soon')
                  AND membership.expires_at > now()
                FOR SHARE OF member, membership;
                """, connection, transaction);
            memberCommand.Parameters.AddWithValue("member_number", memberNumber);
            await using var reader = await memberCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("No current active membership matches that member number.");
            memberId = reader.GetGuid(0);
            personName = reader.GetString(1);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(input.PersonName)) throw new InvalidOperationException("Enter the visitor's name.");
            personName = input.PersonName.Trim();
            if (input.AccessType == "Guest")
            {
                if (string.IsNullOrWhiteSpace(hostMemberNumber)) throw new InvalidOperationException("A guest visit requires the host member number.");
                await using var hostCommand = new NpgsqlCommand("""
                    SELECT member.id FROM clubcrm.members AS member
                    JOIN clubcrm.memberships AS membership ON membership.member_id = member.id
                    WHERE member.member_number = @member_number AND member.record_status = 'LIVE'
                      AND member.membership_status IN ('Active', 'Expiring Soon')
                      AND membership.status IN ('Active', 'Expiring Soon') AND membership.expires_at > now()
                    FOR SHARE OF member, membership;
                    """, connection, transaction);
                hostCommand.Parameters.AddWithValue("member_number", hostMemberNumber);
                var hostMemberValue = await hostCommand.ExecuteScalarAsync(cancellationToken);
                hostMemberId = hostMemberValue is Guid hostId ? hostId : null;
                if (hostMemberId is null) throw new InvalidOperationException("No current active host membership matches that member number.");
            }
        }

        await using (var occupancyCommand = new NpgsqlCommand(
            "SELECT count(*) FROM clubcrm.venue_entries WHERE venue_id=@venue_id AND exited_at IS NULL;", connection, transaction))
        {
            occupancyCommand.Parameters.AddWithValue("venue_id", venueId);
            var occupancy = (long)(await occupancyCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (occupancy >= capacity) throw new InvalidOperationException($"Venue capacity is reached ({occupancy:N0}/{capacity:N0}); entry was not recorded.");
        }

        var entryId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO clubcrm.venue_entries
                (id, venue_id, member_id, host_member_id, person_name, access_type, entry_token, entered_by_user_id, notes)
            VALUES (@id, @venue_id, @member_id, @host_id, @person_name, @access_type, @token, @actor_id, @notes);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", entryId);
            insert.Parameters.AddWithValue("venue_id", venueId);
            insert.Parameters.AddWithValue("member_id", (object?)memberId ?? DBNull.Value);
            insert.Parameters.AddWithValue("host_id", (object?)hostMemberId ?? DBNull.Value);
            insert.Parameters.AddWithValue("person_name", personName);
            insert.Parameters.AddWithValue("access_type", input.AccessType);
            insert.Parameters.AddWithValue("token", Guid.NewGuid());
            insert.Parameters.AddWithValue("actor_id", actorId);
            insert.Parameters.AddWithValue("notes", (object?)Normalize(input.Notes) ?? DBNull.Value);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return entryId;
    }

    public async Task CheckOutAsync(Guid entryId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubcrm.venue_entries AS entry
            SET exited_at = now(), exited_by_user_id = @actor_id
            FROM clubcrm.venues AS venue
            WHERE entry.id = @entry_id AND entry.venue_id = venue.id AND entry.exited_at IS NULL
              AND (@restricted = false OR venue.name = ANY(@allowed_venues));
            """, connection);
        command.Parameters.AddWithValue("entry_id", entryId);
        command.Parameters.AddWithValue("actor_id", actorId);
        AddScope(command, scope);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new KeyNotFoundException("Active entry not found in your venue access; it may already be checked out.");
    }

    public async Task SetCapacityAsync(VenueCapacityInput input, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        if (input.Capacity is < 1 or > 100000) throw new InvalidOperationException("Venue capacity must be between 1 and 100,000.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Guid venueId;
        await using (var venueCommand = new NpgsqlCommand("""
            SELECT id FROM clubcrm.venues
            WHERE name = @venue AND is_active AND (@restricted = false OR name = ANY(@allowed_venues))
            FOR UPDATE;
            """, connection, transaction))
        {
            venueCommand.Parameters.AddWithValue("venue", input.Venue);
            AddScope(venueCommand, scope);
            var venueValue = await venueCommand.ExecuteScalarAsync(cancellationToken);
            venueId = venueValue is Guid id ? id : throw new KeyNotFoundException("Active venue not found in your venue access.");
        }

        await using (var occupancyCommand = new NpgsqlCommand(
            "SELECT count(*) FROM clubcrm.venue_entries WHERE venue_id=@venue_id AND exited_at IS NULL;", connection, transaction))
        {
            occupancyCommand.Parameters.AddWithValue("venue_id", venueId);
            var occupancy = (long)(await occupancyCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
            if (input.Capacity < occupancy)
                throw new InvalidOperationException($"Capacity cannot be set below current occupancy ({occupancy:N0}).");
        }

        await using (var updateCommand = new NpgsqlCommand(
            "UPDATE clubcrm.venues SET max_capacity=@capacity WHERE id=@venue_id;", connection, transaction))
        {
            updateCommand.Parameters.AddWithValue("capacity", input.Capacity);
            updateCommand.Parameters.AddWithValue("venue_id", venueId);
            await updateCommand.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static void AddScope(NpgsqlCommand command, VenueAccessScope scope)
    {
        command.Parameters.AddWithValue("restricted", scope.IsRestricted);
        command.Parameters.AddWithValue("allowed_venues", scope.AllowedVenueNames.ToArray());
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
