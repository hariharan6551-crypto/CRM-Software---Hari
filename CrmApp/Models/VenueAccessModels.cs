using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class VenueEntryInput
{
    [Required, StringLength(120)]
    public string Venue { get; set; } = string.Empty;

    [Required, StringLength(24)]
    public string AccessType { get; set; } = "Member";

    [StringLength(24)]
    [Display(Name = "Member number")]
    public string? MemberNumber { get; set; }

    [StringLength(24)]
    [Display(Name = "Host member number")]
    public string? HostMemberNumber { get; set; }

    [StringLength(120)]
    [Display(Name = "Visitor name")]
    public string? PersonName { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }
}

public sealed class VenueCapacityInput
{
    [Required, StringLength(120)]
    public string Venue { get; set; } = string.Empty;

    [Range(1, 100000)]
    public int Capacity { get; set; }
}

public sealed record VenueOccupancyRow(
    Guid VenueId,
    string Venue,
    int? Capacity,
    long CurrentOccupancy,
    long VisitorsToday,
    decimal? OccupancyPercent);

public sealed record VenueEntryRow(
    Guid Id,
    string Venue,
    string PersonName,
    string AccessType,
    string? MemberNumber,
    DateTimeOffset EnteredAt,
    string EnteredBy);

public sealed class VenueAccessPageViewModel
{
    public IReadOnlyList<VenueOccupancyRow> Venues { get; init; } = [];
    public IReadOnlyList<VenueEntryRow> ActiveEntries { get; init; } = [];
    public IReadOnlyList<string> AccessTypes { get; init; } = [];
    public bool CanCreateEntries { get; init; }
    public bool CanRecordExits { get; init; }
    public bool CanManageCapacity { get; init; }
    public string? SelectedVenue { get; init; }
}
