using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

[Route("modules/{moduleSlug}")]
public sealed class ModulesController(ModuleRecordStore recordStore) : Controller
{
    [HttpGet("")]
    public async Task<IActionResult> Index(string moduleSlug, string? search, string? status)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        var records = await recordStore.GetAllAsync(module.Slug);
        if (!string.IsNullOrWhiteSpace(search))
        {
            records = records.Where(record =>
                record.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (record.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (record.Venue?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            records = records.Where(record => string.Equals(record.Status, status, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        ViewBag.Module = module;
        ViewBag.ActiveModuleSlug = module.Slug;
        ViewBag.Search = search;
        ViewBag.StatusFilter = status;
        ViewBag.TotalRecords = (await recordStore.GetAllAsync(module.Slug)).Count;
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
    public async Task<IActionResult> Create(string moduleSlug, ModuleRecord record)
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

        await recordStore.AddAsync(module.Slug, record);
        TempData["Success"] = $"{module.Title} record created.";
        return RedirectToAction(nameof(Index), new { moduleSlug = module.Slug });
    }

    [HttpGet("edit/{id:guid}")]
    public async Task<IActionResult> Edit(string moduleSlug, Guid id)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        var record = await recordStore.GetAsync(module.Slug, id);
        if (record is null)
        {
            return NotFound();
        }

        PrepareForm(module);
        return View(record);
    }

    [HttpPost("edit/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(string moduleSlug, Guid id, ModuleRecord record)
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

        if (!await recordStore.UpdateAsync(module.Slug, record))
        {
            return NotFound();
        }

        TempData["Success"] = $"{module.Title} record updated.";
        return RedirectToAction(nameof(Index), new { moduleSlug = module.Slug });
    }

    [HttpPost("delete/{id:guid}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(string moduleSlug, Guid id)
    {
        var module = ClubModuleCatalog.Find(moduleSlug);
        if (module is null)
        {
            return NotFound();
        }

        if (!await recordStore.DeleteAsync(module.Slug, id))
        {
            return NotFound();
        }

        TempData["Success"] = $"{module.Title} record deleted.";
        return RedirectToAction(nameof(Index), new { moduleSlug = module.Slug });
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
