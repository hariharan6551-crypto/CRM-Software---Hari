using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class EventTicketStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<ClubEventRow>> GetEventsAsync(VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT event.id, event.name, COALESCE(event.event_category, ''), event.description, COALESCE(event.venue, ''),
                   event.scheduled_at, COALESCE(event.event_capacity, 0), COALESCE(event.amount, 0),
                   COALESCE(btrim(event.currency_code), 'INR'), event.status,
                   count(ticket.id) FILTER (WHERE ticket.status NOT IN ('Cancelled', 'Refunded'))::integer,
                   count(ticket.id) FILTER (WHERE ticket.checked_in_at IS NOT NULL)::integer
            FROM clubcrm.club_module_records AS event
            LEFT JOIN clubcrm.tickets AS ticket ON ticket.event_record_id = event.id
            WHERE event.module_slug = 'tickets-events'
              AND (NOT @restrict_venues OR event.venue = ANY(@venue_names))
            GROUP BY event.id
            ORDER BY event.scheduled_at DESC NULLS LAST, event.created_at DESC;
            """, connection);
        command.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        command.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<ClubEventRow>();
        while (await reader.ReadAsync(cancellationToken)) events.Add(ReadEvent(reader));
        return events;
    }

    public async Task<ClubEventRow?> GetEventAsync(Guid eventId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT event.id, event.name, COALESCE(event.event_category, ''), event.description, COALESCE(event.venue, ''),
                   event.scheduled_at, COALESCE(event.event_capacity, 0), COALESCE(event.amount, 0),
                   COALESCE(btrim(event.currency_code), 'INR'), event.status,
                   count(ticket.id) FILTER (WHERE ticket.status NOT IN ('Cancelled', 'Refunded'))::integer,
                   count(ticket.id) FILTER (WHERE ticket.checked_in_at IS NOT NULL)::integer
            FROM clubcrm.club_module_records AS event
            LEFT JOIN clubcrm.tickets AS ticket ON ticket.event_record_id = event.id
            WHERE event.id = @event_id AND event.module_slug = 'tickets-events'
              AND (NOT @restrict_venues OR event.venue = ANY(@venue_names))
            GROUP BY event.id;
            """, connection);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        command.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadEvent(reader) : null;
    }

    public async Task<IReadOnlyList<EventMemberOption>> GetActiveMembersAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, full_name, member_number FROM clubcrm.members
            WHERE record_status = 'LIVE' AND membership_status = 'Active' ORDER BY full_name, member_number;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var members = new List<EventMemberOption>();
        while (await reader.ReadAsync(cancellationToken)) members.Add(new() { Id = reader.GetGuid(0), Name = reader.GetString(1), MemberCode = reader.GetString(2) });
        return members;
    }

    public async Task<IReadOnlyList<EventTicketRow>> GetEventTicketsAsync(Guid eventId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT ticket.id, ticket.ticket_number, COALESCE(member.full_name, 'Member removed'),
                   COALESCE(member.member_number, ''), ticket.status, ticket.price,
                   COALESCE(btrim(event.currency_code), 'INR'), payment.status, ticket.created_at, ticket.checked_in_at
            FROM clubcrm.tickets AS ticket
            JOIN clubcrm.club_module_records AS event ON event.id = ticket.event_record_id
            LEFT JOIN clubcrm.members AS member ON member.id = ticket.member_id AND member.record_status = 'LIVE'
            LEFT JOIN clubcrm.payment_transactions AS payment ON payment.id = ticket.payment_id
            WHERE ticket.event_record_id = @event_id
              AND (NOT @restrict_venues OR event.venue = ANY(@venue_names))
            ORDER BY ticket.created_at DESC;
            """, connection);
        command.Parameters.AddWithValue("event_id", eventId);
        command.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        command.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tickets = new List<EventTicketRow>();
        while (await reader.ReadAsync(cancellationToken))
            tickets.Add(new() { Id = reader.GetGuid(0), TicketNumber = reader.GetString(1), MemberName = reader.GetString(2), MemberCode = reader.GetString(3), Status = reader.GetString(4), Price = reader.GetDecimal(5), CurrencyCode = reader.GetString(6), PaymentStatus = reader.IsDBNull(7) ? null : reader.GetString(7), CreatedAt = reader.GetFieldValue<DateTimeOffset>(8), CheckedInAt = reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9) });
        return tickets;
    }

    public async Task<Guid> SaveEventAsync(ClubEventInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if ((input.Status is "Scheduled" or "Published") && input.ScheduledAt <= DateTimeOffset.UtcNow) throw new InvalidOperationException("Schedule the event for a future date and time before publishing it.");
        if (input.Status is not ("Scheduled" or "Published" or "Cancelled" or "Completed")) throw new InvalidOperationException("Choose a supported event status.");
        if (string.IsNullOrWhiteSpace(input.CurrencyCode)) throw new InvalidOperationException("Enter a three-letter ISO currency code.");
        var currency = input.CurrencyCode.Trim().ToUpperInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(currency, "^[A-Z]{3}$")) throw new InvalidOperationException("Enter a three-letter ISO currency code.");
        if (scope.IsRestricted && !scope.AllowedVenueNames.Contains(input.Venue, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("You are not assigned to manage events at this venue.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (input.Id is null)
        {
            var id = Guid.NewGuid();
            await using var command = new NpgsqlCommand("""
                INSERT INTO clubcrm.club_module_records
                    (id, module_slug, name, description, venue, scheduled_at, status, amount, event_category, event_capacity, currency_code, fields)
                VALUES (@id, 'tickets-events', @name, @description, @venue, @scheduled_at, @status, @amount, @category, @capacity, @currency,
                        jsonb_build_object('created_by_user_id', @actor::text));
                """, connection);
            AddEventParameters(command, input, id, actorId, currency);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return id;
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var eventLock = new NpgsqlCommand("""
            SELECT id FROM clubcrm.club_module_records
            WHERE id=@id AND module_slug='tickets-events'
              AND (NOT @restrict_venues OR venue=ANY(@venue_names))
            FOR UPDATE;
            """, connection, transaction))
        {
            eventLock.Parameters.AddWithValue("id", input.Id.Value);
            eventLock.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
            eventLock.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
            if (await eventLock.ExecuteScalarAsync(cancellationToken) is null) throw new KeyNotFoundException("The event was not found or is outside your assigned venues.");
        }
        await using (var countCommand = new NpgsqlCommand("SELECT count(*) FROM clubcrm.tickets WHERE event_record_id=@event AND status NOT IN ('Cancelled', 'Refunded');", connection, transaction))
        {
            countCommand.Parameters.AddWithValue("event", input.Id.Value);
            if ((long)(await countCommand.ExecuteScalarAsync(cancellationToken) ?? 0L) > input.Capacity)
                throw new InvalidOperationException("Capacity cannot be reduced below the number of tickets already issued.");
        }
        await using (var command = new NpgsqlCommand("""
            UPDATE clubcrm.club_module_records
            SET name=@name, description=@description, venue=@venue, scheduled_at=@scheduled_at,
                status=@status, amount=@amount, event_category=@category, event_capacity=@capacity,
                currency_code=@currency, fields=fields || jsonb_build_object('updated_by_user_id', @actor::text), updated_at=now()
            WHERE id=@id AND module_slug='tickets-events';
            """, connection, transaction))
        {
            AddEventParameters(command, input, input.Id.Value, actorId, currency);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new KeyNotFoundException("The event could not be updated.");
        }
        if (input.Status == "Cancelled")
        {
            await using (var cancelTickets = new NpgsqlCommand("""
                UPDATE clubcrm.tickets ticket
                SET status='Cancelled', cancelled_at=now(), cancelled_by_user_id=@actor
                WHERE ticket.event_record_id=@event AND ticket.status='Valid'
                  AND NOT EXISTS (SELECT 1 FROM clubcrm.payment_transactions paid WHERE paid.id=ticket.payment_id AND paid.status='Completed');
                """, connection, transaction))
            {
                cancelTickets.Parameters.AddWithValue("event", input.Id.Value);
                cancelTickets.Parameters.AddWithValue("actor", actorId);
                await cancelTickets.ExecuteNonQueryAsync(cancellationToken);
            }
            await using var failPending = new NpgsqlCommand("""
                UPDATE clubcrm.payment_transactions payment
                SET status='Failed', metadata=metadata || jsonb_build_object('event_cancelled_by', @actor::text)
                WHERE payment.status='Pending' AND payment.id IN
                    (SELECT ticket.payment_id FROM clubcrm.tickets ticket WHERE ticket.event_record_id=@event AND ticket.status='Cancelled' AND ticket.payment_id IS NOT NULL);
                """, connection, transaction);
            failPending.Parameters.AddWithValue("event", input.Id.Value);
            failPending.Parameters.AddWithValue("actor", actorId);
            await failPending.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return input.Id.Value;
    }

    public async Task<Guid> IssueTicketAsync(IssueEventTicketInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if (input.MemberId == Guid.Empty || input.EventId == Guid.Empty) throw new InvalidOperationException("Select a valid event and active member.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var keyLock = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0));", connection, transaction))
        {
            keyLock.Parameters.AddWithValue("key", input.IdempotencyKey);
            await keyLock.ExecuteNonQueryAsync(cancellationToken);
        }
        Guid? priorTicketId;
        await using (var existing = new NpgsqlCommand("""
            SELECT ticket.id, ticket.event_record_id, ticket.member_id,
                   (NOT @restrict_venues OR event.venue=ANY(@venue_names))
            FROM clubcrm.tickets ticket
            JOIN clubcrm.club_module_records event ON event.id=ticket.event_record_id
            WHERE ticket.idempotency_key=@key;
            """, connection, transaction))
        {
            existing.Parameters.AddWithValue("key", input.IdempotencyKey);
            existing.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
            existing.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
            await using var reader = await existing.ExecuteReaderAsync(cancellationToken);
            priorTicketId = null;
            if (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.GetBoolean(3)) throw new KeyNotFoundException("The ticket is outside your assigned venue scope.");
                if (reader.GetGuid(1) != input.EventId || reader.GetGuid(2) != input.MemberId) throw new InvalidOperationException("This idempotency key was already used for a different ticket request.");
                priorTicketId = reader.GetGuid(0);
            }
        }
        if (priorTicketId is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return priorTicketId.Value;
        }

        decimal amount;
        string currency;
        int capacity;
        string eventName;
        DateTimeOffset scheduledAt;
        await using (var eventCommand = new NpgsqlCommand("""
            SELECT name, COALESCE(amount, 0), COALESCE(btrim(currency_code), 'INR'), event_capacity, scheduled_at, status, venue
            FROM clubcrm.club_module_records
            WHERE id=@id AND module_slug='tickets-events'
              AND (NOT @restrict_venues OR venue=ANY(@venue_names))
            FOR UPDATE;
            """, connection, transaction))
        {
            eventCommand.Parameters.AddWithValue("id", input.EventId);
            eventCommand.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
            eventCommand.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
            await using var reader = await eventCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("The event was not found or is outside your assigned venues.");
            eventName = reader.GetString(0);
            amount = reader.GetDecimal(1);
            currency = reader.GetString(2);
            capacity = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
            scheduledAt = reader.GetFieldValue<DateTimeOffset>(4);
            if (reader.GetString(5) != "Published") throw new InvalidOperationException("Only published events can issue tickets.");
            if (scheduledAt <= DateTimeOffset.UtcNow) throw new InvalidOperationException("Tickets cannot be issued for events that have already started.");
        }
        if (capacity <= 0) throw new InvalidOperationException("Set an event capacity before issuing tickets.");

        await using (var memberCommand = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM clubcrm.members WHERE id=@member AND record_status='LIVE' AND membership_status='Active');", connection, transaction))
        {
            memberCommand.Parameters.AddWithValue("member", input.MemberId);
            if (!(bool)(await memberCommand.ExecuteScalarAsync(cancellationToken) ?? false)) throw new InvalidOperationException("Tickets can only be issued to an active member.");
        }
        await using (var capacityCommand = new NpgsqlCommand("SELECT count(*) FROM clubcrm.tickets WHERE event_record_id=@event AND status NOT IN ('Cancelled', 'Refunded');", connection, transaction))
        {
            capacityCommand.Parameters.AddWithValue("event", input.EventId);
            if ((long)(await capacityCommand.ExecuteScalarAsync(cancellationToken) ?? 0L) >= capacity) throw new InvalidOperationException("The event has reached its ticket capacity.");
        }

        var ticketId = Guid.NewGuid();
        var paymentId = amount > 0 ? Guid.NewGuid() : (Guid?)null;
        if (paymentId is not null)
        {
            await using var paymentCommand = new NpgsqlCommand("""
                INSERT INTO clubcrm.payment_transactions
                    (id, transaction_reference, member_id, transaction_type, amount, status, payment_method, idempotency_key, metadata, currency_code)
                VALUES (@id, @reference, @member, 'Event Ticket', @amount, 'Pending', 'Manual verification required', @key,
                        jsonb_build_object('event_record_id', @event_id, 'ticket_request_key', @request_key), @currency);
                """, connection, transaction);
            paymentCommand.Parameters.AddWithValue("id", paymentId.Value);
            paymentCommand.Parameters.AddWithValue("reference", "EVT-" + Guid.NewGuid().ToString("N")[..20].ToUpperInvariant());
            paymentCommand.Parameters.AddWithValue("member", input.MemberId);
            paymentCommand.Parameters.AddWithValue("amount", amount);
            paymentCommand.Parameters.AddWithValue("key", "evt-pay-" + input.IdempotencyKey);
            paymentCommand.Parameters.AddWithValue("event_id", input.EventId);
            paymentCommand.Parameters.AddWithValue("request_key", input.IdempotencyKey);
            paymentCommand.Parameters.AddWithValue("currency", currency);
            await paymentCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var ticketCommand = new NpgsqlCommand("""
            INSERT INTO clubcrm.tickets
                (id, ticket_number, member_id, event_name, qr_token, status, price, event_record_id, payment_id, idempotency_key, issued_by_user_id)
            VALUES (@id, @number, @member, @event_name, @token, 'Valid', @price, @event, @payment, @key, @actor);
            """, connection, transaction))
        {
            ticketCommand.Parameters.AddWithValue("id", ticketId);
            ticketCommand.Parameters.AddWithValue("number", "TKT-" + Guid.NewGuid().ToString("N")[..20].ToUpperInvariant());
            ticketCommand.Parameters.AddWithValue("member", input.MemberId);
            ticketCommand.Parameters.AddWithValue("event_name", eventName);
            ticketCommand.Parameters.AddWithValue("token", Guid.NewGuid());
            ticketCommand.Parameters.AddWithValue("price", amount);
            ticketCommand.Parameters.AddWithValue("event", input.EventId);
            ticketCommand.Parameters.AddWithValue("payment", paymentId is null ? DBNull.Value : paymentId.Value);
            ticketCommand.Parameters.AddWithValue("key", input.IdempotencyKey);
            ticketCommand.Parameters.AddWithValue("actor", actorId);
            await ticketCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return ticketId;
    }

    public async Task<EventTicketViewModel?> GetTicketAsync(Guid ticketId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT ticket.id, ticket.ticket_number, event.name, COALESCE(member.full_name, 'Member removed'),
                   COALESCE(member.member_number, ''), ticket.status, ticket.price,
                   COALESCE(btrim(event.currency_code), 'INR'), payment.status, event.scheduled_at,
                   COALESCE(event.venue, ''), ticket.checked_in_at, ticket.qr_token, event.id
            FROM clubcrm.tickets ticket
            JOIN clubcrm.club_module_records event ON event.id=ticket.event_record_id
            LEFT JOIN clubcrm.members member ON member.id=ticket.member_id AND member.record_status='LIVE'
            LEFT JOIN clubcrm.payment_transactions payment ON payment.id=ticket.payment_id
            WHERE ticket.id=@ticket_id
              AND (NOT @restrict_venues OR event.venue=ANY(@venue_names));
            """, connection);
        command.Parameters.AddWithValue("ticket_id", ticketId);
        command.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        command.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new() { Id = reader.GetGuid(0), TicketNumber = reader.GetString(1), EventName = reader.GetString(2), MemberName = reader.GetString(3), MemberCode = reader.GetString(4), Status = reader.GetString(5), Price = reader.GetDecimal(6), CurrencyCode = reader.GetString(7), PaymentStatus = reader.IsDBNull(8) ? null : reader.GetString(8), EventAt = reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9), Venue = reader.GetString(10), CheckedInAt = reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11), QrToken = reader.GetGuid(12).ToString("D"), EventId = reader.GetGuid(13) };
    }

    public async Task CheckInAsync(Guid ticketId, string token, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var select = new NpgsqlCommand("""
            SELECT ticket.status, payment.status, event.status, event.venue
            FROM clubcrm.tickets ticket
            JOIN clubcrm.club_module_records event ON event.id=ticket.event_record_id
            LEFT JOIN clubcrm.payment_transactions payment ON payment.id=ticket.payment_id
            WHERE ticket.id=@id AND ticket.qr_token=@token
              AND (NOT @restrict_venues OR event.venue=ANY(@venue_names))
            FOR UPDATE OF ticket;
            """, connection, transaction);
        select.Parameters.AddWithValue("id", ticketId);
        select.Parameters.AddWithValue("token", Guid.TryParse(token, out var parsed) ? parsed : Guid.Empty);
        select.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        select.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        string ticketStatus;
        string? paymentStatus;
        string eventStatus;
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("The ticket could not be found in your venue scope.");
            ticketStatus = reader.GetString(0);
            paymentStatus = reader.IsDBNull(1) ? null : reader.GetString(1);
            eventStatus = reader.GetString(2);
        }
        if (ticketStatus != "Valid") throw new InvalidOperationException("This ticket is not valid or has already been used.");
        if (paymentStatus is not null && paymentStatus != "Completed") throw new InvalidOperationException("Ticket payment must be verified before check-in.");
        if (eventStatus is "Cancelled" or "Completed") throw new InvalidOperationException("This event is not accepting check-ins.");
        await using var update = new NpgsqlCommand("UPDATE clubcrm.tickets SET status='Used', checked_in_at=now(), checked_in_by_user_id=@actor WHERE id=@id AND status='Valid';", connection, transaction);
        update.Parameters.AddWithValue("actor", actorId);
        update.Parameters.AddWithValue("id", ticketId);
        if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("The ticket was checked in by another operator.");
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ConfirmPaymentAsync(Guid ticketId, string verificationReference, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(verificationReference) || verificationReference.Trim().Length > 100) throw new InvalidOperationException("Enter the verified receipt or payment reference (up to 100 characters).");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubcrm.payment_transactions payment
            SET status='Completed', payment_method='Verified manually', metadata=metadata || jsonb_build_object('verified_by', @actor::text, 'verified_at', now(), 'verification_reference', @reference)
            FROM clubcrm.tickets ticket
            JOIN clubcrm.club_module_records event ON event.id=ticket.event_record_id
            WHERE ticket.id=@ticket AND ticket.payment_id=payment.id
              AND payment.status='Pending' AND payment.transaction_type='Event Ticket'
              AND ticket.status='Valid' AND event.status='Published'
              AND (NOT @restrict_venues OR event.venue=ANY(@venue_names));
            """, connection, transaction);
        command.Parameters.AddWithValue("actor", actorId);
        command.Parameters.AddWithValue("reference", verificationReference.Trim());
        command.Parameters.AddWithValue("ticket", ticketId);
        command.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        command.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("No pending event-ticket payment exists for this ticket. Verify the payment receipt first.");
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RefundTicketAsync(Guid ticketId, string refundReference, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refundReference) || refundReference.Trim().Length > 100) throw new InvalidOperationException("Enter the verified gateway or refund reference (up to 100 characters).");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        Guid paymentId;
        Guid memberId;
        decimal amount;
        string currency;
        await using (var select = new NpgsqlCommand("""
            SELECT ticket.payment_id, ticket.member_id, payment.amount, payment.currency_code::text, ticket.status
            FROM clubcrm.tickets ticket
            JOIN clubcrm.payment_transactions payment ON payment.id=ticket.payment_id
            JOIN clubcrm.club_module_records event ON event.id=ticket.event_record_id
            WHERE ticket.id=@ticket AND payment.status='Completed' AND payment.transaction_type='Event Ticket'
              AND ticket.status='Valid' AND ticket.checked_in_at IS NULL
              AND (NOT @restrict_venues OR event.venue=ANY(@venue_names))
            FOR UPDATE OF ticket, payment;
            """, connection, transaction))
        {
            select.Parameters.AddWithValue("ticket", ticketId);
            select.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
            select.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("Only unused tickets with a completed event payment can be refunded.");
            paymentId = reader.GetGuid(0);
            memberId = reader.GetGuid(1);
            amount = reader.GetDecimal(2);
            currency = reader.GetString(3).Trim();
        }
        var refundId = Guid.NewGuid();
        await using (var refund = new NpgsqlCommand("""
            INSERT INTO clubcrm.payment_transactions
                (id, transaction_reference, member_id, transaction_type, amount, status, payment_method, idempotency_key, metadata, currency_code)
            VALUES (@id, @reference, @member, 'Event Ticket Refund', @amount, 'Completed', 'Verified refund', @key,
                    jsonb_build_object('original_payment_id', @original::text, 'refund_reference', @refund_reference, 'verified_by', @actor::text, 'verified_at', now()), @currency)
            ON CONFLICT (idempotency_key) DO NOTHING;
            """, connection, transaction))
        {
            refund.Parameters.AddWithValue("id", refundId);
            refund.Parameters.AddWithValue("reference", "REF-" + Guid.NewGuid().ToString("N")[..20].ToUpperInvariant());
            refund.Parameters.AddWithValue("member", memberId);
            refund.Parameters.AddWithValue("amount", amount);
            refund.Parameters.AddWithValue("key", "event-refund-" + ticketId.ToString("N"));
            refund.Parameters.AddWithValue("original", paymentId);
            refund.Parameters.AddWithValue("refund_reference", refundReference.Trim());
            refund.Parameters.AddWithValue("actor", actorId);
            refund.Parameters.AddWithValue("currency", currency);
            await refund.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var updatePayment = new NpgsqlCommand("UPDATE clubcrm.payment_transactions SET status='Refunded', metadata=metadata || jsonb_build_object('refund_reference', @reference, 'refunded_by', @actor::text, 'refunded_at', now()) WHERE id=@payment AND status='Completed';", connection, transaction))
        {
            updatePayment.Parameters.AddWithValue("reference", refundReference.Trim());
            updatePayment.Parameters.AddWithValue("actor", actorId);
            updatePayment.Parameters.AddWithValue("payment", paymentId);
            if (await updatePayment.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("The original payment has already changed; reconcile the refund before retrying.");
        }
        await using (var updateTicket = new NpgsqlCommand("UPDATE clubcrm.tickets SET status='Refunded', refunded_at=now(), refunded_by_user_id=@actor WHERE id=@ticket AND status='Valid' AND checked_in_at IS NULL;", connection, transaction))
        {
            updateTicket.Parameters.AddWithValue("actor", actorId);
            updateTicket.Parameters.AddWithValue("ticket", ticketId);
            if (await updateTicket.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("The ticket status changed before the refund was recorded.");
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task CancelTicketAsync(Guid ticketId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubcrm.tickets ticket
            SET status='Cancelled', cancelled_at=now(), cancelled_by_user_id=@actor
            FROM clubcrm.club_module_records event
            WHERE ticket.id=@ticket AND ticket.event_record_id=event.id
              AND ticket.status='Valid' AND ticket.checked_in_at IS NULL
              AND NOT EXISTS (SELECT 1 FROM clubcrm.payment_transactions paid WHERE paid.id=ticket.payment_id AND paid.status='Completed')
              AND (NOT @restrict_venues OR event.venue=ANY(@venue_names));
            """, connection, transaction);
        command.Parameters.AddWithValue("actor", actorId);
        command.Parameters.AddWithValue("ticket", ticketId);
        command.Parameters.AddWithValue("restrict_venues", scope.IsRestricted);
        command.Parameters.AddWithValue("venue_names", scope.AllowedVenueNames.ToArray());
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1) throw new InvalidOperationException("Only unused, valid tickets can be cancelled. Completed payments require a separately verified refund.");
        await using var payment = new NpgsqlCommand("""
            UPDATE clubcrm.payment_transactions SET status='Failed', metadata=metadata || jsonb_build_object('ticket_cancelled_by', @actor::text)
            WHERE id=(SELECT payment_id FROM clubcrm.tickets WHERE id=@ticket) AND status='Pending';
            """, connection, transaction);
        payment.Parameters.AddWithValue("actor", actorId);
        payment.Parameters.AddWithValue("ticket", ticketId);
        await payment.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static ClubEventRow ReadEvent(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetGuid(0), Name = reader.GetString(1), Category = reader.GetString(2),
        Description = reader.IsDBNull(3) ? null : reader.GetString(3), Venue = reader.GetString(4),
        ScheduledAt = reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5), Capacity = reader.GetInt32(6),
        Price = reader.GetDecimal(7), CurrencyCode = reader.GetString(8), Status = reader.GetString(9),
        TicketCount = reader.GetInt32(10), CheckedInCount = reader.GetInt32(11)
    };

    private static void AddEventParameters(NpgsqlCommand command, ClubEventInput input, Guid id, Guid actorId, string currency)
    {
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("name", input.Name.Trim());
        command.Parameters.AddWithValue("description", (object?)input.Description?.Trim() ?? DBNull.Value);
        command.Parameters.AddWithValue("venue", input.Venue.Trim());
        command.Parameters.AddWithValue("scheduled_at", input.ScheduledAt.ToUniversalTime());
        command.Parameters.AddWithValue("status", input.Status);
        command.Parameters.AddWithValue("amount", input.Price);
        command.Parameters.AddWithValue("category", input.Category.Trim());
        command.Parameters.AddWithValue("capacity", input.Capacity);
        command.Parameters.AddWithValue("currency", currency);
        command.Parameters.AddWithValue("actor", actorId);
    }
}
