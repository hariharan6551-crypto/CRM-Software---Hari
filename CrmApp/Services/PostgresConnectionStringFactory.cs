using System.Net;
using Npgsql;

namespace CrmApp.Services;

public static class PostgresConnectionStringFactory
{
    public static string Create(IConfiguration configuration, bool requireProductionSettings = false)
    {
        var configuredConnectionString = configuration.GetConnectionString("DefaultConnection")
            ?? configuration.GetConnectionString("ClubCrm")
            ?? configuration["Database:ConnectionString"]
            ?? configuration["DATABASE_URL"]
            ?? configuration["POSTGRES_URL"];

        var builder = string.IsNullOrWhiteSpace(configuredConnectionString)
            ? CreateFromDatabaseSettings(configuration)
            : CreateFromConfiguredConnection(configuredConnectionString);

        if (string.IsNullOrWhiteSpace(builder.Password))
        {
            throw new InvalidOperationException(
                "Configure the PostgreSQL password in DATABASE_URL or Database:Password using a secret provider.");
        }

        if (requireProductionSettings)
        {
            if (string.IsNullOrWhiteSpace(builder.Host) ||
                builder.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                IPAddress.TryParse(builder.Host, out var address) && IPAddress.IsLoopback(address))
            {
                throw new InvalidOperationException(
                    "Production requires an externally reachable PostgreSQL host in DATABASE_URL or Database:Host.");
            }

            if (!string.Equals(builder.Username, "crm_app", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Production database access must use the least-privilege crm_app role in DATABASE_URL or Database:User.");
            }

            if (builder.SslMode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull))
            {
                throw new InvalidOperationException(
                    "Production PostgreSQL connections require TLS; set sslmode=require in DATABASE_URL or configure Database:SslMode.");
            }
        }

        builder.Pooling = true;
        builder.Timeout = 10;
        builder.CommandTimeout = 30;
        return builder.ConnectionString;
    }

    private static NpgsqlConnectionStringBuilder CreateFromDatabaseSettings(IConfiguration configuration)
    {
        var password = configuration["Database:Password"];
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException(
                "Configure the PostgreSQL password in DATABASE_URL or Database:Password using a secret provider.");
        }

        if (!Enum.TryParse<SslMode>(configuration["Database:SslMode"], true, out var sslMode))
        {
            throw new InvalidOperationException(
                "Configure Database:SslMode as Require, VerifyCA, VerifyFull, Prefer, or Disable.");
        }

        return new NpgsqlConnectionStringBuilder
        {
            Host = configuration["Database:Host"] ?? "127.0.0.1",
            Port = configuration.GetValue("Database:Port", 5432),
            Database = configuration["Database:Name"] ?? configuration["Database:Database"] ?? "clubconnect_crm",
            Username = configuration["Database:User"] ?? "crm_app",
            Password = password,
            SslMode = sslMode
        };
    }

    private static NpgsqlConnectionStringBuilder CreateFromConfiguredConnection(string connectionString)
    {
        if (!Uri.TryCreate(connectionString, UriKind.Absolute, out var databaseUri) ||
            databaseUri.Scheme is not ("postgres" or "postgresql"))
        {
            return new NpgsqlConnectionStringBuilder(connectionString);
        }

        var credentials = databaseUri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = databaseUri.Host,
            Port = databaseUri.IsDefaultPort ? 5432 : databaseUri.Port,
            Database = Uri.UnescapeDataString(databaseUri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credentials[0]),
            Password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : string.Empty,
            SslMode = SslMode.Prefer
        };

        foreach (var item in databaseUri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = item.Split('=', 2);
            if (pair.Length == 2 && pair[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase))
            {
                if (!Enum.TryParse<SslMode>(Uri.UnescapeDataString(pair[1]), true, out var sslMode))
                {
                    throw new InvalidOperationException("DATABASE_URL contains an unsupported PostgreSQL sslmode value.");
                }

                builder.SslMode = sslMode;
            }
        }

        return builder;
    }
}
