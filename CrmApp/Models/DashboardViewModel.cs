namespace CrmApp.Models;

public sealed class DashboardViewModel
{
    public long TotalMembers { get; init; }
    public long TestMembers { get; init; }
    public long ActiveMembers { get; init; }
    public long ExpiringMembers { get; init; }
    public long ExpiredMembers { get; init; }
    public IReadOnlyList<CurrencyRevenueSummary> RevenueByCurrency { get; init; } = [];
    public long CompletedPaymentsMissingCurrency { get; init; }
    public IReadOnlyList<DashboardDayCount> CompletedPaymentsByDay { get; init; } = [];
    public IReadOnlyList<DashboardDayCount> GamingSessionsByDay { get; init; } = [];
    public IReadOnlyList<DashboardCategoryCount> MembershipStatusBreakdown { get; init; } = [];
    public long GamingSessionsToday { get; init; }
    public long LoyaltyPointsIssued { get; init; }
    public long MachinesOnline { get; init; }
    public long MachinesInUse { get; init; }
    public long MachinesMaintenance { get; init; }
    public long MachinesOffline { get; init; }
    public long VisitorsToday { get; init; }
    public IReadOnlyList<DashboardVenueOccupancy> VenueOccupancy { get; init; } = [];
    public bool CanViewVenueAccess { get; init; }
    public bool CanViewMembers { get; init; }
    public bool CanViewMemberships { get; init; }
    public bool CanViewFinancialData { get; init; }
    public bool CanViewGaming { get; init; }
    public bool CanViewRewards { get; init; }
    public bool CanViewEvents { get; init; }
    public bool CanViewCampaigns { get; init; }
    public bool CanViewPromotions { get; init; }
    public long TotalCampaigns { get; init; }
    public long PublishedCampaigns { get; init; }
    public long TotalPromotions { get; init; }
    public long ActivePromotions { get; init; }
    public IReadOnlyList<DashboardModuleRecordSummary> ModuleRecordSummaries { get; init; } = [];
    public DateTimeOffset LastUpdatedUtc { get; init; }
    public IReadOnlyList<DashboardTransaction> RecentTransactions { get; init; } = [];
    public IReadOnlyList<ModuleRecord> UpcomingEvents { get; init; } = [];
}

public sealed record CurrencyRevenueSummary(string CurrencyCode, decimal RevenueToday, decimal RevenueThisMonth);

public sealed record DashboardDayCount(DateOnly Date, long Count);

public sealed record DashboardCategoryCount(string Category, long Count);

public sealed record DashboardVenueOccupancy(string Venue, int? Capacity, long CurrentOccupancy,
    long VisitorsToday, decimal? OccupancyPercent);

public sealed record DashboardMarketingSummary(long TotalCampaigns, long PublishedCampaigns,
    long TotalPromotions, long ActivePromotions);

public sealed record DashboardTransaction(
    DateTimeOffset CreatedAt,
    string MemberName,
    string Type,
    decimal Amount,
    string? CurrencyCode,
    string Status);

public sealed record DashboardModuleRecordSummary(string ModuleSlug, long Count);
