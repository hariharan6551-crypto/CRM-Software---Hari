namespace CrmApp.Models;
public sealed class ReportsPageViewModel
{
 public DateOnly FromDate {get;init;}
 public DateOnly ToDate {get;init;}
 public Guid? VenueId {get;init;}
 public IReadOnlyList<ReportVenueOption> Venues {get;init;}=[];
 public long PosOrders {get;init;}
 public long RefundedOrders {get;init;}
 public IReadOnlyList<ReportCurrencySummary> PosTotals {get;init;}=[];
 public long NewMembers {get;init;}
 public long LowStockItems {get;init;}
 public long StaffShifts {get;init;}
 public decimal StaffHours {get;init;}
 public IReadOnlyList<FinanceCurrencyTotal> PaidExpenses {get;init;}=[];
}
public sealed record ReportVenueOption(Guid Id,string Name);
public sealed record ReportCurrencySummary(string Currency,long PaidOrders,decimal PaidSales,long RefundedOrders,decimal RefundAmount);