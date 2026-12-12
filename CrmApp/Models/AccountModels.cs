using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class ClubUser
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public IReadOnlyList<string> Roles { get; set; } = [];
}

public sealed class LoginModel
{
    [Required, StringLength(200)]
    [Display(Name = "Username or email")]
    public string Username { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), StringLength(256)]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }
}

public sealed class InitialAdminSetupModel
{
    [Required, StringLength(120)]
    [Display(Name = "Full name")]
    public string DisplayName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), StringLength(128, MinimumLength = 12)]
    [Display(Name = "Password (at least 12 characters)")]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    [Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;

    [Required, DataType(DataType.Password)]
    [Display(Name = "Initial administrator setup key")]
    public string SetupKey { get; set; } = string.Empty;
}
