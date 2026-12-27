using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

[Route("sync")]
public sealed class SyncController(NpgsqlDataSource dataSource) : Controller
{
    [HttpGet("version")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Version(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT COALESCE(MAX(id), 0)::bigint FROM clubcrm.change_feed;",
            connection);
        var version = (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
        Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        return Ok(new { version, serverTimeUtc = DateTimeOffset.UtcNow });
    }
}
