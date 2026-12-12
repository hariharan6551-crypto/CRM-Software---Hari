using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class SupportController(SupportTicketStore store, AccessControlStore accessControlStore) : Controller
{
    private static readonly string[] Categories = ["General", "Membership", "Access", "Booking", "Event", "Gaming", "Payment", "Feedback"];
    private static readonly string[] Priorities = ["Low", "Normal", "High", "Urgent"];

    public async Task<IActionResult> Index(string? search, string? status, CancellationToken cancellationToken)
    {
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        ViewBag.Categories = Categories;
        ViewBag.Priorities = Priorities;
        return View(await store.GetPageAsync(search, status, await GetVenueScopeAsync(cancellationToken), cancellationToken));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SupportTicketInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Enter a valid customer, issue description, priority, and venue.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            var id = await store.CreateAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Support case created and recorded in the venue case history.";
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await store.GetDetailsAsync(id, await GetVenueScopeAsync(cancellationToken), cancellationToken);
        if (ticket is null) return NotFound();
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        return View(ticket);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Update(SupportTicketUpdateInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Select a valid status and staff assignment.";
            return RedirectToAction(nameof(Details), new { id = input.Id });
        }

        try
        {
            await store.UpdateAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Case status and assignment updated.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        return RedirectToAction(nameof(Details), new { id = input.Id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> AddComment(SupportCommentInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Enter a case note (up to 3,000 characters).";
            return RedirectToAction(nameof(Details), new { id = input.TicketId });
        }

        try
        {
            await store.AddCommentAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Internal case note added.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }
        return RedirectToAction(nameof(Details), new { id = input.TicketId });
    }

    private Guid GetActorId()
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(actorId, out var id) ? id : throw new InvalidOperationException("The authenticated staff identity is missing.");
    }

    private Task<VenueAccessScope> GetVenueScopeAsync(CancellationToken cancellationToken) =>
        accessControlStore.GetVenueScopeAsync(GetActorId(), cancellationToken);
}
