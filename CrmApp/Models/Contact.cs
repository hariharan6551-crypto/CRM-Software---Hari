using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class Contact
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, StringLength(100)]
    [Display(Name = "Full name")]
    public string Name { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(200)]
    public string Email { get; set; } = string.Empty;

    [StringLength(100)]
    public string? Company { get; set; }

    [StringLength(40)]
    public string? Phone { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
