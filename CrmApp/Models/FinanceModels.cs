using System.ComponentModel.DataAnnotations;
namespace CrmApp.Models;
public sealed class FinancePageViewModel
{
 public IReadOnlyList<FinanceCurrencyTotal> Revenue {get;init;}=[];
 public IReadOnlyList<FinanceCurrencyTotal> Expenses {get;init;}=[];
 public IReadOnlyList<ExpenseRow> RecentExpenses {get;init;}=[];
 public IReadOnlyList<FinanceTransactionRow> RecentTransactions {get;init;}=[];
}
public sealed record FinanceCurrencyTotal(string Currency,decimal Amount);
public sealed record ExpenseRow(Guid Id,string Number,string Venue,string Category,string Description,string Vendor,decimal Amount,string Currency,string Status,DateOnly ExpenseDate,string? Reference,DateTimeOffset CreatedAt);
public sealed record FinanceTransactionRow(string Reference,string Type,string? Member,decimal Amount,string Currency,string Status,string Method,DateTimeOffset CreatedAt);
public sealed class ExpenseInput
{
 [Required,StringLength(60)] public string Category {get;set;}=string.Empty;
 [Required,StringLength(240)] public string Description {get;set;}=string.Empty;
 [Required,StringLength(160)] public string Vendor {get;set;}=string.Empty;
 [Range(typeof(decimal),"0.01","999999999")] public decimal Amount {get;set;}
 [Required,StringLength(3,MinimumLength=3)] public string CurrencyCode {get;set;}="INR";
 [Required] public string PaymentMethod {get;set;}="Bank Transfer";
 [Required] public Guid VenueId {get;set;}
 public DateOnly ExpenseDate {get;set;}=DateOnly.FromDateTime(DateTime.Today);
 [StringLength(100)] public string? Reference {get;set;}
}
public sealed record FinanceVenueOption(Guid Id,string Name);
