using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class SupportTicketInput
{
    [Required, StringLength(120)]
    [Display(Name = "Customer name")]
    public string CustomerName { get; set; } = string.Empty;

    [EmailAddress, StringLength(200)]
    [Display(Name = "Customer email")]
    public string? CustomerEmail { get; set; }

    [Required, StringLength(60)]
    public string Category { get; set; } = "General";

    [Required, StringLength(160)]
    public string Subject { get; set; } = string.Empty;

    [Required, StringLength(3000, MinimumLength = 5)]
    public string Description { get; set; } = string.Empty;

    [Required, StringLength(16)]
    public string Priority { get; set; } = "Normal";

    [Required, StringLength(120)]
    public string Venue { get; set; } = string.Empty;
}

public sealed class SupportTicketUpdateInput
{
    [Required]
    public Guid Id { get; set; }

    [Required, StringLength(20)]
    public string Status { get; set; } = string.Empty;

    public Guid? AssignedToUserId { get; set; }
}

public sealed class SupportCommentInput
{
    [Required]
    public Guid TicketId { get; set; }

    [Required, StringLength(3000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;
}

public sealed record SupportTicketSummary(
    Guid Id,
    string CustomerName,
    string? CustomerEmail,
    string Category,
    string Subject,
    string Priority,
    string Status,
    string Venue,
    string? Assignee,
    Guid? AssigneeId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record SupportTicketComment(string Author, string Body, DateTimeOffset CreatedAt);

public sealed record SupportStaffOption(Guid Id, string DisplayName);

public sealed class SupportTicketsPageViewModel
{
    public IReadOnlyList<SupportTicketSummary> Tickets { get; init; } = [];
    public IReadOnlyList<string> Venues { get; init; } = [];
    public string? Search { get; init; }
    public string? StatusFilter { get; init; }
    public long OpenCount { get; init; }
    public long UrgentCount { get; init; }
    public long WaitingCount { get; init; }
    public long ResolvedTodayCount { get; init; }
}

public sealed class SupportTicketDetailsViewModel
{
    public SupportTicketSummary Ticket { get; init; } = null!;
    public string Description { get; init; } = string.Empty;
    public IReadOnlyList<SupportTicketComment> Comments { get; init; } = [];
    public IReadOnlyList<SupportStaffOption> Staff { get; init; } = [];
    public IReadOnlyList<string> Statuses { get; init; } = [];
}
