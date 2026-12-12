namespace CrmApp.Models;

public sealed class DashboardViewModel
{
    public long TotalMembers { get; init; }
    public long ActiveMembers { get; init; }
    public long ExpiringMembers { get; init; }
    public long ExpiredMembers { get; init; }
    public IReadOnlyList<CurrencyRevenueSummary> RevenueByCurrency { get; init; } = [];
    public long CompletedPaymentsMissingCurrency { get; init; }
    public long GamingSessionsToday { get; init; }
    public long LoyaltyPointsIssued { get; init; }
    public long MachinesOnline { get; init; }
    public long MachinesInUse { get; init; }
    public long MachinesMaintenance { get; init; }
    public long MachinesOffline { get; init; }
    public long SyntheticGamerCount { get; init; }
    public long SyntheticRenewalsNext30Days { get; init; }
    public bool CanViewMembers { get; init; }
    public bool CanViewMemberships { get; init; }
    public bool CanViewFinancialData { get; init; }
    public bool CanViewGaming { get; init; }
    public bool CanViewRewards { get; init; }
    public bool CanViewEvents { get; init; }
    public DateTimeOffset LastUpdatedUtc { get; init; }
    public IReadOnlyList<DashboardTransaction> RecentTransactions { get; init; } = [];
    public IReadOnlyList<ModuleRecord> UpcomingEvents { get; init; } = [];
}

public sealed record CurrencyRevenueSummary(string CurrencyCode, decimal RevenueToday, decimal RevenueThisMonth);

public sealed record DashboardTransaction(
    DateTimeOffset CreatedAt,
    string MemberName,
    string Type,
    decimal Amount,
    string? CurrencyCode,
    string Status);
