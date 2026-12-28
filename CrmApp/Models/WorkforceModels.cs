using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class WorkforcePageViewModel
{
    public IReadOnlyList<WorkforceVenueOption> Venues { get; init; } = [];
    public IReadOnlyList<WorkforceStaffOption> Staff { get; init; } = [];
    public IReadOnlyList<WorkforceAttendanceRow> Attendance { get; init; } = [];
    public IReadOnlyList<WorkforceShiftRow> Shifts { get; init; } = [];
    public IReadOnlyList<WorkforceTaskRow> Tasks { get; init; } = [];
    public IReadOnlyList<WorkforcePerformanceRow> Performance { get; init; } = [];
    public bool IsCheckedIn { get; init; }
    public long OpenTasks { get; init; }
    public long OverdueTasks { get; init; }
    public long StaffOnSite { get; init; }
}

public sealed record WorkforceVenueOption(Guid Id, string Name);
public sealed record WorkforceStaffOption(Guid Id, string Name, string Email);
public sealed record WorkforceAttendanceRow(Guid Id, string StaffName, string Venue, DateTimeOffset CheckInAt, DateTimeOffset? CheckOutAt, string? Notes);
public sealed record WorkforceShiftRow(Guid Id, string StaffName, string Venue, string RoleTitle, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Status);
public sealed record WorkforceTaskRow(Guid Id, string AssignedTo, string Venue, string Title, string Priority, string Status, DateTimeOffset? DueAt);
public sealed record WorkforcePerformanceRow(string StaffName, long Shifts, decimal HoursLogged, long TasksCompleted, long OverdueTasks);

public sealed class WorkforceShiftInput
{
    [Required] public Guid VenueId { get; set; }
    [Required] public Guid StaffUserId { get; set; }
    [Required, StringLength(100)] public string RoleTitle { get; set; } = string.Empty;
    [Required] public DateTimeOffset StartsAt { get; set; }
    [Required] public DateTimeOffset EndsAt { get; set; }
    [StringLength(500)] public string? Notes { get; set; }
}

public sealed class WorkforceTaskInput
{
    [Required] public Guid VenueId { get; set; }
    [Required] public Guid AssignedToUserId { get; set; }
    [Required, StringLength(160)] public string Title { get; set; } = string.Empty;
    [StringLength(2000)] public string? Description { get; set; }
    [Required] public string Priority { get; set; } = "Normal";
    public DateTimeOffset? DueAt { get; set; }
}

public sealed class WorkforceTaskStatusInput
{
    [Required] public Guid Id { get; set; }
    [Required] public string Status { get; set; } = "Open";
}
