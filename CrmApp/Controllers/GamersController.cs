using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class GamersController(GamerStore gamerStore) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? city, string? tier,
        DateTime? renewalBefore, int page = 1, int pageSize = 25, CancellationToken cancellationToken = default)
    {
        var gamers = await gamerStore.GetPageAsync(search, city, tier, renewalBefore, page, pageSize, cancellationToken);
        return View(gamers);
    }

    [HttpGet]
    public async Task<IActionResult> Details(long id, CancellationToken cancellationToken)
    {
        var gamer = await gamerStore.GetAsync(id, cancellationToken);
        return gamer is null ? NotFound() : View(gamer);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Renew(GamerRenewalModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Enter a valid renewal date and approval identifier.";
        else
        {
            try
            {
                if (!await gamerStore.RenewAsync(model.GamerId, model.RenewalDate, model, cancellationToken))
                    return NotFound();
                TempData["Success"] = "TEST gamer renewal updated.";
            }
            catch (InvalidOperationException exception) { TempData["Error"] = exception.Message; }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
            { TempData["Error"] = "That mutation idempotency key was already used."; }
        }
        return RedirectToAction(nameof(Details), new { id = model.GamerId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdatePreferences(GamerPreferencesModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Enter a valid approval identifier.";
        else
        {
            try
            {
                if (!await gamerStore.UpdatePreferencesAsync(model.GamerId, model.EnableSms, model.EnableEmail,
                    model.EnableSendPush, model.EnableDoorAccess, model, cancellationToken)) return NotFound();
                TempData["Success"] = "TEST gamer notification and door-access preferences updated.";
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
            { TempData["Error"] = "That mutation idempotency key was already used."; }
        }
        return RedirectToAction(nameof(Details), new { id = model.GamerId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdjustPoints(GamerPointsModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Enter a valid points change and approval identifier.";
        else
        {
            try
            {
                if (!await gamerStore.AdjustPointsAsync(model.GamerId, model.PointsChange, model, cancellationToken))
                    return NotFound();
                TempData["Success"] = "TEST gamer loyalty points updated and tier recalculated.";
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
            { TempData["Error"] = "That mutation idempotency key was already used."; }
        }
        return RedirectToAction(nameof(Details), new { id = model.GamerId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdjustTickets(GamerTicketsModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Enter valid ticket changes and an approval identifier.";
        else
        {
            try
            {
                if (!await gamerStore.AdjustTicketsAsync(model.GamerId, model.TicketChange, model.ETicketChange, model, cancellationToken))
                    return NotFound();
                TempData["Success"] = "TEST gamer ticket balances updated.";
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
            { TempData["Error"] = "That mutation idempotency key was already used."; }
        }
        return RedirectToAction(nameof(Details), new { id = model.GamerId });
    }
}
