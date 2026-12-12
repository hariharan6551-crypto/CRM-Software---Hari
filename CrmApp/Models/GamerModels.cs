using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class GamerRecord
{
    public long GamerId { get; set; }
    public string GamerName { get; set; } = string.Empty;
    public string MemberCode { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string Pincode { get; set; } = string.Empty;
    public string LocationOfGamer { get; set; } = string.Empty;
    public string GamerPassCard { get; set; } = string.Empty;
    public DateTime CardCreatedDate { get; set; }
    public DateTime RenewalDate { get; set; }
    public string GamingTierLevel { get; set; } = string.Empty;
    public int TotalPoint { get; set; }
    public int TotalTickets { get; set; }
    public int TotalETickets { get; set; }
    public decimal TotalWinningFromDraw { get; set; }
    public bool EnableSms { get; set; }
    public bool EnableEmail { get; set; }
    public bool EnableSendPush { get; set; }
    public bool EnableDoorAccess { get; set; }
    public string ApprovedByWhom { get; set; } = string.Empty;
    public DateTime BirthdayMonth { get; set; }
    public string NextTierLevel { get; set; } = string.Empty;
    public int PackageId { get; set; }
    public string RecordStatus { get; set; } = "TEST";
}

public sealed class GamerPage
{
    public IReadOnlyList<GamerRecord> Items { get; init; } = [];
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    public long TotalCount { get; init; }
    public int TotalPages => (int)Math.Max(1, Math.Ceiling(TotalCount / (double)PageSize));
    public string? Search { get; init; }
    public string? City { get; init; }
    public string? Tier { get; init; }
    public DateTime? RenewalBefore { get; init; }
    public IReadOnlyList<string> Cities { get; init; } = [];
}

public class GamerMutationModel
{
    [Required]
    public long GamerId { get; set; }

    [Required]
    [StringLength(120)]
    public string ApprovedBy { get; set; } = "TEST-APPROVER-HARIDHANU";

    [Required]
    [StringLength(100)]
    public string IdempotencyKey { get; set; } = string.Empty;
}

public sealed class GamerRenewalModel : GamerMutationModel
{
    [Required]
    [DataType(DataType.Date)]
    public DateTime RenewalDate { get; set; }
}

public sealed class GamerPointsModel : GamerMutationModel
{
    [Range(-100000, 100000)]
    public int PointsChange { get; set; }
}

public sealed class GamerPreferencesModel : GamerMutationModel
{
    public bool EnableSms { get; set; }
    public bool EnableEmail { get; set; }
    public bool EnableSendPush { get; set; }
    public bool EnableDoorAccess { get; set; }
}

public sealed class GamerTicketsModel : GamerMutationModel
{
    [Range(-100000, 100000)]
    public int TicketChange { get; set; }

    [Range(-100000, 100000)]
    public int ETicketChange { get; set; }
}
