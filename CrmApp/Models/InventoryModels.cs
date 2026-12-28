using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class InventoryPageViewModel
{
 public IReadOnlyList<InventoryVenueOption> Venues {get;init;}=[];
 public IReadOnlyList<InventoryItemRow> Items {get;init;}=[];
 public IReadOnlyList<InventoryMovementRow> Movements {get;init;}=[];
 public long LowStockCount {get;init;}
}
public sealed record InventoryVenueOption(Guid Id,string Name);
public sealed record InventoryItemRow(Guid Id,Guid VenueId,string Venue,string Sku,string Name,string Category,string Unit,decimal SalePrice,decimal CostPrice,decimal QuantityOnHand,decimal ReorderLevel,bool IsActive);
public sealed record InventoryMovementRow(string ItemName,string Venue,string Type,decimal QuantityChange,string Reason,string StaffName,DateTimeOffset CreatedAt);
public sealed class InventoryItemInput
{
 [Required] public Guid VenueId {get;set;}
 [Required,StringLength(60)] public string Sku {get;set;}=string.Empty;
 [Required,StringLength(160)] public string Name {get;set;}=string.Empty;
 [Required] public string Category {get;set;}="Other";
 [Required,StringLength(24)] public string Unit {get;set;}="each";
 [Range(typeof(decimal),"0","999999999")] public decimal SalePrice {get;set;}
 [Range(typeof(decimal),"0","999999999")] public decimal CostPrice {get;set;}
 [Range(typeof(decimal),"0","999999999")] public decimal ReorderLevel {get;set;}
}
public sealed class InventoryStockInput
{
 [Required] public Guid ItemId {get;set;}
 [Required] public string MovementType {get;set;}="StockIn";
 [Range(typeof(decimal),"0.001","999999999")] public decimal Quantity {get;set;}
 [Range(typeof(decimal),"0","999999999")] public decimal? UnitCost {get;set;}
 [Required,StringLength(300)] public string Reason {get;set;}=string.Empty;
 [StringLength(100)] public string? Reference {get;set;}
}
