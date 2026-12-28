using System.Text.Json;
using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class PosStore(NpgsqlDataSource dataSource)
{
 private static readonly string[] PaymentMethods=["Cash","Card","UPI"];
 public async Task<PosPageViewModel> GetPageAsync(VenueAccessScope scope,CancellationToken ct)
 {
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  var venues=new List<PosVenueOption>();
  await using(var cmd=new NpgsqlCommand("SELECT id,name FROM clubcrm.venues WHERE is_active AND (NOT @restricted OR name=ANY(@venues)) ORDER BY name",connection))
  {AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))venues.Add(new(rd.GetGuid(0),rd.GetString(1)));}
  var items=new List<PosItemOption>();
  await using(var cmd=new NpgsqlCommand("""
   SELECT i.id,i.venue_id,v.name,i.sku,i.name,i.sale_price,i.quantity_on_hand
   FROM clubcrm.inventory_items i JOIN clubcrm.venues v ON v.id=i.venue_id
   WHERE i.is_active AND i.quantity_on_hand>0 AND (NOT @restricted OR v.name=ANY(@venues))
   ORDER BY v.name,i.name;
   """,connection))
  {AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))items.Add(new(rd.GetGuid(0),rd.GetGuid(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.GetDecimal(5),rd.GetDecimal(6)));}
  var members=new List<PosMemberOption>();
  if(!scope.IsRestricted)
  await using(var cmd=new NpgsqlCommand("SELECT id,full_name,member_number FROM clubcrm.members WHERE record_status='LIVE' ORDER BY full_name LIMIT 500",connection))
  {await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))members.Add(new(rd.GetGuid(0),rd.GetString(1),rd.GetString(2)));}
  var orders=new List<PosOrderRow>();long todayOrderCount=0;
  await using(var cmd=new NpgsqlCommand("""
   SELECT o.id,o.order_number,v.name,m.full_name,o.total_amount,o.currency_code,o.payment_method,o.paid_at,
    count(*) OVER()
   FROM clubcrm.pos_orders o JOIN clubcrm.venues v ON v.id=o.venue_id
   LEFT JOIN clubcrm.members m ON m.id=o.member_id
   WHERE o.paid_at>=current_date AND o.status='Paid' AND (NOT @restricted OR v.name=ANY(@venues))
   ORDER BY o.paid_at DESC LIMIT 50;
   """,connection))
  {AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct)){todayOrderCount=rd.GetInt64(8);orders.Add(new(rd.GetGuid(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetDecimal(4),rd.GetString(5),rd.GetString(6),rd.GetFieldValue<DateTimeOffset>(7)));}}
  return new PosPageViewModel{Venues=venues,Items=items,Members=members,RecentOrders=orders,TodayOrderCount=todayOrderCount};
 }

 public async Task<Guid> CreateOrderAsync(PosOrderInput input,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  if(!PaymentMethods.Contains(input.PaymentMethod,StringComparer.Ordinal))throw new InvalidOperationException("Choose Cash, Card or UPI.");
  var currency=input.CurrencyCode.Trim().ToUpperInvariant();if(currency.Length!=3||currency.Any(c=>c<'A'||c>'Z'))throw new InvalidOperationException("Enter a valid three-letter ISO currency code.");
  if(input.Items.Count is <1 or >20)throw new InvalidOperationException("A POS order must contain between 1 and 20 line items.");
  if(input.Items.Any(x=>x.ItemId==Guid.Empty||x.Quantity<=0))throw new InvalidOperationException("Select valid items and positive quantities.");
  if(input.Items.GroupBy(x=>x.ItemId).Any(g=>g.Count()>1))throw new InvalidOperationException("Each item may appear only once per order; combine its quantity.");
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  await using var tx=await connection.BeginTransactionAsync(ct);
  string venueName;
  await using(var venueCmd=new NpgsqlCommand("SELECT name FROM clubcrm.venues WHERE id=@id AND is_active AND (NOT @restricted OR name=ANY(@venues)) FOR UPDATE",connection,tx))
  {venueCmd.Parameters.AddWithValue("id",input.VenueId);AddScope(venueCmd,scope);venueName=(string?)await venueCmd.ExecuteScalarAsync(ct)??throw new InvalidOperationException("Select an active venue within your assigned access.");}
  Guid? memberId=null;
  if(input.MemberId.HasValue)
  {
   if(scope.IsRestricted)throw new InvalidOperationException("Member-linked sales are not enabled for venue-restricted accounts until member-to-venue relationships are configured.");
   await using var memberCmd=new NpgsqlCommand("SELECT id FROM clubcrm.members WHERE id=@id AND record_status='LIVE'",connection,tx);
   memberCmd.Parameters.AddWithValue("id",input.MemberId.Value);
   memberId=(Guid?)await memberCmd.ExecuteScalarAsync(ct)??throw new InvalidOperationException("Only verified LIVE members can be linked to a sale.");
  }
  var lines=new List<(Guid Id,string Name,string Sku,decimal Qty,decimal Price)>();
  foreach(var requested in input.Items)
  {
   await using var itemCmd=new NpgsqlCommand("""
    SELECT id,name,sku,sale_price,quantity_on_hand FROM clubcrm.inventory_items
    WHERE id=@id AND venue_id=@venue AND is_active FOR UPDATE;
    """,connection,tx);
   itemCmd.Parameters.AddWithValue("id",requested.ItemId);itemCmd.Parameters.AddWithValue("venue",input.VenueId);
   await using var rd=await itemCmd.ExecuteReaderAsync(ct);
   if(!await rd.ReadAsync(ct))throw new InvalidOperationException("An item is not active at the selected venue.");
   var id=rd.GetGuid(0);var name=rd.GetString(1);var sku=rd.GetString(2);var price=rd.GetDecimal(3);var stock=rd.GetDecimal(4);
   await rd.DisposeAsync();
   if(stock<requested.Quantity)throw new InvalidOperationException($"Insufficient stock for {name}. Available: {stock}.");
   lines.Add((id,name,sku,requested.Quantity,price));
  }
  var subtotal=Math.Round(lines.Sum(x=>Math.Round(x.Qty*x.Price,2,MidpointRounding.AwayFromZero)),2,MidpointRounding.AwayFromZero);
  if(subtotal<=0)throw new InvalidOperationException("Order total must be greater than zero.");
  var orderId=Guid.NewGuid();var orderNumber=$"POS-{DateTime.UtcNow:yyyyMMdd}-{orderId.ToString("N")[..8].ToUpperInvariant()}";
  await using(var orderCmd=new NpgsqlCommand("""
   INSERT INTO clubcrm.pos_orders(id,order_number,venue_id,member_id,currency_code,subtotal,tax_amount,discount_amount,total_amount,payment_method,status,created_by_user_id)
   VALUES(@id,@number,@venue,@member,@currency,@subtotal,0,0,@total,@method,'Paid',@actor);
   """,connection,tx))
  {
   orderCmd.Parameters.AddWithValue("id",orderId);orderCmd.Parameters.AddWithValue("number",orderNumber);orderCmd.Parameters.AddWithValue("venue",input.VenueId);
   orderCmd.Parameters.AddWithValue("member",(object?)memberId??DBNull.Value);orderCmd.Parameters.AddWithValue("currency",currency);
   orderCmd.Parameters.AddWithValue("subtotal",subtotal);orderCmd.Parameters.AddWithValue("total",subtotal);orderCmd.Parameters.AddWithValue("method",input.PaymentMethod);
   orderCmd.Parameters.AddWithValue("actor",actor);await orderCmd.ExecuteNonQueryAsync(ct);
  }
  foreach(var line in lines)
  {
   var lineTotal=Math.Round(line.Qty*line.Price,2,MidpointRounding.AwayFromZero);
   await using(var lineCmd=new NpgsqlCommand("""
    INSERT INTO clubcrm.pos_order_items(order_id,item_id,item_name_snapshot,sku_snapshot,quantity,unit_price,line_total)
    VALUES(@order,@item,@name,@sku,@qty,@price,@total);
    """,connection,tx))
   {lineCmd.Parameters.AddWithValue("order",orderId);lineCmd.Parameters.AddWithValue("item",line.Id);lineCmd.Parameters.AddWithValue("name",line.Name);lineCmd.Parameters.AddWithValue("sku",line.Sku);lineCmd.Parameters.AddWithValue("qty",line.Qty);lineCmd.Parameters.AddWithValue("price",line.Price);lineCmd.Parameters.AddWithValue("total",lineTotal);await lineCmd.ExecuteNonQueryAsync(ct);}
   await using(var stockCmd=new NpgsqlCommand("UPDATE clubcrm.inventory_items SET quantity_on_hand=quantity_on_hand-@qty,updated_at=now() WHERE id=@id AND quantity_on_hand>=@qty",connection,tx))
   {stockCmd.Parameters.AddWithValue("qty",line.Qty);stockCmd.Parameters.AddWithValue("id",line.Id);if(await stockCmd.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException($"Stock changed while checking out {line.Name}. Retry the sale.");}
   await using(var movementCmd=new NpgsqlCommand("""
    INSERT INTO clubcrm.inventory_movements(item_id,movement_type,quantity_change,reason,reference,created_by_user_id)
    VALUES(@id,'StockOut',@qty,@reason,@reference,@actor);
    """,connection,tx))
   {movementCmd.Parameters.AddWithValue("id",line.Id);movementCmd.Parameters.AddWithValue("qty",-line.Qty);movementCmd.Parameters.AddWithValue("reason","POS sale");movementCmd.Parameters.AddWithValue("reference",orderNumber);movementCmd.Parameters.AddWithValue("actor",actor);await movementCmd.ExecuteNonQueryAsync(ct);}
  }
  await using(var paymentCmd=new NpgsqlCommand("""
   INSERT INTO clubcrm.payment_transactions(id,transaction_reference,member_id,transaction_type,amount,status,payment_method,idempotency_key,metadata,currency_code)
   VALUES(@id,@reference,@member,'POS Sale',@amount,'Completed',@method,@key,@metadata::jsonb,@currency);
   """,connection,tx))
  {
   paymentCmd.Parameters.AddWithValue("id",Guid.NewGuid());paymentCmd.Parameters.AddWithValue("reference",orderNumber);paymentCmd.Parameters.AddWithValue("member",(object?)memberId??DBNull.Value);
   paymentCmd.Parameters.AddWithValue("amount",subtotal);paymentCmd.Parameters.AddWithValue("method",input.PaymentMethod);paymentCmd.Parameters.AddWithValue("key","POS:"+orderId.ToString("N"));
   paymentCmd.Parameters.AddWithValue("metadata",JsonSerializer.Serialize(new{posOrderId=orderId,venue=venueName,confirmation="cashier-confirmed"}));paymentCmd.Parameters.AddWithValue("currency",currency);
   await paymentCmd.ExecuteNonQueryAsync(ct);
  }
  await tx.CommitAsync(ct);return orderId;
 }


 public async Task RefundAsync(PosRefundInput input,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  await using var connection=await dataSource.OpenConnectionAsync(ct);await using var tx=await connection.BeginTransactionAsync(ct);
  Guid orderId;string orderNumber,method,currency;decimal amount;Guid? memberId;
  await using(var order=new NpgsqlCommand("SELECT o.id,o.order_number,o.payment_method,o.currency_code,o.total_amount,o.member_id,o.status FROM clubcrm.pos_orders o JOIN clubcrm.venues v ON v.id=o.venue_id WHERE o.id=@id AND (NOT @restricted OR v.name=ANY(@venues)) FOR UPDATE OF o",connection,tx))
  {order.Parameters.AddWithValue("id",input.OrderId);AddScope(order,scope);await using var rd=await order.ExecuteReaderAsync(ct);if(!await rd.ReadAsync(ct))throw new InvalidOperationException("POS order not found in your venue access.");orderId=rd.GetGuid(0);orderNumber=rd.GetString(1);method=rd.GetString(2);currency=rd.GetString(3);amount=rd.GetDecimal(4);memberId=rd.IsDBNull(5)?null:rd.GetGuid(5);if(rd.GetString(6)!="Paid")throw new InvalidOperationException("Only paid POS orders can be refunded.");}
  await using(var check=new NpgsqlCommand("SELECT count(*) FROM clubcrm.pos_order_items WHERE order_id=@id",connection,tx)){check.Parameters.AddWithValue("id",orderId);if(Convert.ToInt64(await check.ExecuteScalarAsync(ct))==0)throw new InvalidOperationException("The POS order has no refundable items.");}
  if(input.RestockItems)
  {
   await using(var stock=new NpgsqlCommand("UPDATE clubcrm.inventory_items i SET quantity_on_hand=i.quantity_on_hand+line.quantity,updated_at=now() FROM (SELECT item_id,sum(quantity) AS quantity FROM clubcrm.pos_order_items WHERE order_id=@id GROUP BY item_id) line WHERE i.id=line.item_id",connection,tx)){stock.Parameters.AddWithValue("id",orderId);await stock.ExecuteNonQueryAsync(ct);}
   await using(var ledger=new NpgsqlCommand("INSERT INTO clubcrm.inventory_movements(item_id,movement_type,quantity_change,reason,reference,created_by_user_id) SELECT item_id,'StockIn',quantity,'POS refund restock',@reference,@actor FROM (SELECT item_id,sum(quantity) AS quantity FROM clubcrm.pos_order_items WHERE order_id=@id GROUP BY item_id) lines",connection,tx)){ledger.Parameters.AddWithValue("id",orderId);ledger.Parameters.AddWithValue("reference","REF-"+orderNumber);ledger.Parameters.AddWithValue("actor",actor);await ledger.ExecuteNonQueryAsync(ct);}
  }
  await using(var refund=new NpgsqlCommand("INSERT INTO clubcrm.pos_refunds(order_id,amount,reason,restock_items,recorded_by_user_id) VALUES(@id,@amount,@reason,@restock,@actor)",connection,tx)){refund.Parameters.AddWithValue("id",orderId);refund.Parameters.AddWithValue("amount",amount);refund.Parameters.AddWithValue("reason",input.Reason.Trim());refund.Parameters.AddWithValue("restock",input.RestockItems);refund.Parameters.AddWithValue("actor",actor);await refund.ExecuteNonQueryAsync(ct);}
  await using(var payment=new NpgsqlCommand("INSERT INTO clubcrm.payment_transactions(id,transaction_reference,member_id,transaction_type,amount,status,payment_method,idempotency_key,metadata,currency_code) VALUES(@id,@reference,@member,'POS Refund',@amount,'Refunded',@method,@key,@metadata::jsonb,@currency)",connection,tx)){payment.Parameters.AddWithValue("id",Guid.NewGuid());payment.Parameters.AddWithValue("reference","REF-"+orderNumber);payment.Parameters.AddWithValue("member",(object?)memberId??DBNull.Value);payment.Parameters.AddWithValue("amount",amount);payment.Parameters.AddWithValue("method",method);payment.Parameters.AddWithValue("key","POS-REFUND:"+orderId.ToString("N"));payment.Parameters.AddWithValue("metadata",JsonSerializer.Serialize(new{posOrderId=orderId,originalOrder=orderNumber,reason=input.Reason,restocked=input.RestockItems,refundMode="cashier-recorded"}));payment.Parameters.AddWithValue("currency",currency);await payment.ExecuteNonQueryAsync(ct);}
  await using(var update=new NpgsqlCommand("UPDATE clubcrm.pos_orders SET status='Refunded' WHERE id=@id AND status='Paid'",connection,tx)){update.Parameters.AddWithValue("id",orderId);if(await update.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Order status changed; refresh and retry.");}
  await using(var original=new NpgsqlCommand("UPDATE clubcrm.payment_transactions SET status='Refunded' WHERE transaction_reference=@reference AND transaction_type='POS Sale' AND status='Completed'",connection,tx)){original.Parameters.AddWithValue("reference",orderNumber);await original.ExecuteNonQueryAsync(ct);}
  await tx.CommitAsync(ct);
 }

 public async Task<PosReceiptViewModel?> GetReceiptAsync(Guid id,VenueAccessScope scope,CancellationToken ct)
 {
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  PosReceiptViewModel? result=null;
  await using(var cmd=new NpgsqlCommand("""
   SELECT o.id,o.order_number,v.name,m.full_name,o.currency_code,o.payment_method,o.subtotal,o.total_amount,o.paid_at,o.status
   FROM clubcrm.pos_orders o JOIN clubcrm.venues v ON v.id=o.venue_id LEFT JOIN clubcrm.members m ON m.id=o.member_id
   WHERE o.id=@id AND (NOT @restricted OR v.name=ANY(@venues));
   """,connection))
  {cmd.Parameters.AddWithValue("id",id);AddScope(cmd,scope);await using var rd=await cmd.ExecuteReaderAsync(ct);if(!await rd.ReadAsync(ct))return null;result=new(){Id=rd.GetGuid(0),OrderNumber=rd.GetString(1),Venue=rd.GetString(2),MemberName=rd.IsDBNull(3)?null:rd.GetString(3),Currency=rd.GetString(4),PaymentMethod=rd.GetString(5),Subtotal=rd.GetDecimal(6),Total=rd.GetDecimal(7),PaidAt=rd.GetFieldValue<DateTimeOffset>(8),Status=rd.GetString(9)};}
  var lines=new List<PosReceiptLine>();
  await using(var cmd=new NpgsqlCommand("SELECT item_name_snapshot,sku_snapshot,quantity,unit_price,line_total FROM clubcrm.pos_order_items WHERE order_id=@id ORDER BY id",connection))
  {cmd.Parameters.AddWithValue("id",id);await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))lines.Add(new(rd.GetString(0),rd.GetString(1),rd.GetDecimal(2),rd.GetDecimal(3),rd.GetDecimal(4)));}
  string? refundReason=null;
  if(result.Status=="Refunded")
  await using(var cmd=new NpgsqlCommand("SELECT reason FROM clubcrm.pos_refunds WHERE order_id=@id",connection))
  {cmd.Parameters.AddWithValue("id",id);refundReason=(string?)await cmd.ExecuteScalarAsync(ct);}
  return new PosReceiptViewModel{Id=result.Id,OrderNumber=result.OrderNumber,Venue=result.Venue,MemberName=result.MemberName,Currency=result.Currency,PaymentMethod=result.PaymentMethod,Subtotal=result.Subtotal,Total=result.Total,PaidAt=result.PaidAt,Status=result.Status,RefundReason=refundReason,Lines=lines};
 }
 private static void AddScope(NpgsqlCommand cmd,VenueAccessScope scope){cmd.Parameters.AddWithValue("restricted",scope.IsRestricted);cmd.Parameters.AddWithValue("venues",scope.AllowedVenueNames.ToArray());}
}
