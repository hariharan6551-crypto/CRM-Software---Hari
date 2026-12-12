using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class SupportTicketStore(NpgsqlDataSource dataSource)
{
    private static readonly string[] Statuses = ["Open", "In Progress", "Waiting", "Resolved", "Closed"];
    private static readonly string[] Priorities = ["Low", "Normal", "High", "Urgent"];

    public async Task<SupportTicketsPageViewModel> GetPageAsync(string? search, string? status,
        VenueAccessScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var venues = scope.IsRestricted ? scope.AllowedVenueNames.ToArray() : [];
        await using var summaryCommand = new NpgsqlCommand("""
            SELECT count(*) FILTER (WHERE ticket.status IN ('Open', 'In Progress')),
                   count(*) FILTER (WHERE ticket.priority = 'Urgent' AND ticket.status NOT IN ('Resolved', 'Closed')),
                   count(*) FILTER (WHERE ticket.status = 'Waiting'),
                   count(*) FILTER (WHERE ticket.status = 'Resolved' AND ticket.resolved_at >= current_date)
            FROM clubcrm.support_tickets AS ticket
            JOIN clubcrm.venues AS venue ON venue.id = ticket.venue_id
            WHERE (@restricted = false OR venue.name = ANY(@venues));
            """, connection);
        AddScopeParameters(summaryCommand, scope, venues);
        await using (var reader = await summaryCommand.ExecuteReaderAsync(cancellationToken))
        {
            await reader.ReadAsync(cancellationToken);
            ViewDataCounts counts = new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
            await reader.DisposeAsync();

            var tickets = await GetTicketsAsync(connection, search, status, scope, venues, cancellationToken);
            var venueOptions = await GetVenuesAsync(connection, scope, venues, cancellationToken);
            return new SupportTicketsPageViewModel
            {
                Tickets = tickets,
                Venues = venueOptions,
                Search = search,
                StatusFilter = status,
                OpenCount = counts.Open,
                UrgentCount = counts.Urgent,
                WaitingCount = counts.Waiting,
                ResolvedTodayCount = counts.ResolvedToday
            };
        }
    }

    public async Task<Guid> CreateAsync(SupportTicketInput input, Guid actorId, VenueAccessScope scope,
        CancellationToken cancellationToken)
    {
        ValidateInput(input);
        var id = Guid.NewGuid();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.support_tickets
                (id, venue_id, customer_name, customer_email, category, subject, description, priority,
                 status, created_by_user_id, updated_by_user_id)
            SELECT @id, venue.id, @customer_name, @customer_email, @category, @subject, @description,
                   @priority, 'Open', @actor_id, @actor_id
            FROM clubcrm.venues AS venue
            WHERE venue.name = @venue AND venue.is_active
              AND (@restricted = false OR venue.name = ANY(@venues));
            """, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("customer_name", input.CustomerName.Trim());
        command.Parameters.AddWithValue("customer_email", (object?)NormalizeOptional(input.CustomerEmail) ?? DBNull.Value);
        command.Parameters.AddWithValue("category", input.Category.Trim());
        command.Parameters.AddWithValue("subject", input.Subject.Trim());
        command.Parameters.AddWithValue("description", input.Description.Trim());
        command.Parameters.AddWithValue("priority", input.Priority);
        command.Parameters.AddWithValue("venue", input.Venue);
        command.Parameters.AddWithValue("actor_id", actorId);
        AddScopeParameters(command, scope, scope.IsRestricted ? scope.AllowedVenueNames.ToArray() : []);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException("Select an active venue within your assigned venue access.");
        }

        return id;
    }

    public async Task<SupportTicketDetailsViewModel?> GetDetailsAsync(Guid id, VenueAccessScope scope,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var venues = scope.IsRestricted ? scope.AllowedVenueNames.ToArray() : [];
        SupportTicketSummary ticket;
        string description;
        await using (var command = new NpgsqlCommand("""
            SELECT ticket.id, ticket.customer_name, ticket.customer_email, ticket.category, ticket.subject,
                   ticket.priority, ticket.status, venue.name, assignee.display_name, assignee.id,
                   ticket.created_at, ticket.updated_at, ticket.description
            FROM clubcrm.support_tickets AS ticket
            JOIN clubcrm.venues AS venue ON venue.id = ticket.venue_id
            LEFT JOIN clubcrm.users AS assignee ON assignee.id = ticket.assigned_to_user_id
            WHERE ticket.id = @id AND (@restricted = false OR venue.name = ANY(@venues));
            """, connection))
        {
            command.Parameters.AddWithValue("id", id);
            AddScopeParameters(command, scope, venues);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) return null;
            ticket = ReadSummary(reader);
            description = reader.GetString(12);
        }

        var comments = new List<SupportTicketComment>();
        await using (var commentsCommand = new NpgsqlCommand("""
            SELECT author.display_name, comment.body, comment.created_at
            FROM clubcrm.support_ticket_comments AS comment
            JOIN clubcrm.users AS author ON author.id = comment.author_user_id
            WHERE comment.ticket_id = @ticket_id
            ORDER BY comment.created_at, comment.id;
            """, connection))
        {
            commentsCommand.Parameters.AddWithValue("ticket_id", id);
            await using var reader = await commentsCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                comments.Add(new SupportTicketComment(reader.GetString(0), reader.GetString(1), reader.GetFieldValue<DateTimeOffset>(2)));
        }

        return new SupportTicketDetailsViewModel
        {
            Ticket = ticket,
            Description = description,
            Comments = comments,
            Staff = await GetStaffAsync(connection, ticket.Venue, cancellationToken),
            Statuses = Statuses
        };
    }

    public async Task UpdateAsync(SupportTicketUpdateInput input, Guid actorId, VenueAccessScope scope,
        CancellationToken cancellationToken)
    {
        if (!Statuses.Contains(input.Status, StringComparer.Ordinal))
            throw new InvalidOperationException("Choose a valid support status.");

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var venues = scope.IsRestricted ? scope.AllowedVenueNames.ToArray() : [];
        string oldStatus;
        Guid? oldAssignee;
        await using (var readCommand = new NpgsqlCommand("""
            SELECT ticket.status, ticket.assigned_to_user_id
            FROM clubcrm.support_tickets AS ticket
            JOIN clubcrm.venues AS venue ON venue.id = ticket.venue_id
            WHERE ticket.id = @id AND (@restricted = false OR venue.name = ANY(@venues))
            FOR UPDATE OF ticket;
            """, connection, transaction))
        {
            readCommand.Parameters.AddWithValue("id", input.Id);
            AddScopeParameters(readCommand, scope, venues);
            await using var reader = await readCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new KeyNotFoundException("Support ticket not found in your venue access.");
            oldStatus = reader.GetString(0);
            oldAssignee = reader.IsDBNull(1) ? null : reader.GetGuid(1);
        }

        if (!CanTransition(oldStatus, input.Status))
            throw new InvalidOperationException($"A ticket cannot move directly from {oldStatus} to {input.Status}.");

        if (input.AssignedToUserId is Guid assigneeId)
        {
            await using var assigneeCommand = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM clubcrm.users WHERE id = @id AND is_active);", connection, transaction);
            assigneeCommand.Parameters.AddWithValue("id", assigneeId);
            if ((bool)(await assigneeCommand.ExecuteScalarAsync(cancellationToken) ?? false) is false)
                throw new InvalidOperationException("Choose an active staff account for assignment.");
        }

        await using (var updateCommand = new NpgsqlCommand("""
            UPDATE clubcrm.support_tickets AS ticket
            SET status = @status, assigned_to_user_id = @assignee, updated_by_user_id = @actor_id,
                updated_at = now(),
                resolved_at = CASE WHEN @status = 'Resolved' THEN COALESCE(resolved_at, now()) WHEN @status = 'Open' THEN NULL ELSE resolved_at END,
                closed_at = CASE WHEN @status = 'Closed' THEN COALESCE(closed_at, now()) WHEN @status <> 'Closed' THEN NULL ELSE closed_at END
            FROM clubcrm.venues AS venue
            WHERE ticket.id = @id AND venue.id = ticket.venue_id
              AND (@restricted = false OR venue.name = ANY(@venues));
            """, connection, transaction))
        {
            updateCommand.Parameters.AddWithValue("id", input.Id);
            updateCommand.Parameters.AddWithValue("status", input.Status);
            updateCommand.Parameters.AddWithValue("assignee", (object?)input.AssignedToUserId ?? DBNull.Value);
            updateCommand.Parameters.AddWithValue("actor_id", actorId);
            AddScopeParameters(updateCommand, scope, venues);
            if (await updateCommand.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new KeyNotFoundException("Support ticket not found in your venue access.");
        }

        if (oldStatus != input.Status || oldAssignee != input.AssignedToUserId)
        {
            var changes = new List<string>();
            if (oldStatus != input.Status) changes.Add($"Status changed from {oldStatus} to {input.Status}.");
            if (oldAssignee != input.AssignedToUserId) changes.Add(input.AssignedToUserId is null ? "Assignment cleared." : "Ticket assigned to staff.");
            await InsertCommentAsync(connection, transaction, input.Id, actorId, string.Join(" ", changes), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AddCommentAsync(SupportCommentInput input, Guid actorId, VenueAccessScope scope,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var venues = scope.IsRestricted ? scope.AllowedVenueNames.ToArray() : [];
        await using (var check = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM clubcrm.support_tickets AS ticket
                JOIN clubcrm.venues AS venue ON venue.id = ticket.venue_id
                WHERE ticket.id = @id AND venue.is_active
                  AND (@restricted = false OR venue.name = ANY(@venues))
                  AND ticket.status <> 'Closed');
            """, connection, transaction))
        {
            check.Parameters.AddWithValue("id", input.TicketId);
            AddScopeParameters(check, scope, venues);
            if ((bool)(await check.ExecuteScalarAsync(cancellationToken) ?? false) is false)
                throw new InvalidOperationException("The ticket is unavailable, closed, or outside your assigned venues.");
        }

        await InsertCommentAsync(connection, transaction, input.TicketId, actorId, input.Body.Trim(), cancellationToken);
        await using (var update = new NpgsqlCommand("UPDATE clubcrm.support_tickets SET updated_at = now(), updated_by_user_id = @actor WHERE id = @id;", connection, transaction))
        {
            update.Parameters.AddWithValue("id", input.TicketId);
            update.Parameters.AddWithValue("actor", actorId);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<SupportTicketSummary>> GetTicketsAsync(NpgsqlConnection connection,
        string? search, string? status, VenueAccessScope scope, string[] venues, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT ticket.id, ticket.customer_name, ticket.customer_email, ticket.category, ticket.subject,
                   ticket.priority, ticket.status, venue.name, assignee.display_name, assignee.id,
                   ticket.created_at, ticket.updated_at
            FROM clubcrm.support_tickets AS ticket
            JOIN clubcrm.venues AS venue ON venue.id = ticket.venue_id
            LEFT JOIN clubcrm.users AS assignee ON assignee.id = ticket.assigned_to_user_id
            WHERE (@restricted = false OR venue.name = ANY(@venues))
              AND (@status = '' OR ticket.status = @status)
              AND (@search = '' OR ticket.subject ILIKE @pattern OR ticket.customer_name ILIKE @pattern OR ticket.customer_email ILIKE @pattern)
            ORDER BY CASE ticket.priority WHEN 'Urgent' THEN 1 WHEN 'High' THEN 2 WHEN 'Normal' THEN 3 ELSE 4 END,
                     ticket.updated_at DESC
            LIMIT 200;
            """, connection);
        AddScopeParameters(command, scope, venues);
        var normalizedSearch = search?.Trim() ?? string.Empty;
        command.Parameters.AddWithValue("status", status ?? string.Empty);
        command.Parameters.AddWithValue("search", normalizedSearch);
        command.Parameters.AddWithValue("pattern", $"%{EscapeLike(normalizedSearch)}%");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tickets = new List<SupportTicketSummary>();
        while (await reader.ReadAsync(cancellationToken)) tickets.Add(ReadSummary(reader));
        return tickets;
    }

    private static async Task<IReadOnlyList<string>> GetVenuesAsync(NpgsqlConnection connection, VenueAccessScope scope,
        string[] venues, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT name FROM clubcrm.venues
            WHERE is_active AND (@restricted = false OR name = ANY(@venues))
            ORDER BY name;
            """, connection);
        AddScopeParameters(command, scope, venues);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<string>();
        while (await reader.ReadAsync(cancellationToken)) result.Add(reader.GetString(0));
        return result;
    }

    private static async Task<IReadOnlyList<SupportStaffOption>> GetStaffAsync(NpgsqlConnection connection,
        string venue, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            SELECT user_record.id, user_record.display_name
            FROM clubcrm.users AS user_record
            WHERE user_record.is_active
              AND (user_record.restrict_to_assigned_venues = false OR EXISTS (
                  SELECT 1 FROM clubcrm.user_venue_access AS access
                  JOIN clubcrm.venues AS venue_record ON venue_record.id = access.venue_id
                  WHERE access.user_id = user_record.id AND access.is_active AND access.is_allowed
                    AND venue_record.name = @venue AND venue_record.is_active))
            ORDER BY user_record.display_name LIMIT 500;
            """, connection);
        command.Parameters.AddWithValue("venue", venue);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<SupportStaffOption>();
        while (await reader.ReadAsync(cancellationToken)) result.Add(new SupportStaffOption(reader.GetGuid(0), reader.GetString(1)));
        return result;
    }

    private static async Task InsertCommentAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid ticketId, Guid authorId, string body, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.support_ticket_comments (id, ticket_id, author_user_id, body)
            VALUES (@id, @ticket_id, @author_id, @body);
            """, connection, transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("ticket_id", ticketId);
        command.Parameters.AddWithValue("author_id", authorId);
        command.Parameters.AddWithValue("body", body);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static SupportTicketSummary ReadSummary(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetString(6),
        reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8),
        reader.IsDBNull(9) ? null : reader.GetGuid(9),
        reader.GetFieldValue<DateTimeOffset>(10), reader.GetFieldValue<DateTimeOffset>(11));

    private static void AddScopeParameters(NpgsqlCommand command, VenueAccessScope scope, string[] venues)
    {
        command.Parameters.AddWithValue("restricted", scope.IsRestricted);
        command.Parameters.AddWithValue("venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar, venues);
    }

    private static void ValidateInput(SupportTicketInput input)
    {
        if (!Priorities.Contains(input.Priority, StringComparer.Ordinal))
            throw new InvalidOperationException("Choose a valid ticket priority.");
        if (string.IsNullOrWhiteSpace(input.Category) || string.IsNullOrWhiteSpace(input.Venue))
            throw new InvalidOperationException("Choose a category and active venue.");
    }

    private static bool CanTransition(string current, string next) => current == next || (current, next) switch
    {
        ("Open", "In Progress" or "Waiting" or "Resolved" or "Closed") => true,
        ("In Progress", "Open" or "Waiting" or "Resolved" or "Closed") => true,
        ("Waiting", "Open" or "In Progress" or "Resolved" or "Closed") => true,
        ("Resolved", "Open" or "Closed") => true,
        ("Closed", "Open") => true,
        _ => false
    };

    private static string? NormalizeOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string EscapeLike(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);

    private sealed record ViewDataCounts(long Open, long Urgent, long Waiting, long ResolvedToday);
}
