using System.Diagnostics;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public class HomeController(DashboardStore dashboardStore, AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(string? section, CancellationToken cancellationToken, string? data = null)
    {
        var userId = Guid.Parse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)!.Value);
        var checks = new[]
        {
            accessControlStore.IsAuthorizedAsync(userId, "members", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "memberships", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "payments-finance", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "gaming-stations", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "rewards", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "tickets-events", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "venues", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "campaigns", "view", cancellationToken),
            accessControlStore.IsAuthorizedAsync(userId, "promotions", "view", cancellationToken)
        };
        var permissions = await Task.WhenAll(checks);
        var moduleSlugs = ClubModuleCatalog.All
            .Where(module => module.Slug != "system-monitoring")
            .Select(module => module.Slug)
            .ToArray();
        var modulePermissionChecks = moduleSlugs.Select(slug =>
            accessControlStore.IsAuthorizedAsync(userId, slug, "view", cancellationToken));
        var modulePermissions = await Task.WhenAll(modulePermissionChecks);
        var visibleModuleSlugs = moduleSlugs.Where((_, index) => modulePermissions[index]).ToArray();
        var venueScope = await accessControlStore.GetVenueScopeAsync(userId, cancellationToken);
        var showTestData = string.Equals(data, "test", StringComparison.OrdinalIgnoreCase);
        var store = showTestData ? dashboardStore.ForTestData() : dashboardStore;
        var dashboard = await store.GetAsync(permissions[0], permissions[1], permissions[2],
            permissions[3], permissions[4], permissions[5], cancellationToken, venueScope, permissions[6], permissions[7], permissions[8], visibleModuleSlugs);
        ViewBag.ActiveSection = string.IsNullOrWhiteSpace(section) ? "Overview" : section;
        ViewBag.ShowTestData = showTestData;
        return View(dashboard);
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
