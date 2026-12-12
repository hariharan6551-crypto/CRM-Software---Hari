using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class UserVenueAccessModel
{
    [Required]
    public Guid UserId { get; set; }

    public string UserDisplayName { get; set; } = string.Empty;
    public string UserRoleName { get; set; } = string.Empty;
    public bool RestrictToSelectedVenues { get; set; }
    public List<Guid> AllowedVenueIds { get; set; } = [];
    public IReadOnlyList<ManagedVenue> Venues { get; set; } = [];
}
