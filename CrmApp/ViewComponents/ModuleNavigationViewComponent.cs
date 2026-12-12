using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.ViewComponents;

public sealed class ModuleNavigationViewComponent(AccessControlStore accessControlStore) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!Guid.TryParse(HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return View(Array.Empty<NavigationModule>());
        }

        return View(await accessControlStore.GetVisibleModulesAsync(userId, HttpContext.RequestAborted));
    }
}
