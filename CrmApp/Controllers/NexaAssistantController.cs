using System.Security.Claims;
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
            var count = await moduleRecordStore.CountAsync("bookings", cancellationToken, venueScope);
            lines.Add($"Booking records in the permitted venue scope: {count:N0}.");
        }
        if (lines.Count == 1) lines.Add("No CRM data modules are authorized for this account.");
        lines.Add("These are permission-checked PostgreSQL summaries. TEST profiles are excluded. Do not infer missing records or perform consequential actions.");
        return string.Join("\n", lines);
    }

    private Task<bool> CanViewAsync(Guid userId, string module, CancellationToken cancellationToken) =>
        accessControlStore.IsAuthorizedAsync(userId, module, "view", cancellationToken);
}
