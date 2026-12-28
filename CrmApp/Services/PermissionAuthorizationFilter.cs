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
            context.HttpContext.User.Identity?.IsAuthenticated != true) return;
        if (!Guid.TryParse(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            context.ActionDescriptor is not ControllerActionDescriptor action)
        {
            context.Result = new ForbidResult();
            return;
        }
        var permission = GetRequiredPermission(action, context.RouteData.Values);
        if (permission is null) return;
        var allowed = await accessControlStore.IsAuthorizedAsync(userId, permission.Value.Module, permission.Value.Action);
        if (!allowed)
            context.Result = permission.Value.Action is "create" or "edit" or "delete" or "approve" or "export" or "manage"
                ? new ObjectResult("Your account does not have permission to perform this action.") { StatusCode = StatusCodes.Status403Forbidden }
                : new ForbidResult();
    }

    private static (string Module, string Action)? GetRequiredPermission(ControllerActionDescriptor descriptor, RouteValueDictionary routeValues)
    {
        var controller = descriptor.ControllerName;
        var action = descriptor.ActionName;
        if (controller == "Home") return action == "Index" ? ("dashboard", "view") : null;
        if (controller == "NexaAssistant") return ("dashboard", "view");
        if (controller == "Finance")
            return action switch
            {
                "Index" => ("payments-finance", "view"),
                "CreateExpense" => ("payments-finance", "create"),
                "Approve" or "MarkPaid" or "Reject" => ("payments-finance", "approve"),
                _ => ("payments-finance", "manage")
            };
        if (controller == "Procurement")
            return action switch
            {
                "Index" => ("procurement", "view"),
                "AddSupplier" or "CreateOrder" or "AddLine" => ("procurement", "create"),
                "Receive" => ("procurement", "approve"),
                _ => ("procurement", "manage")
            };
        if (controller == "Pos")
            return action switch
            {
                "Index" or "Receipt" => ("pos", "view"),
                "Checkout" or "Refund" => ("pos", "approve"),
                _ => ("pos", "manage")
            };
        if (controller == "Campaigns")
            return action switch
            {
                "Index" => ("campaigns", "view"),
                "Create" or "SaveTemplate" => ("campaigns", "create"),
                "Schedule" => ("campaigns", "edit"),
                _ => ("campaigns", "manage")
            };
        if (controller == "Inventory")
            return action switch
            {
                "Index" => ("inventory", "view"),
                "AddItem" => ("inventory", "create"),
                "AdjustStock" => ("inventory", "edit"),
                _ => ("inventory", "manage")
            };
        if (controller == "MemberEngagement")
            return action switch
            {
                "Index" => ("member-engagement", "view"),
                "LogInteraction" => ("member-engagement", "create"),
                "UpdateFollowUp" => ("member-engagement", "edit"),
                _ => ("member-engagement", "manage")
            };
        if (controller == "Workforce")
            return action switch
            {
                "Index" => ("workforce", "view"),
                "CheckIn" or "CheckOut" or "UpdateTask" => ("workforce", "edit"),
                "CreateShift" or "CreateTask" => ("workforce", "create"),
                _ => ("workforce", "manage")
            };
        if (controller == "Gamers")
            return action switch { "Index" or "Details" => ("members", "view"), "Renew" or "AdjustPoints" or "AdjustTickets" or "UpdatePreferences" => ("members", "edit"), _ => ("members", "manage") };
        if (controller == "Contacts")
            return action switch { "Index" => ("members", "view"), "Export" => ("members", "export"), "Create" => ("members", "create"), "Edit" => ("members", "edit"), "Delete" => ("members", "delete"), _ => ("members", "manage") };
        if (controller == "MemberOperations")
            return action switch { "Index" => ("members", "view"), "RedeemReward" => ("rewards", "manage"), _ => ("members", "edit") };
        if (controller == "GamingOperations")
            return action switch
            {
                "Bookings" => ("bookings", "view"), "CreateBooking" => ("bookings", "create"),
                "ConfirmBooking" or "RescheduleBooking" or "CancelBooking" => ("bookings", "edit"),
                "Stations" => ("gaming-stations", "view"), "SaveStation" => ("gaming-stations", "manage"),
                "Sessions" => ("gaming-sessions", "view"), "StartSession" => ("gaming-sessions", "create"),
                "PauseSession" or "ResumeSession" or "CompleteSession" => ("gaming-sessions", "edit"),
                _ => ("gaming-sessions", "manage")
            };
        if (controller == "Events")
            return ( "tickets-events", action switch
            {
                "Index" or "Details" or "Ticket" or "Qr" or "Scan" or "Scanner" => "view",
                "Create" or "Issue" => "create", "Edit" or "CancelTicket" => "edit",
                "CheckIn" or "ConfirmPayment" or "RefundTicket" => "approve", _ => "manage"
            });
        if (controller == "MembershipPackages") return ("memberships", "manage");
        if (controller == "Modules")
        {
            var module = routeValues.TryGetValue("moduleSlug", out var value) ? value?.ToString() : null;
            if (string.IsNullOrWhiteSpace(module)) return ("settings", "manage");
            return (module, action switch { "Index" => "view", "Create" => "create", "Edit" => "edit", "Delete" => "delete", _ => "manage" });
        }
        if (controller == "VenueAccess")
            return action switch { "Index" => ("venues", "view"), "CheckIn" => ("venues", "create"), "CheckOut" => ("venues", "edit"), "SetCapacity" => ("venues", "manage"), _ => ("venues", "manage") };
        if (controller == "Support")
            return action switch { "Index" or "Details" => ("customer-support", "view"), "Create" => ("customer-support", "create"), "Update" or "AddComment" => ("customer-support", "edit"), _ => ("customer-support", "manage") };
        if (controller == "Access") return ("users-access", "manage");
        if (controller == "Account") return action == "Profile" ? ("dashboard", "view") : null;
        return ("settings", "manage");
    }
}
