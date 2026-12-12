using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class NexaAssistantController(
    AccessControlStore accessControlStore,
    DashboardStore dashboardStore,
    ModuleRecordStore moduleRecordStore) : Controller
{
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ask(AssistantQuestionModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(new { reply = "Enter a business question of up to 500 characters." });
        }

        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Forbid();
        }

        var question = model.Question.Trim().ToLowerInvariant();
        var venueScope = await accessControlStore.GetVenueScopeAsync(userId, cancellationToken);
        var reply = await AnswerAsync(question, userId, venueScope, cancellationToken);
        return Ok(new { reply });
    }

    private async Task<string> AnswerAsync(string question, Guid userId, VenueAccessScope venueScope, CancellationToken cancellationToken)
    {
        if (question.Contains("revenue", StringComparison.Ordinal) || question.Contains("payment", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "payments-finance", cancellationToken))
            {
                return "You do not have permission to view Payments & Finance data.";
            }

            var dashboard = await dashboardStore.GetAsync(false, false, true, false, false, false, cancellationToken, venueScope);
            if (dashboard.RevenueByCurrency.Count == 0)
            {
                return dashboard.CompletedPaymentsMissingCurrency > 0
                    ? "Completed transactions exist, but their currency is not recorded; no financial total is shown."
                    : "No verified records are currently available.";
            }

            return "Completed payments by recorded currency: " + string.Join("; ", dashboard.RevenueByCurrency.Select(item =>
                $"{item.CurrencyCode}: today {item.RevenueToday:N2}, month {item.RevenueThisMonth:N2}")) + ".";
        }

        if (question.Contains("expir", StringComparison.Ordinal) || question.Contains("renew", StringComparison.Ordinal) || question.Contains("membership", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "memberships", cancellationToken))
            {
                return "You do not have permission to view Memberships data.";
            }

            var dashboard = await dashboardStore.GetAsync(false, true, false, false, false, false, cancellationToken, venueScope);
            return dashboard.ActiveMembers + dashboard.ExpiringMembers + dashboard.ExpiredMembers == 0
                ? "No verified records are currently available."
                : $"Memberships: {dashboard.ActiveMembers:N0} active, {dashboard.ExpiringMembers:N0} expiring within 30 days, and {dashboard.ExpiredMembers:N0} expired.";
        }

        if (question.Contains("station", StringComparison.Ordinal) || question.Contains("machine", StringComparison.Ordinal) || question.Contains("availability", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "gaming-stations", cancellationToken))
            {
                return "You do not have permission to view Gaming Stations data.";
            }

            var dashboard = await dashboardStore.GetAsync(false, false, false, true, false, false, cancellationToken, venueScope);
            return dashboard.MachinesOnline + dashboard.MachinesInUse + dashboard.MachinesMaintenance + dashboard.MachinesOffline == 0
                ? "No verified records are currently available."
                : $"Station status from PostgreSQL: {dashboard.MachinesOnline:N0} online, {dashboard.MachinesInUse:N0} in use, {dashboard.MachinesMaintenance:N0} in maintenance, and {dashboard.MachinesOffline:N0} offline.";
        }

        if (question.Contains("event", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "tickets-events", cancellationToken))
            {
                return "You do not have permission to view Tickets & Events data.";
            }

            var dashboard = await dashboardStore.GetAsync(false, false, false, false, false, true, cancellationToken, venueScope);
            return dashboard.UpcomingEvents.Count == 0
                ? "No verified records are currently available."
                : "Upcoming events: " + string.Join("; ", dashboard.UpcomingEvents.Select(item =>
                    $"{item.Name} ({item.ScheduledAt?.ToLocalTime().ToString("dd MMM, h:mm tt") ?? "date not set"})"));
        }

        if (question.Contains("booking", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "bookings", cancellationToken))
            {
                return "You do not have permission to view Bookings data.";
            }

            var count = await moduleRecordStore.CountAsync("bookings", cancellationToken, venueScope);
            return count == 0
                ? "No verified records are currently available."
                : $"There are {count:N0} booking records in the CRM. Open Bookings to review details.";
        }

        if (question.Contains("member", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "members", cancellationToken))
            {
                return "You do not have permission to view Members data.";
            }

            var dashboard = await dashboardStore.GetAsync(true, false, false, false, false, false, cancellationToken, venueScope);
            return dashboard.TotalMembers == 0
                ? "No verified records are currently available."
                : $"The CRM currently contains {dashboard.TotalMembers:N0} member records.";
        }

        if (question.Contains("report", StringComparison.Ordinal) || question.Contains("analytic", StringComparison.Ordinal))
        {
            if (!await CanViewAsync(userId, "reports-analytics", cancellationToken))
            {
                return "You do not have permission to view Reports & Analytics.";
            }

            var canViewFinance = await CanViewAsync(userId, "payments-finance", cancellationToken);
            var canViewMembers = await CanViewAsync(userId, "members", cancellationToken);
            var canViewMemberships = await CanViewAsync(userId, "memberships", cancellationToken);
            var dashboard = await dashboardStore.GetAsync(canViewMembers, canViewMemberships,
                canViewFinance, false, false, false, cancellationToken, venueScope);
            if (dashboard.TotalMembers == 0 && dashboard.ActiveMembers == 0 && dashboard.RevenueByCurrency.Count == 0 && dashboard.CompletedPaymentsMissingCurrency == 0)
            {
                return "No verified records are currently available.";
            }

            var summary = canViewMembers ? $"{dashboard.TotalMembers:N0} members" : "member totals restricted";
            if (canViewMemberships)
            {
                summary += $", {dashboard.ExpiringMembers:N0} memberships expiring soon";
            }

            if (canViewFinance)
            {
                summary += dashboard.RevenueByCurrency.Count == 0
                    ? ", no verified payment totals with a recorded currency"
                    : ", settled revenue this month by currency: " + string.Join("; ", dashboard.RevenueByCurrency.Select(item => $"{item.CurrencyCode} {item.RevenueThisMonth:N2}"));
            }

            return $"Authorized report summary: {summary}.";
        }

        return "I can answer questions about revenue, memberships, member totals, gaming station availability, bookings, events, and reports using data your account is allowed to see. Generative AI is not configured.";
    }

    private Task<bool> CanViewAsync(Guid userId, string module, CancellationToken cancellationToken) =>
        accessControlStore.IsAuthorizedAsync(userId, module, "view", cancellationToken);
}
