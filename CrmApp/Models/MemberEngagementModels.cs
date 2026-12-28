using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class MemberEngagementPageViewModel
{
    public IReadOnlyList<MemberOption> Members { get; init; } = [];
    public IReadOnlyList<MemberInteractionRow> Interactions { get; init; } = [];
    public IReadOnlyList<MemberFollowUpRow> FollowUps { get; init; } = [];
    public IReadOnlyList<MemberBirthdayRow> Birthdays { get; init; } = [];
}
public sealed record MemberOption(Guid Id,string Name,string MemberNumber);
public sealed record MemberInteractionRow(Guid Id,string MemberName,string MemberNumber,string StaffName,string Type,string Subject,string? Notes,DateTimeOffset OccurredAt,DateTimeOffset? FollowUpAt,string FollowUpStatus);
public sealed record MemberFollowUpRow(Guid Id,string MemberName,string MemberNumber,string Subject,string Type,DateTimeOffset FollowUpAt,string StaffName);
public sealed record MemberBirthdayRow(Guid Id,string MemberName,string MemberNumber,DateOnly Birthday,DateOnly NextBirthday,int DaysUntil);

public sealed class MemberInteractionInput
{
    [Required] public Guid MemberId { get; set; }
    [Required] public string InteractionType { get; set; } = "Call";
    [Required,StringLength(160)] public string Subject { get; set; } = string.Empty;
    [StringLength(3000)] public string? Notes { get; set; }
    public DateTimeOffset? FollowUpAt { get; set; }
}
public sealed class MemberFollowUpUpdateInput
{
    [Required] public Guid Id { get; set; }
    [Required] public string Status { get; set; } = "Completed";
}
