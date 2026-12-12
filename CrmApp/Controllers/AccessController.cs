using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

[Authorize(Roles = "Super Administrator")]
public sealed class AccessController(AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = new AccessManagementViewModel
        {
            Users = await accessControlStore.GetUsersAsync(cancellationToken),
            Roles = await accessControlStore.GetRolesAsync(cancellationToken),
            Modules = await accessControlStore.GetModulesForAdminAsync(cancellationToken),
            LoginHistory = await accessControlStore.GetLoginHistoryAsync(cancellationToken)
        };
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> CreateUser(CancellationToken cancellationToken)
    {
        await PopulateRolesAsync(cancellationToken, includeSuperAdministrator: false);
        return View(new CreateUserModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateUser(CreateUserModel model, CancellationToken cancellationToken)
    {
        await PopulateRolesAsync(cancellationToken, includeSuperAdministrator: false);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            await accessControlStore.CreateUserAsync(model, CurrentUserId(), cancellationToken);
            TempData["Success"] = "User account created.";
            return RedirectToAction(nameof(Index));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            ModelState.AddModelError(nameof(model.Email), "A user with this email address already exists.");
            return View(model);
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(nameof(model.RoleName), exception.Message);
            return View(model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> EditUser(Guid id, CancellationToken cancellationToken)
    {
        var user = (await accessControlStore.GetUsersAsync(cancellationToken)).SingleOrDefault(item => item.Id == id);
        if (user is null)
        {
            return NotFound();
        }

        await PopulateRolesAsync(cancellationToken, includeSuperAdministrator: true);
        return View(new EditUserModel
        {
            Id = user.Id,
            DisplayName = user.DisplayName,
            Email = user.Email,
            RoleName = user.RoleName,
            IsActive = user.IsActive
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditUser(EditUserModel model, CancellationToken cancellationToken)
    {
        await PopulateRolesAsync(cancellationToken, includeSuperAdministrator: true);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            await accessControlStore.UpdateUserAsync(model, CurrentUserId(), cancellationToken);
            TempData["Success"] = "User account updated.";
            return RedirectToAction(nameof(Index));
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            ModelState.AddModelError(nameof(model.Email), "A user with this email address already exists.");
            return View(model);
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Password reset failed validation. Reopen the user and try again.";
            return RedirectToAction(nameof(EditUser), new { id = model.UserId });
        }

        try
        {
            await accessControlStore.ResetPasswordAsync(model.UserId, model.Password, CurrentUserId(), cancellationToken);
            TempData["Success"] = "Password reset completed.";
            return RedirectToAction(nameof(EditUser), new { id = model.UserId });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet]
    public async Task<IActionResult> RolePermissions(string roleName, CancellationToken cancellationToken)
    {
        var roles = await accessControlStore.GetRolesAsync(cancellationToken);
        if (!roles.Any(role => role.Name == roleName && role.IsActive))
        {
            return NotFound();
        }

        return View(new RolePermissionMatrixModel
        {
            RoleName = roleName,
            Roles = roles,
            Permissions = await accessControlStore.GetRolePermissionsAsync(roleName, cancellationToken)
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RolePermissions(RolePermissionMatrixModel model, CancellationToken cancellationToken)
    {
        var roles = await accessControlStore.GetRolesAsync(cancellationToken);
        model.Roles = roles;
        model.Permissions = await accessControlStore.GetRolePermissionsAsync(model.RoleName, cancellationToken);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            await accessControlStore.SetRolePermissionsAsync(model.RoleName, model.PermissionCodes, CurrentUserId(), cancellationToken);
            TempData["Success"] = "Role permissions updated and audited.";
            return RedirectToAction(nameof(RolePermissions), new { roleName = model.RoleName });
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRole(CreateRoleModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            TempData["Error"] = "Enter a valid role name.";
            return RedirectToAction(nameof(Index));
        }

        try
        {
            await accessControlStore.CreateRoleAsync(model.Name, CurrentUserId(), cancellationToken);
            TempData["Success"] = "Role created with view-only access to active modules.";
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            TempData["Error"] = "That role already exists.";
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetModuleStatus(string slug, bool isActive, CancellationToken cancellationToken)
    {
        try
        {
            await accessControlStore.SetModuleActiveAsync(slug, isActive, CurrentUserId(), cancellationToken);
            TempData["Success"] = "Module visibility updated and audited.";
        }
        catch (InvalidOperationException exception)
        {
            TempData["Error"] = exception.Message;
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> UserPermissions(Guid id, CancellationToken cancellationToken)
    {
        var user = (await accessControlStore.GetUsersAsync(cancellationToken)).SingleOrDefault(item => item.Id == id);
        if (user is null)
        {
            return NotFound();
        }

        var permissions = await accessControlStore.GetUserPermissionMatrixAsync(id, cancellationToken);
        return View(new UserPermissionOverridesModel
        {
            UserId = id,
            UserDisplayName = user.DisplayName,
            UserRoleName = user.RoleName,
            Permissions = permissions,
            AllowedPermissionCodes = permissions.Where(item => item.IsGranted).Select(item => item.Code).ToList(),
            DeniedPermissionCodes = permissions.Where(item => !item.IsGranted).Select(item => item.Code).ToList()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UserPermissions(UserPermissionOverridesModel model, CancellationToken cancellationToken)
    {
        var user = (await accessControlStore.GetUsersAsync(cancellationToken)).SingleOrDefault(item => item.Id == model.UserId);
        if (user is null)
        {
            return NotFound();
        }

        model.UserDisplayName = user.DisplayName;
        model.UserRoleName = user.RoleName;
        model.Permissions = await accessControlStore.GetUserPermissionMatrixAsync(model.UserId, cancellationToken);
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        try
        {
            await accessControlStore.SetUserPermissionOverridesAsync(model.UserId, model.AllowedPermissionCodes,
                model.DeniedPermissionCodes, CurrentUserId(), cancellationToken);
            TempData["Success"] = "User-specific permission overrides saved and audited.";
            return RedirectToAction(nameof(UserPermissions), new { id = model.UserId });
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
    }

    [HttpGet]
    public async Task<IActionResult> UserVenues(Guid id, CancellationToken cancellationToken)
    {
        var user = (await accessControlStore.GetUsersAsync(cancellationToken)).SingleOrDefault(item => item.Id == id);
        if (user is null)
        {
            return NotFound();
        }

        var scope = await accessControlStore.GetVenueScopeAsync(id, cancellationToken);
        var venues = await accessControlStore.GetVenuesForUserAsync(id, cancellationToken);
        return View(new UserVenueAccessModel
        {
            UserId = id,
            UserDisplayName = user.DisplayName,
            UserRoleName = user.RoleName,
            RestrictToSelectedVenues = scope.IsRestricted,
            AllowedVenueIds = venues.Where(venue => venue.IsActive && venue.IsAllowed).Select(venue => venue.Id).ToList(),
            Venues = venues
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UserVenues(UserVenueAccessModel model, CancellationToken cancellationToken)
    {
        var user = (await accessControlStore.GetUsersAsync(cancellationToken)).SingleOrDefault(item => item.Id == model.UserId);
        if (user is null)
        {
            return NotFound();
        }

        model.UserDisplayName = user.DisplayName;
        model.UserRoleName = user.RoleName;
        model.Venues = await accessControlStore.GetVenuesForUserAsync(model.UserId, cancellationToken);
        try
        {
            await accessControlStore.SetUserVenueAccessAsync(model.UserId, model.RestrictToSelectedVenues,
                model.AllowedVenueIds, CurrentUserId(), cancellationToken);
            TempData["Success"] = "Venue restrictions updated and audited.";
            return RedirectToAction(nameof(UserVenues), new { id = model.UserId });
        }
        catch (InvalidOperationException exception)
        {
            ModelState.AddModelError(string.Empty, exception.Message);
            return View(model);
        }
    }

    private async Task PopulateRolesAsync(CancellationToken cancellationToken, bool includeSuperAdministrator)
    {
        ViewBag.Roles = (await accessControlStore.GetRolesAsync(cancellationToken))
            .Where(role => role.IsActive && (includeSuperAdministrator || role.Name != "Super Administrator"))
            .Select(role => role.Name)
            .ToArray();
    }

    private Guid CurrentUserId() => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
