using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class MembershipPackagesController(
    MembershipPackageStore store,
    AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (!await CanManageAsync(cancellationToken)) return Forbid();
        return View(await store.GetAllAsync(cancellationToken));
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        if (!await CanManageAsync(cancellationToken)) return Forbid();
        return View(new MembershipPackageInput());
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MembershipPackageInput input, CancellationToken cancellationToken)
    {
        if (!await CanManageAsync(cancellationToken)) return Forbid();
        ValidateBenefitQuotas(input);
        if (!ModelState.IsValid) return View(input);

        try
        {
            input.CurrencyCode = input.CurrencyCode.Trim().ToUpperInvariant();
            await store.CreateAsync(input, GetActorId(), cancellationToken);
            TempData["Success"] = "Membership package and benefit rules saved. It is available for sale only if you enabled it.";
            return RedirectToAction(nameof(Index));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            ModelState.AddModelError(nameof(input.Name), "A package with this name already exists.");
        }
        catch (PostgresException)
        {
            ModelState.AddModelError(string.Empty, "The package could not be saved. Check the configured currency and benefit values.");
        }

        return View(input);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
    {
        if (!await CanManageAsync(cancellationToken)) return Forbid();
        var package = await store.GetAsync(id, cancellationToken);
        return package is null ? NotFound() : View(package);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, MembershipPackageInput input, CancellationToken cancellationToken)
    {
        if (!await CanManageAsync(cancellationToken)) return Forbid();
        if (input.Id != id) return BadRequest();
        ValidateBenefitQuotas(input);
        if (!ModelState.IsValid) return View(input);

        try
        {
            input.CurrencyCode = input.CurrencyCode.Trim().ToUpperInvariant();
            if (!await store.UpdateAsync(input, GetActorId(), cancellationToken)) return NotFound();
            TempData["Success"] = "Membership package and benefit rules updated.";
            return RedirectToAction(nameof(Index));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            ModelState.AddModelError(nameof(input.Name), "A package with this name already exists.");
        }
        catch (PostgresException)
        {
            ModelState.AddModelError(string.Empty, "The package could not be updated. Check the configured currency and benefit values.");
        }

        return View(input);
    }

    private void ValidateBenefitQuotas(MembershipPackageInput input)
    {
        if (input.ElectronicTicketQuota > input.MemberTicketQuota)
        {
            ModelState.AddModelError(nameof(input.ElectronicTicketQuota),
                "Electronic ticket quota cannot exceed the total member ticket quota.");
        }
    }

    private async Task<bool> CanManageAsync(CancellationToken cancellationToken) =>
        await accessControlStore.IsAuthorizedAsync(GetActorId(), "memberships", "manage", cancellationToken);

    private Guid GetActorId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var id)
            ? id
            : throw new InvalidOperationException("The authenticated staff identity is missing.");
    }
}
