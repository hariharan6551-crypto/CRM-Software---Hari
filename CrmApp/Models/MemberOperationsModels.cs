using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed record MembershipPackageOption(int Id, string Name, string Category, decimal Fee, string CurrencyCode, int DurationDays);
public sealed record RewardOption(Guid Id, string Name, int PointsCost);
public sealed record MemberPaymentRecord(Guid Id, string Reference, string Type, decimal Amount, string? CurrencyCode, string Status, string Method, DateTimeOffset CreatedAt);
public sealed record MemberLedgerRecord(string Reason, string Operation, int Quantity, bool IsElectronic, DateTimeOffset CreatedAt);
public sealed record MemberPointsRecord(int Change, string Reason, DateTimeOffset CreatedAt);

public sealed class MemberOperationsViewModel
{
    public Guid MemberId { get; init; }
    public string MemberName { get; init; } = string.Empty;
    public string MemberNumber { get; init; } = string.Empty;
    public string MemberStatus { get; init; } = string.Empty;
    public string? MembershipCategory { get; init; }
    public DateTimeOffset? MembershipExpiresAt { get; init; }
    public IReadOnlyList<MembershipPackageOption> Packages { get; init; } = [];
    public IReadOnlyList<RewardOption> Rewards { get; init; } = [];
    public IReadOnlyList<MemberPaymentRecord> Payments { get; init; } = [];
    public IReadOnlyList<MemberLedgerRecord> TicketLedger { get; init; } = [];
    public IReadOnlyList<MemberPointsRecord> PointsLedger { get; init; } = [];
    public int LoyaltyBalance { get; init; }
    public long TicketBalance { get; init; }
    public long ETicketBalance { get; init; }
}

public sealed class MembershipRenewalInput
{
    [Required]
    public Guid MemberId { get; set; }

    [Range(1, int.MaxValue)]
    public int PackageId { get; set; }

    [Required, StringLength(40)]
    public string PaymentMethod { get; set; } = "Manual";

    [Required]
    public Guid IdempotencyKey { get; set; }
}

public sealed class MemberLoyaltyAdjustmentInput
{
    [Required]
    public Guid MemberId { get; set; }

    [Range(-100000, 100000)]
    public int PointsChange { get; set; }

    [Required, StringLength(160)]
    public string Reason { get; set; } = string.Empty;

    [Required]
    public Guid IdempotencyKey { get; set; }
}

public sealed class MemberRewardRedemptionInput
{
    [Required]
    public Guid MemberId { get; set; }

    [Required]
    public Guid RewardId { get; set; }

    [Required]
    public Guid IdempotencyKey { get; set; }
}

public sealed class MemberTicketLedgerInput
{
    [Required]
    public Guid MemberId { get; set; }

    [Range(1, 100000)]
    public int Quantity { get; set; }

    [Required, StringLength(12)]
    public string Operation { get; set; } = "Earned";

    [Required, StringLength(160)]
    public string Reason { get; set; } = string.Empty;

    public bool IsElectronic { get; set; }

    [Required]
    public Guid IdempotencyKey { get; set; }
}
