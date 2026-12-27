using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class MembershipPackageStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<MembershipPackageListItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT p.id, p.name, p.category, p.fee, p.currency_code::text, p.duration_days,
                   p.is_active, p.is_test,
                   COALESCE(rule.member_ticket_quota, 0),
                   COALESCE(rule.e_ticket_quota, 0),
                   COALESCE(rule.loyalty_points_per_currency, 0),
                   COALESCE(rule.max_guests_per_visit, 0),
                   COALESCE(rule.max_bookings_per_day, 1)
            FROM clubcrm.membership_packages AS p
            LEFT JOIN clubcrm.membership_benefit_rules AS rule ON rule.package_id = p.id
            ORDER BY p.is_test, p.name;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var packages = new List<MembershipPackageListItem>();
        while (await reader.ReadAsync(cancellationToken))
        {
            packages.Add(ReadListItem(reader));
        }

        return packages;
    }

    public async Task<MembershipPackageInput?> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT p.id, p.name, p.category, p.fee, p.currency_code::text, p.duration_days,
                   p.is_active,
                   COALESCE(rule.member_ticket_quota, 0),
                   COALESCE(rule.e_ticket_quota, 0),
                   COALESCE(rule.loyalty_points_per_currency, 0),
                   COALESCE(rule.max_guests_per_visit, 0),
                   COALESCE(rule.max_bookings_per_day, 1)
            FROM clubcrm.membership_packages AS p
            LEFT JOIN clubcrm.membership_benefit_rules AS rule ON rule.package_id = p.id
            WHERE p.id = @id AND NOT p.is_test;
            """, connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken)) return null;
        return new MembershipPackageInput
        {
            Id = reader.GetInt32(0),
            Name = reader.GetString(1),
            Category = reader.GetString(2),
            Fee = reader.GetDecimal(3),
            CurrencyCode = reader.IsDBNull(4) ? string.Empty : reader.GetString(4).Trim(),
            DurationDays = reader.GetInt32(5),
            IsActive = reader.GetBoolean(6),
            MemberTicketQuota = reader.GetInt32(7),
            ElectronicTicketQuota = reader.GetInt32(8),
            LoyaltyPointsPerCurrency = reader.GetDecimal(9),
            MaxGuestsPerVisit = reader.GetInt32(10),
            MaxBookingsPerDay = reader.GetInt32(11)
        };
    }

    public async Task<int> CreateAsync(MembershipPackageInput input, Guid actorId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        int packageId;
        await using (var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.membership_packages
                (name, category, fee, currency_code, duration_days, is_active, is_test, created_at, updated_at)
            VALUES (@name, @category, @fee, @currency, @duration, @active, false, now(), now())
            RETURNING id;
            """, connection, transaction))
        {
            AddPackageParameters(command, input);
            packageId = (int)(await command.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("PostgreSQL did not return the new package ID."));
        }

        await SaveBenefitRuleAsync(connection, transaction, packageId, input, cancellationToken);
        await WriteAuditAsync(connection, transaction, actorId, packageId, "CREATE", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return packageId;
    }

    public async Task<bool> UpdateAsync(MembershipPackageInput input, Guid actorId, CancellationToken cancellationToken = default)
    {
        if (input.Id is null) return false;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var command = new NpgsqlCommand("""
            UPDATE clubcrm.membership_packages
            SET name = @name, category = @category, fee = @fee, currency_code = @currency,
                duration_days = @duration, is_active = @active, updated_at = now()
            WHERE id = @id AND NOT is_test;
            """, connection, transaction))
        {
            AddPackageParameters(command, input);
            command.Parameters.AddWithValue("id", input.Id.Value);
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        await SaveBenefitRuleAsync(connection, transaction, input.Id.Value, input, cancellationToken);
        await WriteAuditAsync(connection, transaction, actorId, input.Id.Value, "UPDATE", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static void AddPackageParameters(NpgsqlCommand command, MembershipPackageInput input)
    {
        command.Parameters.AddWithValue("name", input.Name.Trim());
        command.Parameters.AddWithValue("category", input.Category.Trim());
        command.Parameters.AddWithValue("fee", input.Fee);
        command.Parameters.AddWithValue("currency", NpgsqlDbType.Char, input.CurrencyCode.Trim().ToUpperInvariant());
        command.Parameters.AddWithValue("duration", input.DurationDays);
        command.Parameters.AddWithValue("active", input.IsActive);
    }

    private static async Task SaveBenefitRuleAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        int packageId, MembershipPackageInput input, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            CALL clubcrm.sp_add_membership_benefit_rule(
                @package_id, @tickets, @etickets, @points, @guests, @bookings);
            """, connection, transaction);
        command.Parameters.AddWithValue("package_id", packageId);
        command.Parameters.AddWithValue("tickets", input.MemberTicketQuota);
        command.Parameters.AddWithValue("etickets", input.ElectronicTicketQuota);
        command.Parameters.AddWithValue("points", input.LoyaltyPointsPerCurrency);
        command.Parameters.AddWithValue("guests", input.MaxGuestsPerVisit);
        command.Parameters.AddWithValue("bookings", input.MaxBookingsPerDay);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task WriteAuditAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid actorId, int packageId, string operation, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.audit_logs (table_name, record_id, operation, data)
            VALUES ('membership_packages', NULL, @operation,
                    jsonb_build_object('actor_user_id', @actor, 'package_id', @package_id));
            """, connection, transaction);
        command.Parameters.AddWithValue("operation", operation);
        command.Parameters.AddWithValue("actor", actorId);
        command.Parameters.AddWithValue("package_id", packageId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static MembershipPackageListItem ReadListItem(NpgsqlDataReader reader) =>
        new(reader.GetInt32(0), reader.GetString(1), reader.GetString(2), reader.GetDecimal(3),
            reader.IsDBNull(4) ? null : reader.GetString(4).Trim(), reader.GetInt32(5),
            reader.GetBoolean(6), reader.GetBoolean(7), reader.GetInt32(8), reader.GetInt32(9),
            reader.GetDecimal(10), reader.GetInt32(11), reader.GetInt32(12));
}
