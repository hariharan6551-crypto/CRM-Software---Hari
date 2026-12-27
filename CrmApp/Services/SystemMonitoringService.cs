using System.Diagnostics;
using Npgsql;

namespace CrmApp.Services;

public sealed record SystemCheck(string Name, string Status, string Detail, long? DurationMs);
public sealed record SystemMonitoringSnapshot(
    DateTimeOffset CheckedAt,
    string OverallStatus,
    string Environment,
    string RuntimeVersion,
    string MachineName,
    TimeSpan Uptime,
    long WorkingSetBytes,
    IReadOnlyList<SystemCheck> Checks);

public sealed class SystemMonitoringService(NpgsqlDataSource dataSource, IWebHostEnvironment environment)
{
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.UtcNow;
    private static readonly Process CurrentProcess = Process.GetCurrentProcess();

    public async Task<SystemMonitoringSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var checks = new List<SystemCheck>();
        var databaseTimer = Stopwatch.StartNew();
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT 1, EXISTS (SELECT 1 FROM information_schema.schemata WHERE schema_name = 'clubcrm')", connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            var schemaReady = reader.GetBoolean(1);
            databaseTimer.Stop();
            checks.Add(new SystemCheck("PostgreSQL connection", schemaReady ? "Healthy" : "Degraded",
                schemaReady ? "Database connection successful; CLUBNEX schema is present." : "Connected, but the clubcrm schema is missing.",
                databaseTimer.ElapsedMilliseconds));
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            databaseTimer.Stop();
            checks.Add(new SystemCheck("PostgreSQL connection", "Down",
                "Database connection failed. Check the configured Neon connection and database availability.",
                databaseTimer.ElapsedMilliseconds));
        }

        checks.Add(new SystemCheck("Application process", "Healthy",
            $"Process is running (PID {Environment.ProcessId}).", null));
        checks.Add(new SystemCheck("Runtime", "Healthy",
            $".NET {Environment.Version}; {System.Runtime.InteropServices.RuntimeInformation.OSDescription}", null));

        CurrentProcess.Refresh();
        var overall = checks.Any(check => check.Status == "Down") ? "Down" :
            checks.Any(check => check.Status == "Degraded") ? "Degraded" : "Healthy";

        return new SystemMonitoringSnapshot(DateTimeOffset.UtcNow, overall, environment.EnvironmentName,
            Environment.Version.ToString(), Environment.MachineName, DateTimeOffset.UtcNow - StartedAt,
            CurrentProcess.WorkingSet64, checks);
    }
}
