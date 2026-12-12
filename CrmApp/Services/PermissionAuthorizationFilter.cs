using System.Security.Claims;
using CrmApp.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CrmApp.Security;

public sealed class PermissionAuthorizationFilter(AccessControlStore accessControlStore) : IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null ||
            context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        if (!Guid.TryParse(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            context.ActionDescriptor is not ControllerActionDescriptor action)
        {
            context.Result = new ForbidResult();
            return;
        }

        var permission = GetRequiredPermission(action, context.RouteData.Values);
        if (permission is null)
        {
            return;
        }

        var allowed = await accessControlStore.IsAuthorizedAsync(userId, permission.Value.Module, permission.Value.Action);
        if (!allowed)
        {
            context.Result = permission.Value.Action is "create" or "edit" or "delete" or "approve" or "export" or "manage"
                ? new ObjectResult("Only an authorized administrator can perform this action.") { StatusCode = StatusCodes.Status403Forbidden }
                : new ForbidResult();
        }
    }

    private static (string Module, string Action)? GetRequiredPermission(
        ControllerActionDescriptor descriptor,
        RouteValueDictionary routeValues)
    {
        var controller = descriptor.ControllerName;
        var action = descriptor.ActionName;

        if (controller == "Home")
        {
            return action == "Index" ? ("dashboard", "view") : null;
        }

        if (controller == "NexaAssistant")
        {
            return ("dashboard", "view");
        }

        if (controller == "Gamers")
        {
            return action switch
            {
                "Index" or "Details" => ("members", "view"),
                "Renew" or "AdjustPoints" or "AdjustTickets" or "UpdatePreferences" => ("members", "edit"),
                _ => ("members", "manage")
            };
        }

        if (controller == "Contacts")
        {
            return action switch
            {
                "Index" => ("members", "view"),
                "Create" => ("members", "create"),
                "Edit" => ("members", "edit"),
                "Delete" => ("members", "delete"),
                _ => ("members", "manage")
            };
        }

        if (controller == "Modules")
        {
            var module = routeValues.TryGetValue("moduleSlug", out var value) ? value?.ToString() : null;
            if (string.IsNullOrWhiteSpace(module))
            {
                return ("settings", "manage");
            }

            var operation = action switch
            {
                "Index" => "view",
                "Create" => "create",
                "Edit" => "edit",
                "Delete" => "delete",
                _ => "manage"
            };
            return (module, operation);
        }

        if (controller == "Access")
        {
            return ("users-access", "manage");
        }

        if (controller == "Account")
        {
            return action == "Profile" ? ("dashboard", "view") : null;
        }

        return ("settings", "manage");
    }
}
