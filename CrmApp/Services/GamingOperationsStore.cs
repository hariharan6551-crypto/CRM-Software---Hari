using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class GamingOperationsStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<EventMemberOption>> GetActiveMembersAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, full_name, member_number FROM clubcrm.members WHERE record_status='LIVE' AND membership_status='Active' ORDER BY full_name, member_number;", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var members = new List<EventMemberOption>();
        while (await reader.ReadAsync(cancellationToken))
            members.Add(new() { Id = reader.GetGuid(0), Name = reader.GetString(1), MemberCode = reader.GetString(2) });
        return members;
    }

    public async Task<IReadOnlyList<GamingStationRow>> GetStationsAsync(VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, machine_number, name, venue, status, hourly_rate
            FROM clubcrm.gaming_machines
            WHERE (NOT @restricted OR venue=ANY(@venues))
            ORDER BY venue, machine_number;
            """, connection);
        AddScope(command, scope);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var stations = new List<GamingStationRow>();
        while (await reader.ReadAsync(cancellationToken)) stations.Add(ReadStation(reader));
        return stations;
    }

    public async Task SaveStationAsync(GamingStationInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        var machineNumber = input.MachineNumber.Trim();
        var name = input.Name.Trim();
        var venue = input.Venue.Trim();
        if (input.Status is not ("Online" or "Maintenance" or "Offline")) throw new InvalidOperationException("Choose Online, Maintenance, or Offline. Active sessions control the In Use status.");
        if (scope.IsRestricted && !scope.AllowedVenueNames.Contains(venue, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("You cannot manage stations at this venue.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (input.Id is null)
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO clubcrm.gaming_machines (id, machine_number, name, venue, status, hourly_rate, created_by_user_id, updated_by_user_id)
                VALUES (@id, @number, @name, @venue, @status, @rate, @actor, @actor);
                """, connection);
            insert.Parameters.AddWithValue("id", Guid.NewGuid());
            insert.Parameters.AddWithValue("number", machineNumber);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("venue", venue);
            insert.Parameters.AddWithValue("status", input.Status);
            insert.Parameters.AddWithValue("rate", (object?)input.HourlyRate ?? DBNull.Value);
            insert.Parameters.AddWithValue("actor", actorId);
            await insert.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var stationLock = new NpgsqlCommand("SELECT id FROM clubcrm.gaming_machines WHERE id=@id AND (NOT @restricted OR venue=ANY(@venues)) FOR UPDATE;", connection, transaction))
        {
            stationLock.Parameters.AddWithValue("id", input.Id.Value);
            AddScope(stationLock, scope);
            if (await stationLock.ExecuteScalarAsync(cancellationToken) is null) throw new KeyNotFoundException("Station not found in your venue scope.");
        }
        await using (var activeSession = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM clubcrm.gaming_activities WHERE machine_id=@id AND ended_at IS NULL);", connection, transaction))
        {
            activeSession.Parameters.AddWithValue("id", input.Id.Value);
            if ((bool)(await activeSession.ExecuteScalarAsync(cancellationToken) ?? false)) throw new InvalidOperationException("Station details cannot be changed while a gaming session is active.");
        }
        await using var update = new NpgsqlCommand("""
            UPDATE clubcrm.gaming_machines SET machine_number=@number, name=@name, venue=@venue, status=@status, hourly_rate=@rate, updated_by_user_id=@actor
            WHERE id=@id;
            """, connection, transaction);
        update.Parameters.AddWithValue("id", input.Id.Value);
        update.Parameters.AddWithValue("number", machineNumber);
        update.Parameters.AddWithValue("name", name);
        update.Parameters.AddWithValue("venue", venue);
        update.Parameters.AddWithValue("status", input.Status);
        update.Parameters.AddWithValue("rate", (object?)input.HourlyRate ?? DBNull.Value);
        update.Parameters.AddWithValue("actor", actorId);
        if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new KeyNotFoundException("Station was not updated.");
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<BookingRow>> GetBookingsAsync(VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT booking.id, booking.member_id, member.full_name, booking.machine_id,
                   machine.machine_number, machine.name, machine.venue, booking.starts_at,
                   booking.ends_at, booking.status, booking.notes
            FROM clubcrm.bookings booking
            JOIN clubcrm.members member ON member.id=booking.member_id AND member.record_status='LIVE'
            JOIN clubcrm.gaming_machines machine ON machine.id=booking.machine_id
            WHERE (NOT @restricted OR machine.venue=ANY(@venues))
            ORDER BY booking.starts_at DESC;
            """, connection);
        AddScope(command, scope);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<BookingRow>();
        while (await reader.ReadAsync(cancellationToken)) rows.Add(ReadBooking(reader));
        return rows;
    }

    public async Task<Guid> CreateBookingAsync(BookingInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if (input.MemberId == Guid.Empty || input.MachineId == Guid.Empty) throw new InvalidOperationException("Choose an active member and an available station.");
        if (input.StartsAt <= DateTimeOffset.UtcNow) throw new InvalidOperationException("Choose a future booking start time.");
        var startsAt = input.StartsAt.ToUniversalTime();
        var endsAt = startsAt.AddMinutes(input.DurationMinutes);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var keyLock = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0));", connection, transaction))
        {
            keyLock.Parameters.AddWithValue("key", input.IdempotencyKey);
            await keyLock.ExecuteNonQueryAsync(cancellationToken);
        }
        Guid? previousId;
        await using (var previous = new NpgsqlCommand("SELECT id, member_id, machine_id, starts_at, ends_at FROM clubcrm.bookings WHERE idempotency_key=@key;", connection, transaction))
        {
            previous.Parameters.AddWithValue("key", input.IdempotencyKey);
            await using var reader = await previous.ExecuteReaderAsync(cancellationToken);
            previousId = null;
            if (await reader.ReadAsync(cancellationToken))
            {
                if (reader.GetGuid(1) != input.MemberId || reader.GetGuid(2) != input.MachineId || reader.GetFieldValue<DateTimeOffset>(3) != startsAt || reader.GetFieldValue<DateTimeOffset>(4) != endsAt)
                    throw new InvalidOperationException("This idempotency key was already used for a different booking.");
                previousId = reader.GetGuid(0);
            }
        }
        if (previousId is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return previousId.Value;
        }
        await LockAvailableStationAsync(connection, transaction, input.MachineId, scope, cancellationToken);
        await EnsureActiveMemberAsync(connection, transaction, input.MemberId, cancellationToken);
        await EnsureNoOverlapAsync(connection, transaction, input.MachineId, startsAt, endsAt, null, cancellationToken);
        var bookingId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO clubcrm.bookings (id, member_id, machine_id, starts_at, ends_at, status, idempotency_key, notes, created_by_user_id)
            VALUES (@id, @member, @machine, @start, @end, 'Pending', @key, @notes, @actor);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", bookingId);
            insert.Parameters.AddWithValue("member", input.MemberId);
            insert.Parameters.AddWithValue("machine", input.MachineId);
            insert.Parameters.AddWithValue("start", startsAt);
            insert.Parameters.AddWithValue("end", endsAt);
            insert.Parameters.AddWithValue("key", input.IdempotencyKey);
            insert.Parameters.AddWithValue("notes", (object?)input.Notes?.Trim() ?? DBNull.Value);
            insert.Parameters.AddWithValue("actor", actorId);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await AddNotificationAsync(connection, transaction, input.MemberId, "Booking request received", "Your gaming station reservation is pending staff confirmation.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return bookingId;
    }

    public async Task ConfirmBookingAsync(Guid bookingId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await ChangeBookingStatusAsync(bookingId, actorId, "Confirmed", "Booking confirmed", "Your gaming station reservation is confirmed.", ["Pending"], scope, cancellationToken);
    }

    public async Task CancelBookingAsync(Guid bookingId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await ChangeBookingStatusAsync(bookingId, actorId, "Cancelled", "Booking cancelled", "Your gaming station reservation was cancelled.", ["Pending", "Confirmed"], scope, cancellationToken, allowUnavailableMachine: true);
    }

    public async Task RescheduleBookingAsync(BookingRescheduleInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if (input.StartsAt <= DateTimeOffset.UtcNow) throw new InvalidOperationException("Choose a future booking start time.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Guid machineId;
        Guid memberId;
        await using (var lookup = new NpgsqlCommand("SELECT machine_id, member_id FROM clubcrm.bookings WHERE id=@id;", connection, transaction))
        {
            lookup.Parameters.AddWithValue("id", input.Id);
            await using var reader = await lookup.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("Booking not found.");
            machineId = reader.GetGuid(0);
            memberId = reader.GetGuid(1);
        }
        await LockAvailableStationAsync(connection, transaction, machineId, scope, cancellationToken, allowInUse: true);
        var startsAt = input.StartsAt.ToUniversalTime();
        var endsAt = startsAt.AddMinutes(input.DurationMinutes);
        await EnsureNoOverlapAsync(connection, transaction, machineId, startsAt, endsAt, input.Id, cancellationToken);
        await using (var update = new NpgsqlCommand("""
            UPDATE clubcrm.bookings SET starts_at=@start, ends_at=@end, updated_at=now(), updated_by_user_id=@actor
            WHERE id=@id AND member_id=@member AND status IN ('Pending','Confirmed');
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("start", startsAt);
            update.Parameters.AddWithValue("end", endsAt);
            update.Parameters.AddWithValue("id", input.Id);
            update.Parameters.AddWithValue("member", memberId);
            update.Parameters.AddWithValue("actor", actorId);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Only pending or confirmed bookings can be rescheduled.");
        }
        await AddNotificationAsync(connection, transaction, memberId, "Booking rescheduled", "Your gaming station reservation time has changed.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<GamingSessionRow>> GetSessionsAsync(VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT activity.id, activity.member_id, COALESCE(member.full_name,'Member removed'), activity.machine_id,
                   COALESCE(machine.machine_number,''), COALESCE(machine.name,'Station removed'), COALESCE(machine.venue,''),
                   activity.booking_id, activity.started_at, activity.ended_at, activity.status,
                   activity.paused_seconds, activity.amount
            FROM clubcrm.gaming_activities activity
            LEFT JOIN clubcrm.members member ON member.id=activity.member_id AND member.record_status='LIVE'
            LEFT JOIN clubcrm.gaming_machines machine ON machine.id=activity.machine_id
            WHERE (NOT @restricted OR machine.venue=ANY(@venues))
            ORDER BY activity.started_at DESC LIMIT 200;
            """, connection);
        AddScope(command, scope);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<GamingSessionRow>();
        while (await reader.ReadAsync(cancellationToken)) rows.Add(ReadSession(reader));
        return rows;
    }

    public async Task<Guid> StartSessionAsync(StartGamingSessionInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if (input.MemberId == Guid.Empty || input.MachineId == Guid.Empty) throw new InvalidOperationException("Choose an active member and station.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        decimal? hourlyRate;
        await using (var station = new NpgsqlCommand("SELECT status, hourly_rate FROM clubcrm.gaming_machines WHERE id=@id AND (NOT @restricted OR venue=ANY(@venues)) FOR UPDATE;", connection, transaction))
        {
            station.Parameters.AddWithValue("id", input.MachineId);
            AddScope(station, scope);
            await using var reader = await station.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("Station not found in your venue scope.");
            if (reader.GetString(0) != "Online") throw new InvalidOperationException("Only online stations can start a session.");
            hourlyRate = reader.IsDBNull(1) ? null : reader.GetDecimal(1);
        }
        if (hourlyRate is null) throw new InvalidOperationException("Set an administrator-approved hourly rate before starting a billable session.");
        await EnsureActiveMemberAsync(connection, transaction, input.MemberId, cancellationToken);
        await using (var active = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM clubcrm.gaming_activities WHERE machine_id=@machine AND ended_at IS NULL);", connection, transaction))
        {
            active.Parameters.AddWithValue("machine", input.MachineId);
            if ((bool)(await active.ExecuteScalarAsync(cancellationToken) ?? false)) throw new InvalidOperationException("This station already has an active session.");
        }
        if (input.BookingId is not null)
        {
            await using var booking = new NpgsqlCommand("""
                UPDATE clubcrm.bookings SET status='In Progress', updated_at=now()
                WHERE id=@booking AND member_id=@member AND machine_id=@machine AND status='Confirmed'
                  AND starts_at <= now() + interval '30 minutes' AND ends_at > now()
                  AND (NOT @restricted OR machine_id IN (SELECT id FROM clubcrm.gaming_machines WHERE venue=ANY(@venues)));
                """, connection, transaction);
            booking.Parameters.AddWithValue("booking", input.BookingId.Value);
            booking.Parameters.AddWithValue("member", input.MemberId);
            booking.Parameters.AddWithValue("machine", input.MachineId);
            AddScope(booking, scope);
            if (await booking.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("The confirmed booking is outside its start window or does not match this member and station.");
        }
        var sessionId = Guid.NewGuid();
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO clubcrm.gaming_activities
                (id, member_id, machine_id, started_at, ended_at, amount, status, booking_id, hourly_rate, started_by_user_id, updated_by_user_id)
            VALUES (@id, @member, @machine, now(), NULL, 0, 'Running', @booking, @rate, @actor, @actor);
            """, connection, transaction))
        {
            insert.Parameters.AddWithValue("id", sessionId);
            insert.Parameters.AddWithValue("member", input.MemberId);
            insert.Parameters.AddWithValue("machine", input.MachineId);
            insert.Parameters.AddWithValue("booking", (object?)input.BookingId ?? DBNull.Value);
            insert.Parameters.AddWithValue("rate", hourlyRate.Value);
            insert.Parameters.AddWithValue("actor", actorId);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var updateStation = new NpgsqlCommand("UPDATE clubcrm.gaming_machines SET status='In Use' WHERE id=@id AND status='Online';", connection, transaction))
        {
            updateStation.Parameters.AddWithValue("id", input.MachineId);
            if (await updateStation.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Station availability changed; refresh and try again.");
        }
        await transaction.CommitAsync(cancellationToken);
        return sessionId;
    }

    public Task PauseSessionAsync(Guid sessionId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default) =>
        ChangeSessionStateAsync(sessionId, actorId, "Paused", scope, cancellationToken);

    public Task ResumeSessionAsync(Guid sessionId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default) =>
        ChangeSessionStateAsync(sessionId, actorId, "Running", scope, cancellationToken);

    public async Task CompleteSessionAsync(Guid sessionId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var machineId = await GetAndLockSessionMachineAsync(connection, transaction, sessionId, scope, cancellationToken);
        Guid? bookingId;
        Guid memberId;
        await using (var activity = new NpgsqlCommand("SELECT member_id, booking_id, status FROM clubcrm.gaming_activities WHERE id=@id AND machine_id=@machine FOR UPDATE;", connection, transaction))
        {
            activity.Parameters.AddWithValue("id", sessionId);
            activity.Parameters.AddWithValue("machine", machineId);
            await using var reader = await activity.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("Session not found.");
            var status = reader.GetString(2);
            if (status is not ("Running" or "Paused")) throw new InvalidOperationException("Only active sessions can be completed.");
            memberId = reader.GetGuid(0);
            bookingId = reader.IsDBNull(1) ? null : reader.GetGuid(1);
        }
        await using (var update = new NpgsqlCommand("""
            UPDATE clubcrm.gaming_activities
            SET ended_at=now(), status='Completed', completed_by_user_id=@actor, updated_by_user_id=@actor,
                amount=round(hourly_rate * ceil(greatest(0::numeric,
                    extract(epoch FROM (now()-started_at))::numeric - paused_seconds -
                    CASE WHEN status='Paused' THEN extract(epoch FROM (now()-paused_at))::numeric ELSE 0 END
                ) / 60) / 60, 2), updated_at=now()
            WHERE id=@id AND status IN ('Running','Paused') AND hourly_rate IS NOT NULL;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("actor", actorId);
            update.Parameters.AddWithValue("id", sessionId);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Session pricing is unavailable or its state changed.");
        }
        await using (var station = new NpgsqlCommand("UPDATE clubcrm.gaming_machines SET status='Online' WHERE id=@id AND status='In Use';", connection, transaction))
        {
            station.Parameters.AddWithValue("id", machineId);
            await station.ExecuteNonQueryAsync(cancellationToken);
        }
        if (bookingId is not null)
        {
            await using var booking = new NpgsqlCommand("UPDATE clubcrm.bookings SET status='Completed', updated_at=now() WHERE id=@id AND status='In Progress';", connection, transaction);
            booking.Parameters.AddWithValue("id", bookingId.Value);
            await booking.ExecuteNonQueryAsync(cancellationToken);
        }
        await AddNotificationAsync(connection, transaction, memberId, "Gaming session completed", "Your gaming session has ended. The final charge is available in your session history.", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task ChangeBookingStatusAsync(Guid id, Guid actorId, string newStatus, string title, string body, string[] allowedStatuses, VenueAccessScope scope, CancellationToken cancellationToken, bool allowUnavailableMachine = false)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Guid machineId;
        await using (var lookup = new NpgsqlCommand("SELECT machine_id FROM clubcrm.bookings WHERE id=@id;", connection, transaction))
        {
            lookup.Parameters.AddWithValue("id", id);
            var value = await lookup.ExecuteScalarAsync(cancellationToken);
            if (value is null) throw new KeyNotFoundException("Booking not found.");
            machineId = (Guid)value;
        }
        await LockAvailableStationAsync(connection, transaction, machineId, scope, cancellationToken, allowInUse: !allowUnavailableMachine, allowUnavailable: allowUnavailableMachine);
        Guid memberId;
        await using (var update = new NpgsqlCommand("""
            UPDATE clubcrm.bookings SET status=@status, updated_at=now(), updated_by_user_id=@actor
            WHERE id=@id AND status=ANY(@allowed)
            RETURNING member_id;
            """, connection, transaction))
        {
            update.Parameters.AddWithValue("status", newStatus);
            update.Parameters.AddWithValue("id", id);
            update.Parameters.AddWithValue("allowed", allowedStatuses);
            update.Parameters.AddWithValue("actor", actorId);
            var result = await update.ExecuteScalarAsync(cancellationToken);
            if (result is null) throw new InvalidOperationException("Booking status no longer permits this action.");
            memberId = (Guid)result;
        }
        await AddNotificationAsync(connection, transaction, memberId, title, body, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task LockAvailableStationAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid machineId, VenueAccessScope scope, CancellationToken cancellationToken, bool allowInUse = false, bool allowUnavailable = false)
    {
        await using var command = new NpgsqlCommand("SELECT id FROM clubcrm.gaming_machines WHERE id=@id AND status=ANY(@statuses) AND (NOT @restricted OR venue=ANY(@venues)) FOR UPDATE;", connection, transaction);
        command.Parameters.AddWithValue("id", machineId);
        var statuses = allowUnavailable ? new[] { "Online", "In Use", "Offline", "Maintenance" } : allowInUse ? ["Online", "In Use"] : ["Online"];
        command.Parameters.AddWithValue("statuses", statuses);
        AddScope(command, scope);
        if (await command.ExecuteScalarAsync(cancellationToken) is null) throw new InvalidOperationException("Station is unavailable or outside your venue scope.");
    }

    private static async Task EnsureActiveMemberAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid memberId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM clubcrm.members WHERE id=@id AND record_status='LIVE' AND membership_status='Active');", connection, transaction);
        command.Parameters.AddWithValue("id", memberId);
        if (!(bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false)) throw new InvalidOperationException("Only active members can book or use gaming stations.");
    }

    private static async Task EnsureNoOverlapAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid machineId, DateTimeOffset startsAt, DateTimeOffset endsAt, Guid? excludingBookingId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT 1 FROM clubcrm.bookings
              WHERE machine_id=@machine AND status IN ('Pending','Confirmed','In Progress')
                AND starts_at < @end AND ends_at > @start AND (@exclude IS NULL OR id<>@exclude));
            """, connection, transaction);
        command.Parameters.AddWithValue("machine", machineId);
        command.Parameters.AddWithValue("start", startsAt);
        command.Parameters.AddWithValue("end", endsAt);
        command.Parameters.AddWithValue("exclude", NpgsqlDbType.Uuid, (object?)excludingBookingId ?? DBNull.Value);
        if ((bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false)) throw new InvalidOperationException("This station is already reserved for part of that time. Choose another slot.");
    }

    private static async Task AddNotificationAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid memberId, string title, string body, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("INSERT INTO clubcrm.notifications (id, member_id, title, body, status) VALUES (@id,@member,@title,@body,'Queued');", connection, transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("member", memberId);
        command.Parameters.AddWithValue("title", title);
        command.Parameters.AddWithValue("body", body);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task ChangeSessionStateAsync(Guid sessionId, Guid actorId, string newStatus, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var machineId = await GetAndLockSessionMachineAsync(connection, transaction, sessionId, scope, cancellationToken);
        var sql = newStatus == "Paused"
            ? "UPDATE clubcrm.gaming_activities SET status='Paused', paused_at=now(), updated_at=now(), updated_by_user_id=@actor WHERE id=@id AND status='Running' AND ended_at IS NULL;"
            : "UPDATE clubcrm.gaming_activities SET status='Running', paused_seconds=paused_seconds+floor(extract(epoch FROM (now()-paused_at)))::integer, paused_at=NULL, updated_at=now(), updated_by_user_id=@actor WHERE id=@id AND status='Paused' AND ended_at IS NULL;";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("id", sessionId);
        command.Parameters.AddWithValue("actor", actorId);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Session state changed; refresh before retrying.");
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<Guid> GetAndLockSessionMachineAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid sessionId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        Guid machineId;
        await using (var lookup = new NpgsqlCommand("SELECT machine_id FROM clubcrm.gaming_activities WHERE id=@id AND ended_at IS NULL;", connection, transaction))
        {
            lookup.Parameters.AddWithValue("id", sessionId);
            var result = await lookup.ExecuteScalarAsync(cancellationToken);
            if (result is null or DBNull) throw new KeyNotFoundException("Active session not found.");
            machineId = (Guid)result;
        }
        await using var machine = new NpgsqlCommand("SELECT id FROM clubcrm.gaming_machines WHERE id=@id AND (NOT @restricted OR venue=ANY(@venues)) FOR UPDATE;", connection, transaction);
        machine.Parameters.AddWithValue("id", machineId);
        AddScope(machine, scope);
        if (await machine.ExecuteScalarAsync(cancellationToken) is null) throw new KeyNotFoundException("Session not found in your venue scope.");
        return machineId;
    }

    private static void AddScope(NpgsqlCommand command, VenueAccessScope scope)
    {
        command.Parameters.AddWithValue("restricted", scope.IsRestricted);
        command.Parameters.AddWithValue("venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar, scope.AllowedVenueNames.ToArray());
    }

    private static BookingRow ReadBooking(NpgsqlDataReader reader) => new()
    {
        Id=reader.GetGuid(0), MemberId=reader.GetGuid(1), MemberName=reader.GetString(2), MachineId=reader.GetGuid(3),
        MachineNumber=reader.GetString(4), MachineName=reader.GetString(5), Venue=reader.GetString(6),
        StartsAt=reader.GetFieldValue<DateTimeOffset>(7), EndsAt=reader.GetFieldValue<DateTimeOffset>(8),
        Status=reader.GetString(9), Notes=reader.IsDBNull(10) ? null : reader.GetString(10)
    };

    private static GamingStationRow ReadStation(NpgsqlDataReader reader) => new()
    {
        Id=reader.GetGuid(0), MachineNumber=reader.GetString(1), Name=reader.GetString(2), Venue=reader.GetString(3),
        Status=reader.GetString(4), HourlyRate=reader.IsDBNull(5) ? null : reader.GetDecimal(5)
    };

    private static GamingSessionRow ReadSession(NpgsqlDataReader reader) => new()
    {
        Id=reader.GetGuid(0), MemberId=reader.GetGuid(1), MemberName=reader.GetString(2),
        MachineId=reader.IsDBNull(3) ? null : reader.GetGuid(3), MachineNumber=reader.GetString(4),
        MachineName=reader.GetString(5), Venue=reader.GetString(6), BookingId=reader.IsDBNull(7) ? null : reader.GetGuid(7),
        StartedAt=reader.GetFieldValue<DateTimeOffset>(8), EndedAt=reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
        Status=reader.GetString(10), PausedSeconds=reader.GetInt32(11), Amount=reader.GetDecimal(12)
    };
}
