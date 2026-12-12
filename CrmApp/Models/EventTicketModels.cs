using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class ClubEventInput
{
    public Guid? Id { get; set; }

    [Required, StringLength(160, MinimumLength = 3)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(80)]
    public string Category { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    [Required, StringLength(160)]
    public string Venue { get; set; } = string.Empty;

    [Required]
    public DateTimeOffset ScheduledAt { get; set; } = DateTimeOffset.Now.AddDays(1);

    [Range(1, 100000)]
    public int Capacity { get; set; } = 1;

    [Range(typeof(decimal), "0", "999999999")]
    public decimal Price { get; set; }

    [Required, StringLength(3, MinimumLength = 3)]
    public string CurrencyCode { get; set; } = "INR";

    [Required]
    public string Status { get; set; } = "Scheduled";
}

public sealed class ClubEventRow
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string? Description { get; init; }
    public string Venue { get; init; } = string.Empty;
    public DateTimeOffset? ScheduledAt { get; init; }
    public int Capacity { get; init; }
    public decimal Price { get; init; }
    public string CurrencyCode { get; init; } = "INR";
    public string Status { get; init; } = string.Empty;
    public int TicketCount { get; init; }
    public int CheckedInCount { get; init; }
}

public sealed class EventTicketRow
{
    public Guid Id { get; init; }
    public string TicketNumber { get; init; } = string.Empty;
    public string MemberName { get; init; } = string.Empty;
    public string MemberCode { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public decimal Price { get; init; }
    public string CurrencyCode { get; init; } = string.Empty;
    public string? PaymentStatus { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CheckedInAt { get; init; }
}

public sealed class EventMemberOption
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string MemberCode { get; init; } = string.Empty;
}

public sealed class EventDetailsViewModel
{
    public ClubEventRow Event { get; init; } = new();
    public IReadOnlyList<EventTicketRow> Tickets { get; init; } = [];
    public IReadOnlyList<EventMemberOption> Members { get; init; } = [];
    public bool CanSelectMembers { get; init; }
}

public sealed class IssueEventTicketInput
{
    [Required]
    public Guid EventId { get; set; }

    [Required]
    public Guid MemberId { get; set; }

    [Required, StringLength(90, MinimumLength = 16)]
    public string IdempotencyKey { get; set; } = Guid.NewGuid().ToString("N");
}

public sealed class EventTicketViewModel
{
    public Guid Id { get; init; }
    public Guid EventId { get; init; }
    public string TicketNumber { get; init; } = string.Empty;
    public string EventName { get; init; } = string.Empty;
    public string MemberName { get; init; } = string.Empty;
    public string MemberCode { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public decimal Price { get; init; }
    public string CurrencyCode { get; init; } = string.Empty;
    public string? PaymentStatus { get; init; }
    public DateTimeOffset? EventAt { get; init; }
    public string Venue { get; init; } = string.Empty;
    public DateTimeOffset? CheckedInAt { get; init; }
    public string QrToken { get; init; } = string.Empty;
}
