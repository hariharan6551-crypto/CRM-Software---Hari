using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class GamingOperationsController(GamingOperationsStore store, AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Bookings(CancellationToken cancellationToken)
    {
        var scope = await GetVenueScopeAsync(cancellationToken);
        var canViewMembers = await CanViewMembersAsync(cancellationToken);
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        return View(new BookingsPageViewModel
        {
            Bookings = await store.GetBookingsAsync(scope, cancellationToken),
            Stations = await store.GetStationsAsync(scope, cancellationToken),
            Members = canViewMembers ? await store.GetActiveMembersAsync(cancellationToken) : [],
            CanSelectMembers = canViewMembers
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateBooking(BookingInput input, CancellationToken cancellationToken)
    {
        if (!await CanViewMembersAsync(cancellationToken)) return Forbid();
        if (!ModelState.IsValid) return await BookingFailureAsync(input, "Check the selected member, station, future time, and booking duration.", cancellationToken);
        try
        {
            await store.CreateBookingAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Booking request saved; it is pending confirmation.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Bookings));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmBooking(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await store.ConfirmBookingAsync(id, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Booking confirmed and a member notification queued.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Bookings));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RescheduleBooking(BookingRescheduleInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) { TempData["Error"] = "Choose a future start and a duration between 15 minutes and 8 hours."; return RedirectToAction(nameof(Bookings)); }
        try
        {
            await store.RescheduleBookingAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Booking rescheduled and a member notification queued.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Bookings));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelBooking(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await store.CancelBookingAsync(id, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Booking cancelled and a member notification queued.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Bookings));
    }

    public async Task<IActionResult> Stations(CancellationToken cancellationToken)
    {
        var scope = await GetVenueScopeAsync(cancellationToken);
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        ViewBag.Stations = await store.GetStationsAsync(scope, cancellationToken);
        return View(new GamingStationInput());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveStation(GamingStationInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) { TempData["Error"] = "Enter a valid station number, name, venue, hourly rate, and status."; return RedirectToAction(nameof(Stations)); }
        try
        {
            await store.SaveStationAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = input.Id is null ? "Gaming station added." : "Gaming station updated.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation) { TempData["Error"] = "That station number is already in use."; }
        return RedirectToAction(nameof(Stations));
    }

    public async Task<IActionResult> Sessions(CancellationToken cancellationToken)
    {
        var scope = await GetVenueScopeAsync(cancellationToken);
        var canViewMembers = await CanViewMembersAsync(cancellationToken);
        ViewBag.Success = TempData["Success"];
        ViewBag.Error = TempData["Error"];
        var bookings = await store.GetBookingsAsync(scope, cancellationToken);
        return View(new GamingSessionsPageViewModel
        {
            Sessions = await store.GetSessionsAsync(scope, cancellationToken),
            ConfirmedBookings = bookings.Where(booking => booking.Status == "Confirmed").ToArray(),
            Stations = await store.GetStationsAsync(scope, cancellationToken),
            Members = canViewMembers ? await store.GetActiveMembersAsync(cancellationToken) : [],
            CanSelectMembers = canViewMembers
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> StartSession(StartGamingSessionInput input, CancellationToken cancellationToken)
    {
        if (!await CanViewMembersAsync(cancellationToken)) return Forbid();
        try
        {
            await store.StartSessionAsync(input, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Gaming session started; the selected station is now in use.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { TempData["Error"] = "Station or booking not found in your venue scope."; }
        return RedirectToAction(nameof(Sessions));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> PauseSession(Guid id, CancellationToken cancellationToken) => await SessionActionAsync(id, store.PauseSessionAsync, "Session paused.", cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResumeSession(Guid id, CancellationToken cancellationToken) => await SessionActionAsync(id, store.ResumeSessionAsync, "Session resumed.", cancellationToken);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteSession(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await store.CompleteSessionAsync(id, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = "Session completed, station released, and final charge recorded.";
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Sessions));
    }

    private async Task<IActionResult> SessionActionAsync(Guid id, Func<Guid, Guid, VenueAccessScope, CancellationToken, Task> action, string message, CancellationToken cancellationToken)
    {
        try
        {
            await action(id, GetActorId(), await GetVenueScopeAsync(cancellationToken), cancellationToken);
            TempData["Success"] = message;
        }
        catch (InvalidOperationException ex) { TempData["Error"] = ex.Message; }
        catch (KeyNotFoundException) { return NotFound(); }
        return RedirectToAction(nameof(Sessions));
    }

    private async Task<IActionResult> BookingFailureAsync(BookingInput input, string message, CancellationToken cancellationToken)
    {
        TempData["Error"] = message;
        return RedirectToAction(nameof(Bookings));
    }

    private Task<bool> CanViewMembersAsync(CancellationToken cancellationToken) =>
        accessControlStore.IsAuthorizedAsync(GetActorId(), "members", "view", cancellationToken);

    private Guid GetActorId()
    {
        var actorId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(actorId, out var id) ? id : throw new InvalidOperationException("The authenticated staff identity is missing.");
    }

    private Task<VenueAccessScope> GetVenueScopeAsync(CancellationToken cancellationToken) =>
        accessControlStore.GetVenueScopeAsync(GetActorId(), cancellationToken);
}
