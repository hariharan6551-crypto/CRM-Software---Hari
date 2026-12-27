using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class Contact
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, StringLength(100)]
    [Display(Name = "Full name")]
    public string Name { get; set; } = string.Empty;

    [EmailAddress, StringLength(200)]
    [Display(Name = "Email (optional)")]
    public string? Email { get; set; }

    [StringLength(100)]
    public string? Company { get; set; }

    [Required, RegularExpression(@"^\+?[0-9][0-9\s().-]{6,19}$", ErrorMessage = "Enter a valid mobile number with country code.")]
    [StringLength(24)]
    [Display(Name = "Mobile number")]
    public string? Phone { get; set; }

    [Required, StringLength(160)]
    [Display(Name = "Address line 1")]
    public string AddressLine1 { get; set; } = string.Empty;

    [StringLength(160)]
    [Display(Name = "Address line 2 (optional)")]
    public string? AddressLine2 { get; set; }

    [Required, StringLength(100)]
    public string City { get; set; } = string.Empty;

    [Required, StringLength(100)]
    [Display(Name = "State / province")]
    public string StateProvince { get; set; } = string.Empty;

    [Required, StringLength(20)]
    [Display(Name = "Postal code")]
    public string PostalCode { get; set; } = string.Empty;

    [Required, RegularExpression("^[A-Z]{2}$", ErrorMessage = "Enter the two-letter country code provided by the member.")]
    [Display(Name = "Country code (ISO 3166-1 alpha-2)")]
    public string CountryCode { get; set; } = string.Empty;

    [DataType(DataType.Date)]
    [Display(Name = "Birthday (optional)")]
    public DateOnly? Birthday { get; set; }

    [StringLength(40)]
    [Display(Name = "Gamer pass card (optional)")]
    public string? GamerPassCard { get; set; }

    [DataType(DataType.Date)]
    [Display(Name = "Card created date (optional)")]
    public DateOnly? CardCreatedDate { get; set; }

    public static IReadOnlyList<string> AllowedGamingTiers { get; } = ["Bronze", "Silver", "Gold", "Platinum", "VIP"];

    public static IReadOnlyList<string> AllowedMembershipStatuses { get; } =
        ["Active", "Inactive", "Suspended", "Self-Excluded", "Partial-Excluded"];

    [Required]
    [RegularExpression("^(Active|Inactive|Suspended|Self-Excluded|Partial-Excluded)$",
        ErrorMessage = "Select a valid membership status.")]
    [Display(Name = "Membership status")]
    public string MembershipStatus { get; set; } = "Inactive";

    [RegularExpression("^(Bronze|Silver|Gold|Platinum|VIP)?$", ErrorMessage = "Select a supported tier: Bronze, Silver, Gold, Platinum, or VIP.")]
    [Display(Name = "Verified gaming tier (optional)")]
    public string? GamingTier { get; set; }

    public bool EnableSms { get; set; }
    public bool EnableEmail { get; set; }
    public bool EnablePush { get; set; }
    public bool EnableDoorAccess { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }

    public string? MemberNumber { get; set; }
    public string? MembershipCategory { get; set; }
    public int LoyaltyPoints { get; set; }
    public long TotalTickets { get; set; }
    public long TotalETickets { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record MemberExportRecord(
    string MemberNumber,
    string FullName,
    string? Email,
    string? Company,
    string? Phone,
    string AddressLine1,
    string? AddressLine2,
    string City,
    string StateProvince,
    string? PostalCode,
    string CountryCode,
    DateOnly? Birthday,
    string? GamerPassCard,
    DateOnly? CardCreatedDate,
    string? GamingTier,
    bool EnableSms,
    bool EnableEmail,
    bool EnablePush,
    bool EnableDoorAccess,
    string? Notes,
    DateTimeOffset CreatedAt);
