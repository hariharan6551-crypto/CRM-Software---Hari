using System.Security.Claims;
using Npgsql;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class NexaAssistantController(
    AccessControlStore accessControlStore,
    DashboardStore dashboardStore,
    ModuleRecordStore moduleRecordStore,
    NexoConversationStore conversationStore,
    NexoAiService nexoAiService,
    NpgsqlDataSource dataSource,
    ILogger<NexaAssistantController> logger) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ask(AssistantQuestionModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(new { reply = "Enter a business question of up to 500 characters." });
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();

        try
        {
            var conversationId = await conversationStore.GetOrCreateAsync(model.ConversationId, userId, model.Question, cancellationToken);
            var history = await conversationStore.GetHistoryAsync(conversationId, userId, cancellationToken);
            await conversationStore.AddMessageAsync(conversationId, userId, "user", model.Question.Trim(), cancellationToken);

            var venueScope = await accessControlStore.GetVenueScopeAsync(userId, cancellationToken);
            var context = await BuildAuthorizedContextAsync(userId, venueScope, cancellationToken);
            var question = model.Question.Trim();
            var normalizedQuestion = question.Trim().TrimEnd('!', '.', '?', ',').ToLowerInvariant();
            var isGreeting = normalizedQuestion is "hi" or "hello" or "hey" or "good morning" or "good afternoon" or "good evening";
            var aiReply = isGreeting
                ? "Hi! How can I help you?"
                : await nexoAiService.GenerateReplyAsync(history, question, context, cancellationToken);
            var reply = aiReply ?? "I can read your authorized CLUBNEX database, but the AI text provider is not configured. Here is the latest verified database summary:\n" + context;
            await conversationStore.AddMessageAsync(conversationId, userId, "assistant", reply, cancellationToken);
            return Ok(new { reply, conversationId, aiEnabled = aiReply is not null });
        }
        catch (UnauthorizedAccessException) { return Forbid(); }
        catch (Exception exception)
        {
            logger.LogError(exception, "NEXO AI request failed for user {UserId}.", userId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { reply = "NEXO AI is temporarily unavailable because a CRM or AI service request failed. Please retry shortly." });
        }
    }

    private async Task<string> BuildAuthorizedContextAsync(Guid userId, VenueAccessScope venueScope, CancellationToken cancellationToken)
    {
        var members = await CanViewAsync(userId, "members", cancellationToken);
        var memberships = await CanViewAsync(userId, "memberships", cancellationToken);
        var finance = await CanViewAsync(userId, "payments-finance", cancellationToken);
        var gaming = await CanViewAsync(userId, "gaming-stations", cancellationToken);
        var events = await CanViewAsync(userId, "tickets-events", cancellationToken);
        var bookings = await CanViewAsync(userId, "bookings", cancellationToken);
        var lines = new List<string> { $"Snapshot time UTC: {DateTimeOffset.UtcNow:O}" };

        if (members || memberships || finance || gaming || events)
        {
            var d = await dashboardStore.GetAsync(members, memberships, finance, gaming, false, events, cancellationToken, venueScope);
            if (members) lines.Add($"LIVE members: {d.TotalMembers:N0}.");
            if (members && !venueScope.IsRestricted)
                lines.Add($"TEST gamers: {d.TestMembers:N0} synthetic profiles (kept separate from LIVE members).");
            if (memberships) lines.Add($"Memberships: {d.ActiveMembers:N0} active; {d.ExpiringMembers:N0} expiring within 30 days; {d.ExpiredMembers:N0} expired.");
            if (finance)
                lines.Add(d.RevenueByCurrency.Count == 0
                    ? (d.CompletedPaymentsMissingCurrency > 0 ? "Completed payments exist without complete currency data; do not calculate a combined total." : "No verified completed payment totals are available.")
                    : "Verified completed revenue by currency: " + string.Join("; ", d.RevenueByCurrency.Select(x => $"{x.CurrencyCode}: today {x.RevenueToday:N2}, month {x.RevenueThisMonth:N2}.")));
            if (gaming) lines.Add($"Gaming stations: {d.MachinesOnline:N0} online; {d.MachinesInUse:N0} in use; {d.MachinesMaintenance:N0} maintenance; {d.MachinesOffline:N0} offline.");
            if (events) lines.Add(d.UpcomingEvents.Count == 0 ? "No upcoming events are recorded." : "Upcoming events: " + string.Join("; ", d.UpcomingEvents.Select(x => $"{x.Name} at {x.ScheduledAt?.ToString("O") ?? "date not set"}.")));
        }
        if (bookings)
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand("""
                SELECT count(*)
                FROM clubcrm.bookings b
                JOIN clubcrm.gaming_machines station ON station.id = b.machine_id
                JOIN clubcrm.members member ON member.id = b.member_id
                WHERE member.record_status = 'LIVE'
                  AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues));
                """, connection);
            command.Parameters.AddWithValue("venue_restricted", venueScope.IsRestricted);
            command.Parameters.AddWithValue("allowed_venues", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Varchar,
                venueScope.AllowedVenueNames.ToArray());
            var count = (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
            lines.Add($"LIVE bookings in the permitted venue scope: {count:N0}.");
        }

        if (!venueScope.IsRestricted)
        {
            var canViewDraws = await CanViewAsync(userId, "draws", cancellationToken);
            var canViewRewards = await CanViewAsync(userId, "rewards", cancellationToken);
            var canViewCampaigns = await CanViewAsync(userId, "campaigns", cancellationToken);
            var canViewSupport = await CanViewAsync(userId, "customer-support", cancellationToken);
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            await using var command = new NpgsqlCommand("""
                SELECT
                  CASE WHEN @memberships THEN (SELECT count(*) FROM clubcrm.memberships x JOIN clubcrm.members m ON m.id=x.member_id WHERE m.record_status='TEST') ELSE 0 END,
                  CASE WHEN @finance THEN (SELECT count(*) FROM clubcrm.payment_transactions WHERE metadata->>'classification'='TEST') ELSE 0 END,
                  CASE WHEN @gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines WHERE machine_number LIKE 'TEST-%') ELSE 0 END,
                  CASE WHEN @gaming THEN (SELECT count(*) FROM clubcrm.gaming_activities a JOIN clubcrm.bookings b ON b.id=a.booking_id WHERE b.idempotency_key LIKE 'TEST-BOOK-IDEM-%') ELSE 0 END,
                  CASE WHEN @events THEN (SELECT count(*) FROM clubcrm.tickets WHERE ticket_number LIKE 'TEST-TKT-%') ELSE 0 END,
                  CASE WHEN @rewards THEN (SELECT count(*) FROM clubcrm.rewards WHERE is_test) ELSE 0 END,
                  CASE WHEN @campaigns THEN (SELECT count(*) FROM clubcrm.campaigns WHERE name LIKE 'TEST Campaign %') ELSE 0 END,
                  CASE WHEN @support THEN (SELECT count(*) FROM clubcrm.support_tickets WHERE subject LIKE '[TEST]%') ELSE 0 END,
                  CASE WHEN @draws THEN (SELECT count(*) FROM clubcrm.draws WHERE name LIKE 'TEST Draw %') ELSE 0 END,
                  CASE WHEN @draws THEN (SELECT count(*) FROM clubcrm.draw_entries WHERE ticket_number LIKE 'TEST-ENTRY-%') ELSE 0 END;
                """, connection);
            command.Parameters.AddWithValue("memberships", memberships);
            command.Parameters.AddWithValue("finance", finance);
            command.Parameters.AddWithValue("gaming", gaming);
            command.Parameters.AddWithValue("events", events);
            command.Parameters.AddWithValue("rewards", canViewRewards);
            command.Parameters.AddWithValue("campaigns", canViewCampaigns);
            command.Parameters.AddWithValue("support", canViewSupport);
            command.Parameters.AddWithValue("draws", canViewDraws);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                if (memberships) lines.Add($"TEST memberships: {reader.GetInt64(0):N0}.");
                if (finance) lines.Add($"TEST simulated payment records: {reader.GetInt64(1):N0}; not real revenue.");
                if (gaming) lines.Add($"TEST gaming stations: {reader.GetInt64(2):N0}; TEST gaming sessions: {reader.GetInt64(3):N0}.");
                if (events) lines.Add($"TEST event tickets: {reader.GetInt64(4):N0}.");
                if (canViewRewards) lines.Add($"TEST rewards: {reader.GetInt64(5):N0}.");
                if (canViewCampaigns) lines.Add($"TEST campaigns: {reader.GetInt64(6):N0}; no customer messages sent.");
                if (canViewSupport) lines.Add($"TEST support cases: {reader.GetInt64(7):N0}.");
                if (canViewDraws) lines.Add($"TEST draws: {reader.GetInt64(8):N0}; TEST entries: {reader.GetInt64(9):N0}; no winners selected.");
            }
        }
        if (lines.Count == 1) lines.Add("No CRM data modules are authorized for this account.");
        lines.Add("These are permission-checked PostgreSQL summaries. TEST profiles are excluded. Do not infer missing records or perform consequential actions.");
        return string.Join("\n", lines);
    }

    private Task<bool> CanViewAsync(Guid userId, string module, CancellationToken cancellationToken) =>
        accessControlStore.IsAuthorizedAsync(userId, module, "view", cancellationToken);
}
