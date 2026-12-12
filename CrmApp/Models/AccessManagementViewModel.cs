using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class AccessManagementViewModel
{
    public IReadOnlyList<ManagedUser> Users { get; set; } = [];
    public IReadOnlyList<ManagedRole> Roles { get; set; } = [];
    public IReadOnlyList<ManagedModule> Modules { get; set; } = [];
    public IReadOnlyList<(string Email, bool Succeeded, System.Net.IPAddress? RemoteIp, DateTimeOffset CreatedAt)> LoginHistory { get; set; } = [];
}

public sealed class CreateRoleModel
{
    [Required, StringLength(40, MinimumLength = 3)]
    [RegularExpression("^[A-Za-z][A-Za-z0-9 -]*$")]
    [Display(Name = "Role name")]
    public string Name { get; set; } = string.Empty;
}

public sealed class ResetPasswordModel
{
    [Required]
    public Guid UserId { get; set; }

    [Required, DataType(DataType.Password), StringLength(128, MinimumLength = 12)]
    [Display(Name = "New password (at least 12 characters)")]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    [Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = string.Empty;
}
