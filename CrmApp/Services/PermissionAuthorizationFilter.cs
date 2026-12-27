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
                ? new ObjectResult("Your account does not have permission to perform this action.") { StatusCode = StatusCodes.Status403Forbidden }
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
                "Export" => ("members", "export"),
                "Create" => ("members", "create"),
                "Edit" => ("members", "edit"),
                "Delete" => ("members", "delete"),
                _ => ("members", "manage")
            };
        }

        if (controller == "MemberOperations")
        {
            return action switch
            {
                "Index" => ("members", "view"),
                "RedeemReward" => ("rewards", "manage"),
                _ => ("members", "edit")
            };
        }

        if (controller == "GamingOperations")
        {
            return action switch
            {
                "Bookings" => ("bookings", "view"),
                "CreateBooking" => ("bookings", "create"),
                "ConfirmBooking" or "RescheduleBooking" or "CancelBooking" => ("bookings", "edit"),
                "Stations" => ("gaming-stations", "view"),
                "SaveStation" => ("gaming-stations", "manage"),
                "Sessions" => ("gaming-sessions", "view"),
                "StartSession" => ("gaming-sessions", "create"),
                "PauseSession" or "ResumeSession" or "CompleteSession" => ("gaming-sessions", "edit"),
                _ => ("gaming-sessions", "manage")
            };
        }

        if (controller == "Events")
        {
            var operation = action switch
            {
                "Index" or "Details" or "Ticket" or "Qr" or "Scan" or "Scanner" => "view",
                "Create" or "Issue" => "create",
                "Edit" => "edit",
                "CancelTicket" => "edit",
                "CheckIn" or "ConfirmPayment" or "RefundTicket" => "approve",
                _ => "manage"
            };
            return ("tickets-events", operation);
        }

        if (controller == "MembershipPackages")
        {
            return ("memberships", "manage");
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

        if (controller == "VenueAccess")
        {
            return action switch
            {
                "Index" => ("venues", "view"),
                "CheckIn" => ("venues", "create"),
                "CheckOut" => ("venues", "edit"),
                "SetCapacity" => ("venues", "manage"),
                _ => ("venues", "manage")
            };
        }

        if (controller == "Support")
        {
            return action switch
            {
                "Index" or "Details" => ("customer-support", "view"),
                "Create" => ("customer-support", "create"),
                "Update" or "AddComment" => ("customer-support", "edit"),
                _ => ("customer-support", "manage")
            };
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
