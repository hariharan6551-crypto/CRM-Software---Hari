using System.Text.Json;
using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class GamerStore(NpgsqlDataSource dataSource)
{
    public async Task<GamerPage> GetPageAsync(string? search, string? city, string? tier,
        DateTime? renewalBefore, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 100);
        var offset = (page - 1) * pageSize;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        await using (var countCommand = new NpgsqlCommand("""
            SELECT count(*) FROM clubnex.gamers
            WHERE record_status = 'TEST'
              AND (@search IS NULL OR gamer_name ILIKE '%' || @search || '%' OR member_code ILIKE '%' || @search || '%' OR gamer_pass_card ILIKE '%' || @search || '%')
              AND (@city IS NULL OR location_of_gamer = @city)
              AND (@tier IS NULL OR gaming_tier_level = @tier)
              AND (@renewal_before IS NULL OR renewal_date <= @renewal_before::date);
            """, connection))
        {
            AddFilters(countCommand, search, city, tier, renewalBefore);
            await using var countReader = await countCommand.ExecuteReaderAsync(cancellationToken);
            await countReader.ReadAsync(cancellationToken);
            var totalCount = countReader.GetInt64(0);
            await countReader.DisposeAsync();

            await using var listCommand = new NpgsqlCommand("""
                SELECT gamer_id, gamer_name, member_code, email, phone, pincode, location_of_gamer,
                       gamer_pass_card, card_created_date, renewal_date, gaming_tier_level,
                       total_point, total_tickets, total_etickets, total_winning_from_draw,
                       enable_sms, enable_email, enable_send_push, enable_door_access,
                       approved_by_whom, birthday_month, next_tier_level, package_id, record_status
                FROM clubnex.gamers
                WHERE record_status = 'TEST'
                  AND (@search IS NULL OR gamer_name ILIKE '%' || @search || '%' OR member_code ILIKE '%' || @search || '%' OR gamer_pass_card ILIKE '%' || @search || '%')
                  AND (@city IS NULL OR location_of_gamer = @city)
                  AND (@tier IS NULL OR gaming_tier_level = @tier)
                  AND (@renewal_before IS NULL OR renewal_date <= @renewal_before::date)
                ORDER BY gamer_name, gamer_id
                LIMIT @page_size OFFSET @offset;
                """, connection);
            AddFilters(listCommand, search, city, tier, renewalBefore);
            listCommand.Parameters.AddWithValue("page_size", pageSize);
            listCommand.Parameters.AddWithValue("offset", offset);
            await using var reader = await listCommand.ExecuteReaderAsync(cancellationToken);
            var items = new List<GamerRecord>();
            while (await reader.ReadAsync(cancellationToken)) items.Add(ReadGamer(reader));

            await reader.DisposeAsync();
            await using var cityCommand = new NpgsqlCommand(
                "SELECT DISTINCT location_of_gamer FROM clubnex.gamers WHERE record_status='TEST' ORDER BY location_of_gamer", connection);
            await using var cityReader = await cityCommand.ExecuteReaderAsync(cancellationToken);
            var cities = new List<string>();
            while (await cityReader.ReadAsync(cancellationToken)) cities.Add(cityReader.GetString(0));

            return new GamerPage
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                Search = search,
                City = city,
                Tier = tier,
                RenewalBefore = renewalBefore,
                Cities = cities
            };
        }
    }

    public async Task<GamerRecord?> GetAsync(long gamerId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT gamer_id, gamer_name, member_code, email, phone, pincode, location_of_gamer,
                   gamer_pass_card, card_created_date, renewal_date, gaming_tier_level,
                   total_point, total_tickets, total_etickets, total_winning_from_draw,
                   enable_sms, enable_email, enable_send_push, enable_door_access,
                   approved_by_whom, birthday_month, next_tier_level, package_id, record_status
            FROM clubnex.gamers WHERE gamer_id = @gamer_id AND record_status = 'TEST';
            """, connection);
        command.Parameters.AddWithValue("gamer_id", gamerId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadGamer(reader) : null;
    }

    public async Task<bool> RenewAsync(long gamerId, DateTime renewalDate, GamerMutationModel model, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var existingCommand = new NpgsqlCommand(
            "SELECT card_created_date, renewal_date FROM clubnex.gamers WHERE gamer_id=@gamer_id AND record_status='TEST'", connection, transaction);
        existingCommand.Parameters.AddWithValue("gamer_id", gamerId);
        await using var reader = await existingCommand.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return false;
        var cardDate = reader.GetFieldValue<DateTime>(0);
        var oldRenewal = reader.GetFieldValue<DateTime>(1);
        await reader.DisposeAsync();
        if (renewalDate.Date <= cardDate) throw new InvalidOperationException("Renewal date must be after card creation date.");

        await using var update = new NpgsqlCommand("""
            UPDATE clubnex.gamers SET renewal_date=@renewal_date, approved_by_whom=@approved_by, updated_at=now()
            WHERE gamer_id=@gamer_id AND record_status='TEST';
            """, connection, transaction);
        update.Parameters.AddWithValue("gamer_id", gamerId);
        update.Parameters.AddWithValue("renewal_date", NpgsqlDbType.Date, renewalDate.Date);
        update.Parameters.AddWithValue("approved_by", model.ApprovedBy.Trim());
        await update.ExecuteNonQueryAsync(cancellationToken);
        await WriteMutationAsync(connection, transaction, gamerId, "Renewal",
            JsonSerializer.Serialize(new { renewal_date = oldRenewal }),
            JsonSerializer.Serialize(new { renewal_date = renewalDate.Date }), model, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> AdjustPointsAsync(long gamerId, int change, GamerMutationModel model, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubnex.gamers
            SET total_point=GREATEST(0, total_point + @change),
                gaming_tier_level=(SELECT gaming_tier_level FROM clubnex.gaming_tier_rules
                    WHERE is_active AND minimum_points <= GREATEST(0, clubnex.gamers.total_point + @change)
                    ORDER BY minimum_points DESC LIMIT 1),
                next_tier_level=(SELECT next_tier_level FROM clubnex.gaming_tier_rules
                    WHERE is_active AND minimum_points <= GREATEST(0, clubnex.gamers.total_point + @change)
                    ORDER BY minimum_points DESC LIMIT 1),
                approved_by_whom=@approved_by, updated_at=now()
            WHERE gamer_id=@gamer_id AND record_status='TEST'
            RETURNING total_point, gaming_tier_level, next_tier_level;
            """, connection, transaction);
        command.Parameters.AddWithValue("gamer_id", gamerId);
        command.Parameters.AddWithValue("change", change);
        command.Parameters.AddWithValue("approved_by", model.ApprovedBy.Trim());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return false;
        var oldJson = JsonSerializer.Serialize(new { points_change = change });
        var newJson = JsonSerializer.Serialize(new { total_point = reader.GetInt32(0), gaming_tier_level = reader.GetString(1), next_tier_level = reader.GetString(2) });
        await reader.DisposeAsync();
        await WriteMutationAsync(connection, transaction, gamerId, "Points", oldJson, newJson, model, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> AdjustTicketsAsync(long gamerId, int ticketChange, int eTicketChange, GamerMutationModel model, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubnex.gamers
            SET total_tickets=GREATEST(0, total_tickets + @tickets),
                total_etickets=GREATEST(0, total_etickets + @e_tickets),
                approved_by_whom=@approved_by, updated_at=now()
            WHERE gamer_id=@gamer_id AND record_status='TEST'
            RETURNING total_tickets, total_etickets;
            """, connection, transaction);
        command.Parameters.AddWithValue("gamer_id", gamerId);
        command.Parameters.AddWithValue("tickets", ticketChange);
        command.Parameters.AddWithValue("e_tickets", eTicketChange);
        command.Parameters.AddWithValue("approved_by", model.ApprovedBy.Trim());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return false;
        var newJson = JsonSerializer.Serialize(new { total_tickets = reader.GetInt32(0), total_etickets = reader.GetInt32(1) });
        await reader.DisposeAsync();
        await WriteMutationAsync(connection, transaction, gamerId, "Tickets",
            JsonSerializer.Serialize(new { ticket_change = ticketChange, e_ticket_change = eTicketChange }), newJson, model, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> UpdatePreferencesAsync(long gamerId, bool sms, bool email, bool push, bool door,
        GamerMutationModel model, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubnex.gamers
            SET enable_sms=@sms, enable_email=@email, enable_send_push=@push,
                enable_door_access=@door, approved_by_whom=@approved_by, updated_at=now()
            WHERE gamer_id=@gamer_id AND record_status='TEST'
            RETURNING enable_sms, enable_email, enable_send_push, enable_door_access;
            """, connection, transaction);
        command.Parameters.AddWithValue("gamer_id", gamerId);
        command.Parameters.AddWithValue("sms", sms);
        command.Parameters.AddWithValue("email", email);
        command.Parameters.AddWithValue("push", push);
        command.Parameters.AddWithValue("door", door);
        command.Parameters.AddWithValue("approved_by", model.ApprovedBy.Trim());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return false;
        var newValue = JsonSerializer.Serialize(new
        {
            enable_sms = reader.GetBoolean(0), enable_email = reader.GetBoolean(1),
            enable_send_push = reader.GetBoolean(2), enable_door_access = reader.GetBoolean(3)
        });
        await reader.DisposeAsync();
        await WriteMutationAsync(connection, transaction, gamerId, "Preferences", "{}", newValue, model, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static void AddFilters(NpgsqlCommand command, string? search, string? city, string? tier, DateTime? renewalBefore)
    {
        command.Parameters.AddWithValue("search", NpgsqlDbType.Varchar, (object?)Normalize(search) ?? DBNull.Value);
        command.Parameters.AddWithValue("city", NpgsqlDbType.Varchar, (object?)Normalize(city) ?? DBNull.Value);
        command.Parameters.AddWithValue("tier", NpgsqlDbType.Varchar, (object?)Normalize(tier) ?? DBNull.Value);
        command.Parameters.AddWithValue("renewal_before", NpgsqlDbType.Timestamp, (object?)renewalBefore?.Date ?? DBNull.Value);
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static async Task WriteMutationAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        long gamerId, string operation, string oldValue, string newValue, GamerMutationModel model,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubnex.gamer_mutations
                (gamer_id, operation, old_value, new_value, approved_by, idempotency_key)
            VALUES (@gamer_id, @operation, @old_value::jsonb, @new_value::jsonb, @approved_by, @idempotency_key);
            """, connection, transaction);
        command.Parameters.AddWithValue("gamer_id", gamerId);
        command.Parameters.AddWithValue("operation", operation);
        command.Parameters.AddWithValue("old_value", oldValue);
        command.Parameters.AddWithValue("new_value", newValue);
        command.Parameters.AddWithValue("approved_by", model.ApprovedBy.Trim());
        command.Parameters.AddWithValue("idempotency_key", model.IdempotencyKey.Trim());
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static GamerRecord ReadGamer(NpgsqlDataReader reader) => new()
    {
        GamerId = reader.GetInt64(0), GamerName = reader.GetString(1), MemberCode = reader.GetString(2),
        Email = reader.IsDBNull(3) ? null : reader.GetString(3), Phone = reader.IsDBNull(4) ? null : reader.GetString(4),
        Pincode = reader.GetString(5), LocationOfGamer = reader.GetString(6), GamerPassCard = reader.GetString(7),
        CardCreatedDate = reader.GetFieldValue<DateTime>(8), RenewalDate = reader.GetFieldValue<DateTime>(9),
        GamingTierLevel = reader.GetString(10), TotalPoint = reader.GetInt32(11), TotalTickets = reader.GetInt32(12),
        TotalETickets = reader.GetInt32(13), TotalWinningFromDraw = reader.GetDecimal(14),
        EnableSms = reader.GetBoolean(15), EnableEmail = reader.GetBoolean(16), EnableSendPush = reader.GetBoolean(17),
        EnableDoorAccess = reader.GetBoolean(18), ApprovedByWhom = reader.GetString(19),
        BirthdayMonth = reader.GetFieldValue<DateTime>(20), NextTierLevel = reader.GetString(21),
        PackageId = reader.GetInt32(22), RecordStatus = reader.GetString(23)
    };
}
