using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class BookingInput
{
    [Required]
    public Guid MemberId { get; set; }

    [Required]
    public Guid MachineId { get; set; }

    [Required]
    public DateTimeOffset StartsAt { get; set; } = DateTimeOffset.Now.AddDays(1);

    [Range(15, 480)]
    public int DurationMinutes { get; set; } = 60;

    [StringLength(500)]
    public string? Notes { get; set; }

    [Required, StringLength(100, MinimumLength = 16)]
    public string IdempotencyKey { get; set; } = Guid.NewGuid().ToString("N");
}

public sealed class BookingRescheduleInput
{
    [Required]
    public Guid Id { get; set; }

    [Required]
    public DateTimeOffset StartsAt { get; set; }

    [Range(15, 480)]
    public int DurationMinutes { get; set; } = 60;
}

public sealed class GamingStationInput
{
    public Guid? Id { get; set; }

    [Required, StringLength(32)]
    public string MachineNumber { get; set; } = string.Empty;

    [Required, StringLength(120)]
    public string Name { get; set; } = string.Empty;

    [Required, StringLength(120)]
    public string Venue { get; set; } = string.Empty;

    [Range(typeof(decimal), "0", "99999999")]
    public decimal? HourlyRate { get; set; }

    [Required]
    public string Status { get; set; } = "Online";
}

public sealed class StartGamingSessionInput
{
    [Required]
    public Guid MemberId { get; set; }

    [Required]
    public Guid MachineId { get; set; }

    public Guid? BookingId { get; set; }
}

public sealed class BookingRow
{
    public Guid Id { get; init; }
    public Guid MemberId { get; init; }
    public string MemberName { get; init; } = string.Empty;
    public Guid MachineId { get; init; }
    public string MachineNumber { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string Venue { get; init; } = string.Empty;
    public DateTimeOffset StartsAt { get; init; }
    public DateTimeOffset EndsAt { get; init; }
    public string Status { get; init; } = string.Empty;
    public string? Notes { get; init; }
}

public sealed class GamingStationRow
{
    public Guid Id { get; init; }
    public string MachineNumber { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Venue { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public decimal? HourlyRate { get; init; }
}

public sealed class GamingSessionRow
{
    public Guid Id { get; init; }
    public Guid MemberId { get; init; }
    public string MemberName { get; init; } = string.Empty;
    public Guid? MachineId { get; init; }
    public string MachineNumber { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string Venue { get; init; } = string.Empty;
    public Guid? BookingId { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; init; }
    public string Status { get; init; } = string.Empty;
    public int PausedSeconds { get; init; }
    public decimal Amount { get; init; }
}

public sealed class BookingsPageViewModel
{
    public IReadOnlyList<BookingRow> Bookings { get; init; } = [];
    public IReadOnlyList<EventMemberOption> Members { get; init; } = [];
    public IReadOnlyList<GamingStationRow> Stations { get; init; } = [];
    public bool CanSelectMembers { get; init; }
}

public sealed class GamingSessionsPageViewModel
{
    public IReadOnlyList<GamingSessionRow> Sessions { get; init; } = [];
    public IReadOnlyList<BookingRow> ConfirmedBookings { get; init; } = [];
    public IReadOnlyList<EventMemberOption> Members { get; init; } = [];
    public IReadOnlyList<GamingStationRow> Stations { get; init; } = [];
    public bool CanSelectMembers { get; init; }
}
