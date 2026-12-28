using System.ComponentModel.DataAnnotations;
namespace CrmApp.Models;
public sealed class ProcurementPageViewModel
{
 public IReadOnlyList<ProcurementVenue> Venues {get;init;}=[];
 public IReadOnlyList<SupplierRow> Suppliers {get;init;}=[];
 public IReadOnlyList<ProcurementItemOption> Items {get;init;}=[];
 public IReadOnlyList<PurchaseOrderRow> Orders {get;init;}=[];
 public IReadOnlyList<PurchaseOrderLineRow> Lines {get;init;}=[];
}
public sealed record ProcurementVenue(Guid Id,string Name);
public sealed record SupplierRow(Guid Id,Guid VenueId,string Venue,string Code,string Name,string? Contact,string? Phone,string? Email,bool Active);
public sealed record ProcurementItemOption(Guid Id,Guid VenueId,string Venue,string Sku,string Name,decimal CostPrice,decimal Stock);
public sealed record PurchaseOrderRow(Guid Id,string Number,string Venue,string Supplier,string Status,DateOnly? ExpectedAt,decimal Subtotal,long LineCount,DateTimeOffset CreatedAt);
public sealed record PurchaseOrderLineRow(Guid Id,Guid OrderId,string Item,string Sku,decimal Ordered,decimal Received,decimal UnitCost,decimal LineTotal);
public sealed class SupplierInput
{
 [Required] public Guid VenueId {get;set;}
 [Required,StringLength(40)] public string Code {get;set;}=string.Empty;
 [Required,StringLength(160)] public string Name {get;set;}=string.Empty;
 [StringLength(120)] public string? ContactName {get;set;}
 [EmailAddress,StringLength(200)] public string? Email {get;set;}
 [StringLength(40)] public string? Phone {get;set;}
 [StringLength(1000)] public string? Address {get;set;}
 [StringLength(40)] public string? TaxRegistrationNumber {get;set;}
}
public sealed class PurchaseOrderInput
{
 [Required] public Guid VenueId {get;set;}
 [Required] public Guid SupplierId {get;set;}
 public DateOnly? ExpectedAt {get;set;}
 [StringLength(1000)] public string? Notes {get;set;}
}
public sealed class PurchaseOrderLineInput
{
 [Required] public Guid OrderId {get;set;}
 [Required] public Guid ItemId {get;set;}
 [Range(typeof(decimal),"0.001","999999999")] public decimal Quantity {get;set;}
 [Range(typeof(decimal),"0","999999999")] public decimal UnitCost {get;set;}
}
public sealed class PurchaseOrderReceiveInput
{
 [Required] public Guid OrderId {get;set;}
 [StringLength(80)] public string? SupplierInvoiceNumber {get;set;}
}