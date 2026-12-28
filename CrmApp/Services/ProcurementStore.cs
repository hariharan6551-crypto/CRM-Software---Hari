using CrmApp.Models;
using Npgsql;
namespace CrmApp.Services;
public sealed class ProcurementStore(NpgsqlDataSource dataSource)
{
 public async Task<ProcurementPageViewModel> GetPageAsync(VenueAccessScope scope,CancellationToken ct)
 {
  await using var c=await dataSource.OpenConnectionAsync(ct);
  var venues=new List<ProcurementVenue>();
  await using(var q=new NpgsqlCommand("SELECT id,name FROM clubcrm.venues WHERE is_active AND (NOT @restricted OR name=ANY(@venues)) ORDER BY name",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))venues.Add(new(r.GetGuid(0),r.GetString(1)));}
  var suppliers=new List<SupplierRow>();
  await using(var q=new NpgsqlCommand("SELECT s.id,s.venue_id,v.name,s.supplier_code,s.name,s.contact_name,s.phone,s.email,s.is_active FROM clubcrm.suppliers s JOIN clubcrm.venues v ON v.id=s.venue_id WHERE NOT @restricted OR v.name=ANY(@venues) ORDER BY s.is_active DESC,s.name",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))suppliers.Add(new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6),r.IsDBNull(7)?null:r.GetString(7),r.GetBoolean(8)));}
  var items=new List<ProcurementItemOption>();
  await using(var q=new NpgsqlCommand("SELECT i.id,i.venue_id,v.name,i.sku,i.name,i.cost_price,i.quantity_on_hand FROM clubcrm.inventory_items i JOIN clubcrm.venues v ON v.id=i.venue_id WHERE i.is_active AND (NOT @restricted OR v.name=ANY(@venues)) ORDER BY v.name,i.name",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))items.Add(new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetDecimal(5),r.GetDecimal(6)));}
  var orders=new List<PurchaseOrderRow>();
  await using(var q=new NpgsqlCommand("SELECT p.id,p.order_number,v.name,s.name,p.status,p.expected_at,p.subtotal,(SELECT count(*) FROM clubcrm.purchase_order_items l WHERE l.purchase_order_id=p.id),p.created_at FROM clubcrm.purchase_orders p JOIN clubcrm.venues v ON v.id=p.venue_id JOIN clubcrm.suppliers s ON s.id=p.supplier_id WHERE NOT @restricted OR v.name=ANY(@venues) ORDER BY p.created_at DESC LIMIT 100",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))orders.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.IsDBNull(5)?null:DateOnly.FromDateTime(r.GetDateTime(5)),r.GetDecimal(6),r.GetInt64(7),r.GetFieldValue<DateTimeOffset>(8)));}
  var lines=new List<PurchaseOrderLineRow>();
  await using(var q=new NpgsqlCommand("SELECT l.id,l.purchase_order_id,l.item_name_snapshot,l.sku_snapshot,l.quantity_ordered,l.quantity_received,l.unit_cost,l.line_total FROM clubcrm.purchase_order_items l JOIN clubcrm.purchase_orders p ON p.id=l.purchase_order_id JOIN clubcrm.venues v ON v.id=p.venue_id WHERE p.status IN ('Draft','Ordered','PartiallyReceived') AND (NOT @restricted OR v.name=ANY(@venues)) ORDER BY p.created_at DESC,l.item_name_snapshot",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))lines.Add(new(r.GetGuid(0),r.GetGuid(1),r.GetString(2),r.GetString(3),r.GetDecimal(4),r.GetDecimal(5),r.GetDecimal(6),r.GetDecimal(7)));}
  return new(){Venues=venues,Suppliers=suppliers,Items=items,Orders=orders,Lines=lines};
 }
 public async Task AddSupplierAsync(SupplierInput x,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  await using var c=await dataSource.OpenConnectionAsync(ct);
  await using var q=new NpgsqlCommand("INSERT INTO clubcrm.suppliers(venue_id,supplier_code,name,contact_name,email,phone,address,tax_registration_number,created_by_user_id) SELECT v.id,@code,@name,@contact,@email,@phone,@address,@tax,@actor FROM clubcrm.venues v WHERE v.id=@venue AND v.is_active AND (NOT @restricted OR v.name=ANY(@venues))",c);
  q.Parameters.AddWithValue("venue",x.VenueId);q.Parameters.AddWithValue("code",x.Code.Trim());q.Parameters.AddWithValue("name",x.Name.Trim());q.Parameters.AddWithValue("contact",(object?)x.ContactName?.Trim()??DBNull.Value);q.Parameters.AddWithValue("email",(object?)x.Email?.Trim()??DBNull.Value);q.Parameters.AddWithValue("phone",(object?)x.Phone?.Trim()??DBNull.Value);q.Parameters.AddWithValue("address",(object?)x.Address?.Trim()??DBNull.Value);q.Parameters.AddWithValue("tax",(object?)x.TaxRegistrationNumber?.Trim()??DBNull.Value);q.Parameters.AddWithValue("actor",actor);Scope(q,scope);
  try{if(await q.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Choose a venue within your assigned access.");}catch(PostgresException e) when(e.SqlState=="23505"){throw new InvalidOperationException("That supplier code already exists at this venue.");}
 }
 public async Task CreateOrderAsync(PurchaseOrderInput x,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  await using var c=await dataSource.OpenConnectionAsync(ct);
  await using var q=new NpgsqlCommand("INSERT INTO clubcrm.purchase_orders(order_number,venue_id,supplier_id,expected_at,notes,created_by_user_id) SELECT 'PO-'||to_char(now(),'YYMMDD')||'-'||upper(substr(replace(gen_random_uuid()::text,'-',''),1,8)),v.id,s.id,@expected,@notes,@actor FROM clubcrm.venues v JOIN clubcrm.suppliers s ON s.id=@supplier AND s.venue_id=v.id AND s.is_active WHERE v.id=@venue AND v.is_active AND (NOT @restricted OR v.name=ANY(@venues))",c);
  q.Parameters.AddWithValue("venue",x.VenueId);q.Parameters.AddWithValue("supplier",x.SupplierId);q.Parameters.AddWithValue("expected",(object?)x.ExpectedAt??DBNull.Value);q.Parameters.AddWithValue("notes",(object?)x.Notes?.Trim()??DBNull.Value);q.Parameters.AddWithValue("actor",actor);Scope(q,scope);
  if(await q.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Supplier and venue must match an active venue in your access.");
 }
 public async Task AddLineAsync(PurchaseOrderLineInput x,VenueAccessScope scope,CancellationToken ct)
 {
  await using var c=await dataSource.OpenConnectionAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
  await using var q=new NpgsqlCommand("SELECT p.venue_id FROM clubcrm.purchase_orders p JOIN clubcrm.venues v ON v.id=p.venue_id WHERE p.id=@order AND p.status='Draft' AND (NOT @restricted OR v.name=ANY(@venues)) FOR UPDATE",c,tx);
  q.Parameters.AddWithValue("order",x.OrderId);Scope(q,scope);var result=await q.ExecuteScalarAsync(ct);if(result is not Guid venue)throw new InvalidOperationException("Draft order not found in your venue access.");
  await using var add=new NpgsqlCommand("INSERT INTO clubcrm.purchase_order_items(purchase_order_id,item_id,item_name_snapshot,sku_snapshot,quantity_ordered,unit_cost,line_total) SELECT @order,i.id,i.name,i.sku,@qty,@cost,round(@qty*@cost,2) FROM clubcrm.inventory_items i WHERE i.id=@item AND i.venue_id=@venue AND i.is_active ON CONFLICT(purchase_order_id,item_id) DO UPDATE SET quantity_ordered=clubcrm.purchase_order_items.quantity_ordered+EXCLUDED.quantity_ordered,unit_cost=EXCLUDED.unit_cost,line_total=round((clubcrm.purchase_order_items.quantity_ordered+EXCLUDED.quantity_ordered)*EXCLUDED.unit_cost,2)",c,tx);
  add.Parameters.AddWithValue("order",x.OrderId);add.Parameters.AddWithValue("item",x.ItemId);add.Parameters.AddWithValue("venue",venue);add.Parameters.AddWithValue("qty",x.Quantity);add.Parameters.AddWithValue("cost",x.UnitCost);
  if(await add.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Select an active inventory item belonging to the purchase order venue.");
  await using var total=new NpgsqlCommand("UPDATE clubcrm.purchase_orders p SET subtotal=(SELECT coalesce(sum(line_total),0) FROM clubcrm.purchase_order_items WHERE purchase_order_id=p.id),updated_at=now() WHERE p.id=@order",c,tx);total.Parameters.AddWithValue("order",x.OrderId);await total.ExecuteNonQueryAsync(ct);await tx.CommitAsync(ct);
 }
 public async Task ReceiveAsync(PurchaseOrderReceiveInput x,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  await using var c=await dataSource.OpenConnectionAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
  await using(var lockOrder=new NpgsqlCommand("SELECT p.status FROM clubcrm.purchase_orders p JOIN clubcrm.venues v ON v.id=p.venue_id WHERE p.id=@id AND (NOT @restricted OR v.name=ANY(@venues)) FOR UPDATE",c,tx))
  {lockOrder.Parameters.AddWithValue("id",x.OrderId);Scope(lockOrder,scope);var status=await lockOrder.ExecuteScalarAsync(ct) as string;if(status!="Draft"&&status!="Ordered")throw new InvalidOperationException("Only a Draft or Ordered purchase order can be received.");}
  await using(var stock=new NpgsqlCommand("UPDATE clubcrm.inventory_items i SET quantity_on_hand=i.quantity_on_hand+l.quantity_ordered,cost_price=l.unit_cost,updated_at=now() FROM clubcrm.purchase_order_items l WHERE l.purchase_order_id=@id AND l.item_id=i.id AND l.quantity_received=0",c,tx))
  {stock.Parameters.AddWithValue("id",x.OrderId);if(await stock.ExecuteNonQueryAsync(ct)==0)throw new InvalidOperationException("Add at least one unreceived purchase-order line before receiving.");}
  await using(var ledger=new NpgsqlCommand("INSERT INTO clubcrm.inventory_movements(item_id,movement_type,quantity_change,unit_cost,reason,reference,created_by_user_id) SELECT item_id,'StockIn',quantity_ordered,unit_cost,'Purchase order received',@number,@actor FROM clubcrm.purchase_order_items WHERE purchase_order_id=@id AND quantity_received=0",c,tx))
  {ledger.Parameters.AddWithValue("id",x.OrderId);ledger.Parameters.AddWithValue("number",x.SupplierInvoiceNumber?.Trim()??"");ledger.Parameters.AddWithValue("actor",actor);await ledger.ExecuteNonQueryAsync(ct);}
  await using(var lines=new NpgsqlCommand("UPDATE clubcrm.purchase_order_items SET quantity_received=quantity_ordered WHERE purchase_order_id=@id AND quantity_received=0",c,tx)){lines.Parameters.AddWithValue("id",x.OrderId);await lines.ExecuteNonQueryAsync(ct);}
  await using(var finish=new NpgsqlCommand("UPDATE clubcrm.purchase_orders SET status='Received',supplier_invoice_number=@invoice,received_by_user_id=@actor,received_at=now(),updated_at=now() WHERE id=@id",c,tx))
  {finish.Parameters.AddWithValue("invoice",(object?)x.SupplierInvoiceNumber?.Trim()??DBNull.Value);finish.Parameters.AddWithValue("actor",actor);finish.Parameters.AddWithValue("id",x.OrderId);await finish.ExecuteNonQueryAsync(ct);}
  await tx.CommitAsync(ct);
 }
 private static void Scope(NpgsqlCommand q,VenueAccessScope s){q.Parameters.AddWithValue("restricted",s.IsRestricted);q.Parameters.AddWithValue("venues",s.AllowedVenueNames.ToArray());}
}