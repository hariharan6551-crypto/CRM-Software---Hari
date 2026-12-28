using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class PosPageViewModel
{
 public IReadOnlyList<PosVenueOption> Venues {get;init;}=[];
 public IReadOnlyList<PosItemOption> Items {get;init;}=[];
 public IReadOnlyList<PosMemberOption> Members {get;init;}=[];
 public IReadOnlyList<PosOrderRow> RecentOrders {get;init;}=[];
 public long TodayOrderCount {get;init;}
}
public sealed record PosVenueOption(Guid Id,string Name);
public sealed record PosItemOption(Guid Id,Guid VenueId,string Venue,string Sku,string Name,decimal Price,decimal Stock);
public sealed record PosMemberOption(Guid Id,string Name,string MemberNumber);
public sealed record PosOrderRow(Guid Id,string OrderNumber,string Venue,string? MemberName,decimal Total,string Currency,string PaymentMethod,DateTimeOffset PaidAt);
public sealed class PosOrderInput
{
 [Required] public Guid VenueId {get;set;}
 public Guid? MemberId {get;set;}
 [Required,StringLength(3,MinimumLength=3)] public string CurrencyCode {get;set;}="INR";
 [Required] public string PaymentMethod {get;set;}="Cash";
 [Required] public List<PosOrderLineInput> Items {get;set;}=[];
}
public sealed class PosOrderLineInput
{
 [Required] public Guid ItemId {get;set;}
 [Range(typeof(decimal),"0.001","999999999")] public decimal Quantity {get;set;}
}
public sealed class PosReceiptViewModel
{
 public Guid Id {get;init;}
 public string OrderNumber {get;init;}=string.Empty;
 public string Venue {get;init;}=string.Empty;
 public string? MemberName {get;init;}
 public string Currency {get;init;}=string.Empty;
 public string PaymentMethod {get;init;}=string.Empty;
 public decimal Subtotal {get;init;}
 public decimal Total {get;init;}
 public DateTimeOffset PaidAt {get;init;}
 public string Status {get;init;}="Paid";
 public string? RefundReason {get;init;}
 public IReadOnlyList<PosReceiptLine> Lines {get;init;}=[];
}
public sealed record PosReceiptLine(string Name,string Sku,decimal Quantity,decimal UnitPrice,decimal Total);

public sealed class PosRefundInput { [Required] public Guid OrderId {get;set;} [Required,StringLength(500)] public string Reason {get;set;}=string.Empty; public bool RestockItems {get;set;}=true; }