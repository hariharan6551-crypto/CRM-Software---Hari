using System.Data;
using System.Security.Cryptography;
using System.Text;
using CrmApp.Models;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public enum InitialAdminSetupResult
{
    Created,
    AlreadyConfigured,
    AdministratorRoleMissing
}

public sealed class UserStore(IConfiguration configuration, IPasswordHasher<ClubUser> passwordHasher)
{
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ClubUser>().HashPassword(new ClubUser(), Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public async Task<bool> IsInitialSetupAvailableAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT NOT EXISTS (SELECT 1 FROM clubcrm.users)", connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task<ClubUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        await FindByLoginAsync(normalizedEmail, cancellationToken);

    public async Task<ClubUser?> FindByLoginAsync(string normalizedLogin, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT u.id, u.email, u.password_hash, u.display_name, u.is_active,
                   COALESCE(array_agg(r.name ORDER BY r.name) FILTER (WHERE r.name IS NOT NULL), ARRAY[]::varchar[])
            FROM clubcrm.users AS u
            LEFT JOIN clubcrm.user_roles AS ur ON ur.user_id = u.id
            LEFT JOIN clubcrm.roles AS r ON r.id = ur.role_id AND r.is_active
            WHERE lower(btrim(u.email)) = @login
               OR (@login = 'hari' AND lower(btrim(u.email)) = 'hari@clubnex.local')
            GROUP BY u.id, u.email, u.password_hash, u.display_name, u.is_active
            LIMIT 1
            """;

        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("login", NpgsqlDbType.Varchar).Value = normalizedLogin;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new ClubUser
        {
            Id = reader.GetGuid(0),
            Email = reader.GetString(1),
            PasswordHash = reader.GetString(2),
            DisplayName = reader.GetString(3),
            IsActive = reader.GetBoolean(4),
            Roles = reader.GetFieldValue<string[]>(5)
        };
    }

    public PasswordVerificationResult VerifyPassword(ClubUser? user, string password)
    {
        if (user is null)
        {
            passwordHasher.VerifyHashedPassword(new ClubUser(), DummyPasswordHash.Value, password);
            return PasswordVerificationResult.Failed;
        }

        return passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
    }

    public async Task UpdatePasswordHashAsync(ClubUser user, string password, CancellationToken cancellationToken)
    {
        var hash = passwordHasher.HashPassword(user, password);
        const string sql = """
            UPDATE clubcrm.users
            SET password_hash = @new_hash
            WHERE id = @id AND password_hash = @old_hash AND is_active = TRUE
            """;

        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add("new_hash", NpgsqlDbType.Varchar).Value = hash;
        command.Parameters.Add("id", NpgsqlDbType.Uuid).Value = user.Id;
        command.Parameters.Add("old_hash", NpgsqlDbType.Varchar).Value = user.PasswordHash;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<InitialAdminSetupResult> CreateInitialAdministratorAsync(
        string normalizedEmail,
        string displayName,
        string password,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        await using (var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(684022, 1)", connection, transaction))
        {
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var hasUsersCommand = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM clubcrm.users)", connection, transaction))
        {
            if ((bool)(await hasUsersCommand.ExecuteScalarAsync(cancellationToken))!)
            {
                await transaction.RollbackAsync(cancellationToken);
                return InitialAdminSetupResult.AlreadyConfigured;
            }
        }

        Guid roleId;
        await using (var roleCommand = new NpgsqlCommand(
            "SELECT id FROM clubcrm.roles WHERE name = @name AND is_active", connection, transaction))
        {
            roleCommand.Parameters.Add("name", NpgsqlDbType.Varchar).Value = "Super Administrator";
            var result = await roleCommand.ExecuteScalarAsync(cancellationToken);
            if (result is not Guid foundRoleId)
            {
                await transaction.RollbackAsync(cancellationToken);
                return InitialAdminSetupResult.AdministratorRoleMissing;
            }

            roleId = foundRoleId;
        }

        var user = new ClubUser
        {
            Id = Guid.NewGuid(),
            Email = normalizedEmail,
            DisplayName = displayName.Trim(),
            IsActive = true
        };
        user.PasswordHash = passwordHasher.HashPassword(user, password);

        const string insertUserSql = """
            INSERT INTO clubcrm.users (id, email, password_hash, display_name, is_active)
            VALUES (@id, @email, @password_hash, @display_name, TRUE)
            """;
        await using (var insertUserCommand = new NpgsqlCommand(insertUserSql, connection, transaction))
        {
            insertUserCommand.Parameters.Add("id", NpgsqlDbType.Uuid).Value = user.Id;
            insertUserCommand.Parameters.Add("email", NpgsqlDbType.Varchar).Value = user.Email;
            insertUserCommand.Parameters.Add("password_hash", NpgsqlDbType.Varchar).Value = user.PasswordHash;
            insertUserCommand.Parameters.Add("display_name", NpgsqlDbType.Varchar).Value = user.DisplayName;
            await insertUserCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var insertRoleCommand = new NpgsqlCommand(
            "INSERT INTO clubcrm.user_roles (user_id, role_id) VALUES (@user_id, @role_id)", connection, transaction))
        {
            insertRoleCommand.Parameters.Add("user_id", NpgsqlDbType.Uuid).Value = user.Id;
            insertRoleCommand.Parameters.Add("role_id", NpgsqlDbType.Uuid).Value = roleId;
            await insertRoleCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return InitialAdminSetupResult.Created;
    }

    private string GetConnectionString()
    {
        var value = configuration.GetConnectionString("DefaultConnection")
            ?? configuration.GetConnectionString("ClubCrm")
            ?? configuration["Database:ConnectionString"]
            ?? configuration["DATABASE_URL"];

        if (!string.IsNullOrWhiteSpace(value))
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var databaseUri) &&
                (databaseUri.Scheme == "postgres" || databaseUri.Scheme == "postgresql"))
            {
                return CreateConnectionStringFromUri(databaseUri);
            }

            return value;
        }

        var host = configuration["Database:Host"];
        var database = configuration["Database:Name"] ?? configuration["Database:Database"];
        var username = configuration["Database:User"];
        var password = configuration["Database:Password"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(database) ||
            string.IsNullOrWhiteSpace(username) || password is null)
        {
            throw new InvalidOperationException("PostgreSQL connection configuration is missing.");
        }

        return new NpgsqlConnectionStringBuilder
        {
            Host = host,
            Port = int.TryParse(configuration["Database:Port"], out var port) ? port : 5432,
            Database = database,
            Username = username,
            Password = password,
            SslMode = Enum.TryParse<SslMode>(configuration["Database:SslMode"], true, out var sslMode)
                ? sslMode
                : SslMode.Prefer
        }.ConnectionString;
    }

    private static string CreateConnectionStringFromUri(Uri uri)
    {
        var credentials = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credentials[0]),
            Password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : string.Empty
        };

        foreach (var item in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Split('=', 2);
            if (pair.Length == 2 && pair[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase) &&
                Enum.TryParse<SslMode>(Uri.UnescapeDataString(pair[1]), true, out var sslMode))
            {
                builder.SslMode = sslMode;
            }
        }

        return builder.ConnectionString;
    }
}
