using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class InventoryStore(NpgsqlDataSource dataSource)
{
 private static readonly string[] Categories=["Food","Beverage","Merchandise","Gaming Accessory","Consumable","Other"];
 private static readonly string[] MovementTypes=["StockIn","StockOut","Adjustment"];

 public async Task<InventoryPageViewModel> GetPageAsync(VenueAccessScope scope,CancellationToken cancellationToken)
 {
  await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
  var venues=new List<InventoryVenueOption>();
  await using(var cmd=new NpgsqlCommand("SELECT id,name FROM clubcrm.venues WHERE is_active AND (NOT @restricted OR name=ANY(@venues)) ORDER BY name",connection))
  {AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(cancellationToken);while(await rd.ReadAsync(cancellationToken))venues.Add(new(rd.GetGuid(0),rd.GetString(1)));}
  var items=new List<InventoryItemRow>();
  long low=0;
  await using(var cmd=new NpgsqlCommand("""
   SELECT i.id,i.venue_id,v.name,i.sku,i.name,i.category,i.unit,i.sale_price,i.cost_price,i.quantity_on_hand,i.reorder_level,i.is_active,
    count(*) FILTER(WHERE i.is_active AND i.quantity_on_hand<=i.reorder_level) OVER()
   FROM clubcrm.inventory_items i JOIN clubcrm.venues v ON v.id=i.venue_id
   WHERE NOT @restricted OR v.name=ANY(@venues)
   ORDER BY i.is_active DESC,(i.quantity_on_hand<=i.reorder_level) DESC,v.name,i.name;
   """,connection))
  {AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(cancellationToken);while(await rd.ReadAsync(cancellationToken)){low=rd.GetInt64(12);items.Add(new(rd.GetGuid(0),rd.GetGuid(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetString(5),rd.GetString(6),rd.GetDecimal(7),rd.GetDecimal(8),rd.GetDecimal(9),rd.GetDecimal(10),rd.GetBoolean(11)));}}
  var movements=new List<InventoryMovementRow>();
  await using(var cmd=new NpgsqlCommand("""
   SELECT i.name,v.name,m.movement_type,m.quantity_change,m.reason,u.display_name,m.created_at
   FROM clubcrm.inventory_movements m JOIN clubcrm.inventory_items i ON i.id=m.item_id
   JOIN clubcrm.venues v ON v.id=i.venue_id JOIN clubcrm.users u ON u.id=m.created_by_user_id
   WHERE NOT @restricted OR v.name=ANY(@venues)
   ORDER BY m.created_at DESC LIMIT 100;
   """,connection))
  {AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(cancellationToken);while(await rd.ReadAsync(cancellationToken))movements.Add(new(rd.GetString(0),rd.GetString(1),rd.GetString(2),rd.GetDecimal(3),rd.GetString(4),rd.GetString(5),rd.GetFieldValue<DateTimeOffset>(6)));}
  return new InventoryPageViewModel{Venues=venues,Items=items,Movements=movements,LowStockCount=low};
 }

 public async Task AddItemAsync(InventoryItemInput input,Guid actorId,VenueAccessScope scope,CancellationToken cancellationToken)
 {
  if(!Categories.Contains(input.Category,StringComparer.Ordinal))throw new InvalidOperationException("Choose a valid inventory category.");
  await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
  await using var cmd=new NpgsqlCommand("""
   INSERT INTO clubcrm.inventory_items(venue_id,sku,name,category,unit,sale_price,cost_price,reorder_level,created_by_user_id)
   SELECT v.id,@sku,@name,@category,@unit,@sale,@cost,@reorder,@actor FROM clubcrm.venues v
   WHERE v.id=@venue AND v.is_active AND (NOT @restricted OR v.name=ANY(@venues));
   """,connection);
  cmd.Parameters.AddWithValue("venue",input.VenueId);cmd.Parameters.AddWithValue("sku",input.Sku.Trim());cmd.Parameters.AddWithValue("name",input.Name.Trim());
  cmd.Parameters.AddWithValue("category",input.Category);cmd.Parameters.AddWithValue("unit",input.Unit.Trim());cmd.Parameters.AddWithValue("sale",input.SalePrice);
  cmd.Parameters.AddWithValue("cost",input.CostPrice);cmd.Parameters.AddWithValue("reorder",input.ReorderLevel);cmd.Parameters.AddWithValue("actor",actorId);AddScope(cmd,scope);
  try{if(await cmd.ExecuteNonQueryAsync(cancellationToken)!=1)throw new InvalidOperationException("Select an active venue within your assigned access.");}
  catch(PostgresException ex) when(ex.SqlState=="23505"){throw new InvalidOperationException("That SKU already exists at this venue.");}
 }

 public async Task AdjustStockAsync(InventoryStockInput input,Guid actorId,VenueAccessScope scope,CancellationToken cancellationToken)
 {
  if(!MovementTypes.Contains(input.MovementType,StringComparer.Ordinal))throw new InvalidOperationException("Choose a valid stock movement.");
  if(input.Quantity<=0)throw new InvalidOperationException("Quantity must be greater than zero.");
  var delta=input.MovementType=="StockIn"?input.Quantity:input.MovementType=="StockOut"?-input.Quantity:input.Quantity;
  await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
  await using var tx=await connection.BeginTransactionAsync(cancellationToken);
  await using(var update=new NpgsqlCommand("""
   UPDATE clubcrm.inventory_items i SET quantity_on_hand=i.quantity_on_hand+@delta,updated_at=now()
   FROM clubcrm.venues v WHERE i.id=@id AND i.venue_id=v.id AND i.is_active
    AND (NOT @restricted OR v.name=ANY(@venues))
    AND i.quantity_on_hand+@delta>=0;
   """,connection,tx))
  {
   update.Parameters.AddWithValue("delta",delta);update.Parameters.AddWithValue("id",input.ItemId);AddScope(update,scope);
   if(await update.ExecuteNonQueryAsync(cancellationToken)!=1)throw new InvalidOperationException("Item not found in your venue scope or stock-out would make stock negative.");
  }
  await using(var insert=new NpgsqlCommand("""
   INSERT INTO clubcrm.inventory_movements(item_id,movement_type,quantity_change,unit_cost,reason,reference,created_by_user_id)
   VALUES(@id,@type,@delta,@cost,@reason,@reference,@actor);
   """,connection,tx))
  {
   insert.Parameters.AddWithValue("id",input.ItemId);insert.Parameters.AddWithValue("type",input.MovementType);
   insert.Parameters.AddWithValue("delta",delta);insert.Parameters.AddWithValue("cost",(object?)input.UnitCost??DBNull.Value);
   insert.Parameters.AddWithValue("reason",input.Reason.Trim());insert.Parameters.AddWithValue("reference",(object?)input.Reference?.Trim()??DBNull.Value);
   insert.Parameters.AddWithValue("actor",actorId);await insert.ExecuteNonQueryAsync(cancellationToken);
  }
  await tx.CommitAsync(cancellationToken);
 }
 private static void AddScope(NpgsqlCommand cmd,VenueAccessScope scope){cmd.Parameters.AddWithValue("restricted",scope.IsRestricted);cmd.Parameters.AddWithValue("venues",scope.AllowedVenueNames.ToArray());}
}
