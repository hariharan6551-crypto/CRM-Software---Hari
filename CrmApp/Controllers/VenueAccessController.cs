using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class VenueAccessController(VenueAccessStore store, AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var scope = await GetVenueScopeAsync(cancellationToken);
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        var actorId = GetActorId();
        var permissionChecks = await Task.WhenAll(
            accessControlStore.IsAuthorizedAsync(actorId, "venues", "create", cancellationToken),
            accessControlStore.IsAuthorizedAsync(actorId, "venues", "edit", cancellationToken),
            accessControlStore.IsAuthorizedAsync(actorId, "venues", "manage", cancellationToken));
        var model = await store.GetPageAsync(scope, permissionChecks[2], cancellationToken);
        return View(new VenueAccessPageViewModel
        {
            Venues = model.Venues,
            ActiveEntries = model.ActiveEntries,
            AccessTypes = model.AccessTypes,
            CanCreateEntries = permissionChecks[0],
            CanRecordExits = permissionChecks[1],
            CanManageCapacity = permissionChecks[2]
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckIn(VenueEntryInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Enter a valid venue and admission details.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await store.CheckInAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = $"{input.AccessType} admission recorded. Check occupancy and issue the appropriate venue pass.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            TempData["Error"] = "This member already has an active entry at the selected venue.";
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckOut(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await store.CheckOutAsync(id, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Exit recorded and live occupancy updated.";
        }
        catch (KeyNotFoundException exception)
        {
            TempData["Error"] = exception.Message;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetCapacity(VenueCapacityInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Enter a positive capacity up to 100,000.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await store.SetCapacityAsync(input, await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = $"Capacity for {input.Venue} saved.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }
        catch (KeyNotFoundException exception)
        {
            TempData["Error"] = exception.Message;
        }
        return RedirectToAction(nameof(Index));
    }

    private Guid GetActorId()
    {
        var actorId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(actorId, out var userId)
            ? userId
            : throw new InvalidOperationException("The authenticated staff identity is missing.");
    }

    private Task<VenueAccessScope> GetVenueScopeAsync(CancellationToken cancellationToken) =>
        accessControlStore.GetVenueScopeAsync(GetActorId(), cancellationToken);
}
