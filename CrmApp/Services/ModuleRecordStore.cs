using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class ModuleRecordStore(NpgsqlDataSource dataSource)
{
    public async Task<IReadOnlyList<ModuleRecord>> GetAllAsync(
        string moduleSlug, string? search = null, string? status = null, CancellationToken cancellationToken = default,
        VenueAccessScope? venueScope = null)
    {
        EnsureKnownModule(moduleSlug);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, name, description, status, venue, scheduled_at, amount, created_at
            FROM clubcrm.club_module_records
            WHERE module_slug = @module_slug
              AND (@search IS NULL OR name ILIKE '%' || @search || '%'
                   OR COALESCE(description, '') ILIKE '%' || @search || '%'
                   OR COALESCE(venue, '') ILIKE '%' || @search || '%')
              AND (@status IS NULL OR status = @status)
              AND (@venue_restricted = false OR
                   (module_slug = 'venues' AND name = ANY(@allowed_venues)) OR
                   (module_slug <> 'venues' AND venue = ANY(@allowed_venues)))
            ORDER BY created_at DESC;
            """, connection);
        command.Parameters.AddWithValue("module_slug", moduleSlug);
        command.Parameters.AddWithValue("search", NpgsqlDbType.Varchar, (object?)NormalizeFilter(search) ?? DBNull.Value);
        command.Parameters.AddWithValue("status", NpgsqlDbType.Varchar, (object?)NormalizeFilter(status) ?? DBNull.Value);
        AddVenueScopeParameters(command, venueScope);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var records = new List<ModuleRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            records.Add(ReadRecord(reader));
        }

        return records;
    }

    public async Task<long> CountAsync(string moduleSlug, CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null)
    {
        EnsureKnownModule(moduleSlug);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM clubcrm.club_module_records
            WHERE module_slug = @module_slug
              AND (@venue_restricted = false OR
                   (module_slug = 'venues' AND name = ANY(@allowed_venues)) OR
                   (module_slug <> 'venues' AND venue = ANY(@allowed_venues)));
            """, connection);
        command.Parameters.AddWithValue("module_slug", moduleSlug);
        AddVenueScopeParameters(command, venueScope);
        return (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
    }

    public async Task<ModuleRecord?> GetAsync(string moduleSlug, Guid id, CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null)
    {
        EnsureKnownModule(moduleSlug);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, name, description, status, venue, scheduled_at, amount, created_at
            FROM clubcrm.club_module_records
            WHERE module_slug = @module_slug AND id = @id
              AND (@venue_restricted = false OR
                   (module_slug = 'venues' AND name = ANY(@allowed_venues)) OR
                   (module_slug <> 'venues' AND venue = ANY(@allowed_venues)));
            """, connection);
        command.Parameters.AddWithValue("module_slug", moduleSlug);
        command.Parameters.AddWithValue("id", id);
        AddVenueScopeParameters(command, venueScope);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? ReadRecord(reader) : null;
    }

    public async Task AddAsync(string moduleSlug, ModuleRecord record, CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null)
    {
        EnsureKnownModule(moduleSlug);
        EnsureRecordWithinVenueScope(moduleSlug, record, venueScope);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        record.Id = Guid.NewGuid();
        record.CreatedAt = DateTimeOffset.UtcNow;
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.club_module_records
                (id, module_slug, name, description, status, venue, scheduled_at, amount, fields, created_at)
            VALUES (@id, @module_slug, @name, @description, @status, @venue, @scheduled_at, @amount, '{}'::jsonb, @created_at);
            """, connection);
        AddRecordParameters(command, moduleSlug, record);
        command.Parameters.AddWithValue("created_at", record.CreatedAt);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> UpdateAsync(string moduleSlug, ModuleRecord record, CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null)
    {
        EnsureKnownModule(moduleSlug);
        EnsureRecordWithinVenueScope(moduleSlug, record, venueScope);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubcrm.club_module_records
            SET name = @name, description = @description, status = @status, venue = @venue,
                scheduled_at = @scheduled_at, amount = @amount, updated_at = now()
            WHERE module_slug = @module_slug AND id = @id
              AND (@venue_restricted = false OR
                   (module_slug = 'venues' AND name = ANY(@allowed_venues)) OR
                   (module_slug <> 'venues' AND venue = ANY(@allowed_venues)));
            """, connection);
        AddRecordParameters(command, moduleSlug, record);
        AddVenueScopeParameters(command, venueScope);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<bool> DeleteAsync(string moduleSlug, Guid id, CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null)
    {
        EnsureKnownModule(moduleSlug);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            DELETE FROM clubcrm.club_module_records
            WHERE module_slug = @module_slug AND id = @id
              AND (@venue_restricted = false OR
                   (module_slug = 'venues' AND name = ANY(@allowed_venues)) OR
                   (module_slug <> 'venues' AND venue = ANY(@allowed_venues)));
            """, connection);
        command.Parameters.AddWithValue("module_slug", moduleSlug);
        command.Parameters.AddWithValue("id", id);
        AddVenueScopeParameters(command, venueScope);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private static void EnsureKnownModule(string moduleSlug)
    {
        if (ClubModuleCatalog.Find(moduleSlug) is null)
        {
            throw new ArgumentOutOfRangeException(nameof(moduleSlug), moduleSlug, "Unknown CRM module.");
        }
    }

    private static string? NormalizeFilter(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void AddVenueScopeParameters(NpgsqlCommand command, VenueAccessScope? venueScope)
    {
        command.Parameters.AddWithValue("venue_restricted", venueScope?.IsRestricted ?? false);
        command.Parameters.AddWithValue("allowed_venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            venueScope?.AllowedVenueNames.ToArray() ?? []);
    }

    private static void EnsureRecordWithinVenueScope(string moduleSlug, ModuleRecord record, VenueAccessScope? venueScope)
    {
        if (venueScope is not { IsRestricted: true })
        {
            return;
        }

        var venueName = moduleSlug == "venues" ? record.Name : record.Venue;
        if (string.IsNullOrWhiteSpace(venueName) ||
            !venueScope.AllowedVenueNames.Contains(venueName, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This account cannot create or change records for the selected venue.");
        }
    }

    private static void AddRecordParameters(NpgsqlCommand command, string moduleSlug, ModuleRecord record)
    {
        command.Parameters.AddWithValue("id", record.Id);
        command.Parameters.AddWithValue("module_slug", moduleSlug);
        command.Parameters.AddWithValue("name", record.Name.Trim());
        command.Parameters.AddWithValue("description", NpgsqlDbType.Varchar, (object?)record.Description ?? DBNull.Value);
        command.Parameters.AddWithValue("status", record.Status);
        command.Parameters.AddWithValue("venue", NpgsqlDbType.Varchar, (object?)record.Venue ?? DBNull.Value);
        command.Parameters.AddWithValue("scheduled_at", NpgsqlDbType.TimestampTz, (object?)record.ScheduledAt?.ToUniversalTime() ?? DBNull.Value);
        command.Parameters.AddWithValue("amount", NpgsqlDbType.Numeric, (object?)record.Amount ?? DBNull.Value);
    }

    private static ModuleRecord ReadRecord(NpgsqlDataReader reader) => new()
    {
        Id = reader.GetGuid(0),
        Name = reader.GetString(1),
        Description = reader.IsDBNull(2) ? null : reader.GetString(2),
        Status = reader.GetString(3),
        Venue = reader.IsDBNull(4) ? null : reader.GetString(4),
        ScheduledAt = reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
        Amount = reader.IsDBNull(6) ? null : reader.GetDecimal(6),
        CreatedAt = reader.GetFieldValue<DateTimeOffset>(7)
    };
}
