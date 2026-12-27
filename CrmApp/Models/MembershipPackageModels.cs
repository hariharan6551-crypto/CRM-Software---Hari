using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class MembershipPackageInput
{
    public int? Id { get; set; }

    [Required, StringLength(100)]
    [Display(Name = "Package name")]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(60)]
    public string Category { get; set; } = string.Empty;

    [Range(typeof(decimal), "0.01", "999999999")]
    public decimal Fee { get; set; }

    [Required, RegularExpression("^[A-Za-z]{3}$", ErrorMessage = "Enter a valid three-letter ISO currency code.")]
    [Display(Name = "Currency code")]
    public string CurrencyCode { get; set; } = string.Empty;

    [Range(1, 3650)]
    [Display(Name = "Duration (days)")]
    public int DurationDays { get; set; } = 30;

    [Display(Name = "Available for sale")]
    public bool IsActive { get; set; }

    [Range(0, 100000)]
    [Display(Name = "Member ticket quota")]
    public int MemberTicketQuota { get; set; }

    [Range(0, 100000)]
    [Display(Name = "Electronic ticket quota")]
    public int ElectronicTicketQuota { get; set; }

    [Range(typeof(decimal), "0", "99999.999")]
    [Display(Name = "Loyalty points per currency unit")]
    public decimal LoyaltyPointsPerCurrency { get; set; }

    [Range(0, 1000)]
    [Display(Name = "Maximum guests per visit")]
    public int MaxGuestsPerVisit { get; set; }

    [Range(1, 100)]
    [Display(Name = "Maximum bookings per day")]
    public int MaxBookingsPerDay { get; set; }
}

public sealed record MembershipPackageListItem(
    int Id, string Name, string Category, decimal Fee, string? CurrencyCode, int DurationDays,
    bool IsActive, bool IsTest, int MemberTicketQuota, int ElectronicTicketQuota,
    decimal LoyaltyPointsPerCurrency, int MaxGuestsPerVisit, int MaxBookingsPerDay);
