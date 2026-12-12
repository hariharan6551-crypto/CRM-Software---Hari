using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class MemberOperationsController(MemberOperationsStore store) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(Guid id, CancellationToken cancellationToken)
    {
        var model = await store.GetAsync(id, cancellationToken);
        return model is null ? NotFound() : View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestRenewal(MembershipRenewalInput input, CancellationToken cancellationToken)
    {
        if (input.IdempotencyKey == Guid.Empty)
            ModelState.AddModelError(nameof(input.IdempotencyKey), "Refresh the page and submit a new request key.");
        if (!new[] { "Manual", "Cash", "Card", "Bank Transfer" }.Contains(input.PaymentMethod, StringComparer.Ordinal))
            ModelState.AddModelError(nameof(input.PaymentMethod), "Choose a supported payment recording method.");
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Choose an active package and a supported payment method.";
            return RedirectToAction(nameof(Index), new { id = input.MemberId });
        }

        try
        {
            var paymentId = await store.RequestRenewalAsync(input, GetUserId(), cancellationToken);
            TempData["Success"] = $"Renewal request recorded as pending payment {paymentId}. It has not been marked paid.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            TempData["Error"] = "A renewal or idempotency key already exists. Refresh the member record before retrying.";
        }
        catch (PostgresException exception) when (exception.SqlState == "P0001")
        {
            TempData["Error"] = exception.MessageText;
        }

        return RedirectToAction(nameof(Index), new { id = input.MemberId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ConfirmRenewal(Guid memberId, Guid paymentId, CancellationToken cancellationToken)
    {
        try
        {
            if (!await store.ConfirmRenewalAsync(memberId, paymentId, GetUserId(), cancellationToken))
                return NotFound();
            TempData["Success"] = "Verified payment recorded and membership renewal applied.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToAction(nameof(Index), new { id = memberId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RedeemReward(MemberRewardRedemptionInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || input.MemberId == Guid.Empty || input.RewardId == Guid.Empty || input.IdempotencyKey == Guid.Empty)
        {
            TempData["Error"] = "Choose an available reward and submit a valid redemption request.";
            return RedirectToAction(nameof(Index), new { id = input.MemberId });
        }

        try
        {
            await store.RedeemRewardAsync(input, GetUserId(), cancellationToken);
            TempData["Success"] = "Reward redeemed and loyalty points deducted.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            TempData["Error"] = "That reward redemption was already recorded.";
        }
        catch (PostgresException exception) when (exception.SqlState == "P0001")
        {
            TempData["Error"] = exception.MessageText;
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToAction(nameof(Index), new { id = input.MemberId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AdjustLoyalty(MemberLoyaltyAdjustmentInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || input.PointsChange == 0 || input.IdempotencyKey == Guid.Empty)
        {
            TempData["Error"] = "Enter a non-zero points change, a reason, and a valid request key.";
            return RedirectToAction(nameof(Index), new { id = input.MemberId });
        }

        try
        {
            await store.AdjustLoyaltyAsync(input, GetUserId(), cancellationToken);
            TempData["Success"] = "Member loyalty ledger updated.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.CheckViolation)
        {
            TempData["Error"] = "The member has insufficient points for that deduction.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            TempData["Error"] = "That points adjustment was already recorded.";
        }
        catch (PostgresException exception) when (exception.SqlState == "P0001")
        {
            TempData["Error"] = exception.MessageText;
        }

        return RedirectToAction(nameof(Index), new { id = input.MemberId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordTickets(MemberTicketLedgerInput input, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid || input.IdempotencyKey == Guid.Empty || input.Operation is not ("Earned" or "Redeemed" or "Expired"))
        {
            TempData["Error"] = "Choose a valid ticket operation and provide a reason.";
            return RedirectToAction(nameof(Index), new { id = input.MemberId });
        }

        try
        {
            await store.RecordTicketsAsync(input, GetUserId(), cancellationToken);
            TempData["Success"] = "Member ticket ledger updated.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            TempData["Error"] = "That ticket operation was already recorded.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }

        return RedirectToAction(nameof(Index), new { id = input.MemberId });
    }

    private Guid GetUserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
