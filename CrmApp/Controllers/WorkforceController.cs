using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class WorkforceController(WorkforceStore store, AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        return View(await store.GetPageAsync(GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckIn(Guid venueId, CancellationToken cancellationToken)
    {
        try
        {
            await store.CheckInAsync(venueId, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Your attendance check-in has been recorded.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckOut(CancellationToken cancellationToken)
    {
        try { await store.CheckOutAsync(GetActorId(), cancellationToken); TempData["Success"] = "Your attendance check-out has been recorded."; }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateShift(WorkforceShiftInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Complete all required shift details.";
        else
        {
            try { await store.CreateShiftAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken); TempData["Success"] = "Staff shift scheduled."; }
            catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateTask(WorkforceTaskInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Complete all required task details.";
        else
        {
            try { await store.CreateTaskAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken); TempData["Success"] = "Staff task assigned."; }
            catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateTask(WorkforceTaskStatusInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) TempData["Error"] = "Choose a valid task status.";
        else
        {
            try { await store.UpdateTaskStatusAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken); TempData["Success"] = "Task status updated."; }
            catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        }
        return RedirectToAction(nameof(Index));
    }

    private Guid GetActorId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var id) ? id : throw new InvalidOperationException("Authenticated staff identity is missing.");
    }

    private Task<VenueAccessScope> GetVenueScopeAsync(CancellationToken cancellationToken) =>
        accessControlStore.GetVenueScopeAsync(GetActorId(), cancellationToken);
}
