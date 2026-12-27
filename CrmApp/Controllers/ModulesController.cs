using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

[Route("modules/{moduleSlug}")]
public sealed class ModulesController(ModuleRecordStore recordStore, AccessControlStore accessControlStore, SystemMonitoringService systemMonitoringService) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string moduleSlug, string? search, string? status, CancellationToken cancellationToken)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        if (string.Equals(module.Slug, "system-monitoring", StringComparison.OrdinalIgnoreCase))
        {
            return View("Monitoring", await systemMonitoringService.GetSnapshotAsync(cancellationToken));
        }

        var venueScope = await GetVenueScopeAsync(cancellationToken);
        var records = await recordStore.GetAllAsync(module.Slug, search, status, cancellationToken, venueScope);
        ViewBag.Module = module;
        ViewBag.ActiveModuleSlug = module.Slug;
        ViewBag.Search = search;
        ViewBag.StatusFilter = status;
        ViewBag.TotalRecords = await recordStore.CountAsync(module.Slug, cancellationToken, venueScope);
        return View(records);
    }

    [HttpGet("create")]
    public IActionResult Create(string moduleSlug)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        PrepareForm(module);
        return View(new ModuleRecord { Status = module.Statuses[0] });
    }

    [HttpPost("create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(string moduleSlug, ModuleRecord record, CancellationToken cancellationToken)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        ValidateStatus(module, record);
        if (!ModelState.IsValid)
        {
            PrepareForm(module);
            return View(record);
        }

        try
        {
            await recordStore.AddAsync(module.Slug, record, cancellationToken, await GetVenueScopeAsync(cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(nameof(record.Venue), exception.Message);
            PrepareForm(module);
            return View(record);
        }

        TempData["Success"] = $"{module.Title} record created.";
        return RedirectToAction(nameof(Index), new { moduleSlug = module.Slug });
    }

    [HttpGet("edit/{id:guid}")]
    public async Task<IActionResult> Edit(string moduleSlug, Guid id, CancellationToken cancellationToken)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        var record = await recordStore.GetAsync(module.Slug, id, cancellationToken, await GetVenueScopeAsync(cancellationToken));
        if (record is null)
        {
            return NotFound();
        }

        PrepareForm(module);
        return View(record);
    }

    [HttpPost("edit/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string moduleSlug, Guid id, ModuleRecord record, CancellationToken cancellationToken)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        if (id != record.Id)
        {
            return BadRequest();
        }

        ValidateStatus(module, record);
        if (!ModelState.IsValid)
        {
            PrepareForm(module);
            return View(record);
        }

        try
        {
            if (!await recordStore.UpdateAsync(module.Slug, record, cancellationToken, await GetVenueScopeAsync(cancellationToken)))
            {
                return NotFound();
            }
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(nameof(record.Venue), exception.Message);
            PrepareForm(module);
            return View(record);
        }

        TempData["Success"] = $"{module.Title} record updated.";
        return RedirectToAction(nameof(Index), new { moduleSlug = module.Slug });
    }

    [HttpPost("delete/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string moduleSlug, Guid id, CancellationToken cancellationToken)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        if (!await recordStore.DeleteAsync(module.Slug, id, cancellationToken, await GetVenueScopeAsync(cancellationToken)))
        {
            return NotFound();
        }

        TempData["Success"] = $"{module.Title} record deleted.";
        return RedirectToAction(nameof(Index), new { moduleSlug = module.Slug });
    }

    private Task<VenueAccessScope> GetVenueScopeAsync(CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        return accessControlStore.GetVenueScopeAsync(userId, cancellationToken);
    }

    private void PrepareForm(ClubModuleDefinition module)
    {
        ViewBag.Module = module;
        ViewBag.ActiveModuleSlug = module.Slug;
        ViewBag.Statuses = module.Statuses;
    }

    private void ValidateStatus(ClubModuleDefinition module, ModuleRecord record)
    {
        if (!module.Statuses.Contains(record.Status, StringComparer.OrdinalIgnoreCase))
        {
            ModelState.AddModelError(nameof(record.Status), "Choose a valid status.");
        }
    }
}
