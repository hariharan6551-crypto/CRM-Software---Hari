using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed record ManagedUser(Guid Id, string DisplayName, string Email, string RoleName, bool IsActive, DateTimeOffset CreatedAt);

public sealed record ManagedRole(Guid Id, string Name, bool IsActive);

public sealed record ManagedPermission(Guid Id, string ModuleSlug, string ModuleTitle, string Action, string Code, bool IsGranted);

public sealed record ManagedModule(string Slug, string Title, bool IsActive);

public sealed record ManagedVenue(Guid Id, string Name, bool IsActive, bool IsAllowed);

public sealed record VenueAccessScope(bool IsRestricted, IReadOnlyList<string> AllowedVenueNames);

public sealed class CreateUserModel
{
    [Required, StringLength(120)]
    [Display(Name = "Display name")]
    public string DisplayName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), StringLength(128, MinimumLength = 12)]
    [Display(Name = "Temporary password (at least 12 characters)")]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Role")]
    public string RoleName { get; set; } = string.Empty;
}

public sealed class EditUserModel
{
    [Required]
    public Guid Id { get; set; }

    [Required, StringLength(120)]
    [Display(Name = "Display name")]
    public string DisplayName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [Display(Name = "Role")]
    public string RoleName { get; set; } = string.Empty;

    [Display(Name = "Active account")]
    public bool IsActive { get; set; }
}

public sealed class RolePermissionMatrixModel
{
    [Required]
    public string RoleName { get; set; } = string.Empty;

    public List<string> PermissionCodes { get; set; } = [];

    public IReadOnlyList<ManagedRole> Roles { get; set; } = [];
    public IReadOnlyList<ManagedPermission> Permissions { get; set; } = [];
}

public sealed class UserPermissionOverridesModel
{
    [Required]
    public Guid UserId { get; set; }

    public List<string> AllowedPermissionCodes { get; set; } = [];
    public List<string> DeniedPermissionCodes { get; set; } = [];
    public IReadOnlyList<ManagedPermission> Permissions { get; set; } = [];
    public string UserDisplayName { get; set; } = string.Empty;
    public string UserRoleName { get; set; } = string.Empty;
}

public sealed record NavigationModule(string Slug, string Title);
