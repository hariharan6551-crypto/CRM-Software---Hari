using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using QRCoder;

namespace CrmApp.Controllers;

public sealed class EventsController(EventTicketStore store, AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var scope = await GetVenueScopeAsync(cancellationToken);
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        return View(await store.GetEventsAsync(scope, cancellationToken));
    }

    public IActionResult Create() => View(new ClubEventInput());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ClubEventInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return View(input);
        try
        {
            var id = await store.SaveEventAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Event created. Publish it when registration should open.";
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
        return View(input);
    }

    public async Task<IActionResult> Edit(Guid id, CancellationToken cancellationToken)
    {
        var item = await store.GetEventAsync(id, await GetVenueScopeAsync(cancellationToken), cancellationToken);
        if (item is null) return NotFound();
        return View(new ClubEventInput
        {
            Id = item.Id, Name = item.Name, Category = item.Category, Description = item.Description,
            Venue = item.Venue, ScheduledAt = item.ScheduledAt ?? DateTimeOffset.UtcNow.AddDays(1),
            Capacity = item.Capacity > 0 ? item.Capacity : 1, Price = item.Price,
            CurrencyCode = item.CurrencyCode, Status = item.Status
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(ClubEventInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return View(input);
        try
        {
            var id = await store.SaveEventAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Event changes saved.";
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
        catch (KeyNotFoundException) { return NotFound(); }
        return View(input);
    }

    public async Task<IActionResult> Details(Guid id, CancellationToken cancellationToken)
    {
        var scope = await GetVenueScopeAsync(cancellationToken);
        var eventRow = await store.GetEventAsync(id, scope, cancellationToken);
        if (eventRow is null) return NotFound();
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        var canViewMembers = await accessControlStore.IsAuthorizedAsync(GetActorId(), "members", "view", cancellationToken);
        return View(new EventDetailsViewModel
        {
            Event = eventRow,
            Tickets = await store.GetEventTicketsAsync(id, scope, cancellationToken),
            Members = canViewMembers ? await store.GetActiveMembersAsync(cancellationToken) : [],
            CanSelectMembers = canViewMembers
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Issue(IssueEventTicketInput input, CancellationToken cancellationToken)
    {
        if (!await accessControlStore.IsAuthorizedAsync(GetActorId(), "members", "view", cancellationToken)) return Forbid();
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Select a valid member and submit the ticket request again.";
            return RedirectToAction(nameof(Details), new { id = input.EventId });
        }
        try
        {
            var ticketId = await store.IssueTicketAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Ticket issued. Paid tickets remain blocked at check-in until payment is verified.";
            return RedirectToAction(nameof(Ticket), new { id = ticketId });
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id = input.EventId });
    }

    public async Task<IActionResult> Ticket(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await store.GetTicketAsync(id, await GetVenueScopeAsync(cancellationToken), cancellationToken);
        if (ticket is null) return NotFound();
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        return View(ticket);
    }

    public async Task<IActionResult> Qr(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await store.GetTicketAsync(id, await GetVenueScopeAsync(cancellationToken), cancellationToken);
        if (ticket is null) return NotFound();
        var scanUrl = Url.Action(nameof(Scan), "Events", new { ticketId = ticket.Id, token = ticket.QrToken }, Request.Scheme);
        using var generator = new QRCodeGenerator();
        using var qrData = generator.CreateQrCode(scanUrl!, QRCodeGenerator.ECCLevel.Q);
        var svg = new SvgQRCode(qrData).GetGraphic(6);
        return Content(svg, "image/svg+xml");
    }

    public IActionResult Scanner() => View();

    public async Task<IActionResult> Scan(Guid ticketId, string token, CancellationToken cancellationToken)
    {
        var ticket = await store.GetTicketAsync(ticketId, await GetVenueScopeAsync(cancellationToken), cancellationToken);
        if (ticket is null || !Guid.TryParse(token, out var suppliedToken) || !Guid.TryParse(ticket.QrToken, out var actualToken) || suppliedToken != actualToken)
            return NotFound();
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        return View(ticket);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckIn(Guid ticketId, string token, CancellationToken cancellationToken)
    {
        try
        {
            await store.CheckInAsync(ticketId, token, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Check-in recorded. This ticket cannot be used again.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Scan), new { ticketId, token });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmPayment(Guid id, Guid eventId, string verificationReference, CancellationToken cancellationToken)
    {
        try
        {
            await store.ConfirmPaymentAsync(id, verificationReference, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Payment marked completed after manual receipt verification.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id = eventId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RefundTicket(Guid id, Guid eventId, string refundReference, CancellationToken cancellationToken)
    {
        try
        {
            await store.RefundTicketAsync(id, refundReference, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Refund recorded with the supplied verified refund reference.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id = eventId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelTicket(Guid id, Guid eventId, CancellationToken cancellationToken)
    {
        try
        {
            await store.CancelTicketAsync(id, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Ticket cancelled.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Details), new { id = eventId });
    }

    private Guid GetActorId()
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(actorId, out var id) ? id : throw new InvalidOperationException("The authenticated staff identity is missing.");
    }

    private Task<VenueAccessScope> GetVenueScopeAsync(CancellationToken cancellationToken) =>
        accessControlStore.GetVenueScopeAsync(GetActorId(), cancellationToken);
}
