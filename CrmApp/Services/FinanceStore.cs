using CrmApp.Models;
using Npgsql;
namespace CrmApp.Services;
public sealed class FinanceStore(NpgsqlDataSource dataSource)
{
 private static readonly string[] Categories=["Rent","Utilities","Payroll","F&B Purchases","Gaming Equipment","Maintenance","Marketing","Supplies","Events","Other"];
 private static readonly string[] Methods=["Cash","Bank Transfer","Card","UPI"];
 public async Task<FinancePageViewModel> GetPageAsync(VenueAccessScope scope,CancellationToken ct)
 {
  await using var c=await dataSource.OpenConnectionAsync(ct);
  var revenue=new List<FinanceCurrencyTotal>();
  await using(var q=new NpgsqlCommand("SELECT coalesce(currency_code,'INR'),sum(amount) FROM clubcrm.payment_transactions WHERE status='Completed' AND created_at>=date_trunc('month',now()) GROUP BY currency_code ORDER BY currency_code",c)){await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))revenue.Add(new(r.GetString(0),r.GetDecimal(1)));}
  var expenses=new List<FinanceCurrencyTotal>();
  await using(var q=new NpgsqlCommand("SELECT currency_code,sum(amount) FROM clubcrm.expenses WHERE status='Paid' AND expense_date>=date_trunc('month',current_date)::date GROUP BY currency_code ORDER BY currency_code",c)){await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))expenses.Add(new(r.GetString(0),r.GetDecimal(1)));}
  var rows=new List<ExpenseRow>();
  await using(var q=new NpgsqlCommand("SELECT e.id,e.expense_number,v.name,e.category,e.description,e.vendor_name,e.amount,e.currency_code,e.status,e.expense_date,e.reference,e.created_at FROM clubcrm.expenses e JOIN clubcrm.venues v ON v.id=e.venue_id WHERE NOT @restricted OR v.name=ANY(@venues) ORDER BY e.created_at DESC LIMIT 100",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))rows.Add(new(r.GetGuid(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetString(5),r.GetDecimal(6),r.GetString(7),r.GetString(8),DateOnly.FromDateTime(r.GetDateTime(9)),r.IsDBNull(10)?null:r.GetString(10),r.GetFieldValue<DateTimeOffset>(11)));}
  var txs=new List<FinanceTransactionRow>();
  await using(var q=new NpgsqlCommand("SELECT p.transaction_reference,p.transaction_type,m.full_name,p.amount,coalesce(p.currency_code,'INR'),p.status,p.payment_method,p.created_at FROM clubcrm.payment_transactions p LEFT JOIN clubcrm.members m ON m.id=p.member_id ORDER BY p.created_at DESC LIMIT 100",c)){await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))txs.Add(new(r.GetString(0),r.GetString(1),r.IsDBNull(2)?null:r.GetString(2),r.GetDecimal(3),r.GetString(4),r.GetString(5),r.GetString(6),r.GetFieldValue<DateTimeOffset>(7)));}
  return new(){Revenue=revenue,Expenses=expenses,RecentExpenses=rows,RecentTransactions=txs};
 }
 public async Task<IReadOnlyList<FinanceVenueOption>> GetVenuesAsync(VenueAccessScope scope,CancellationToken ct)
 {var list=new List<FinanceVenueOption>();await using var c=await dataSource.OpenConnectionAsync(ct);await using var q=new NpgsqlCommand("SELECT id,name FROM clubcrm.venues WHERE is_active AND (NOT @restricted OR name=ANY(@venues)) ORDER BY name",c);Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))list.Add(new(r.GetGuid(0),r.GetString(1)));return list;}
 public async Task CreateExpenseAsync(ExpenseInput x,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  if(!Categories.Contains(x.Category,StringComparer.Ordinal)||!Methods.Contains(x.PaymentMethod,StringComparer.Ordinal))throw new InvalidOperationException("Select a valid expense category and payment method.");
  var currency=x.CurrencyCode.Trim().ToUpperInvariant();if(currency.Length!=3||currency.Any(ch=>ch<'A'||ch>'Z'))throw new InvalidOperationException("Enter a valid ISO currency code.");
  await using var c=await dataSource.OpenConnectionAsync(ct);
  await using var q=new NpgsqlCommand("INSERT INTO clubcrm.expenses(expense_number,venue_id,category,description,vendor_name,amount,currency_code,payment_method,expense_date,reference,created_by_user_id) SELECT 'EXP-'||to_char(now(),'YYMMDD')||'-'||upper(substr(replace(gen_random_uuid()::text,'-',''),1,8)),v.id,@category,@description,@vendor,@amount,@currency,@method,@date,@reference,@actor FROM clubcrm.venues v WHERE v.id=@venue AND v.is_active AND (NOT @restricted OR v.name=ANY(@venues))",c);
  q.Parameters.AddWithValue("venue",x.VenueId);q.Parameters.AddWithValue("category",x.Category);q.Parameters.AddWithValue("description",x.Description.Trim());q.Parameters.AddWithValue("vendor",x.Vendor.Trim());q.Parameters.AddWithValue("amount",x.Amount);q.Parameters.AddWithValue("currency",currency);q.Parameters.AddWithValue("method",x.PaymentMethod);q.Parameters.AddWithValue("date",x.ExpenseDate);q.Parameters.AddWithValue("reference",(object?)x.Reference?.Trim()??DBNull.Value);q.Parameters.AddWithValue("actor",actor);Scope(q,scope);
  if(await q.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Select an active venue within your access.");
 }
 public async Task SetStatusAsync(Guid id,string status,Guid actor,VenueAccessScope scope,CancellationToken ct)
 {
  if(status is not ("Approved" or "Paid" or "Rejected"))throw new InvalidOperationException("Invalid expense action.");
  await using var c=await dataSource.OpenConnectionAsync(ct);await using var tx=await c.BeginTransactionAsync(ct);
  await using var q=new NpgsqlCommand("UPDATE clubcrm.expenses e SET status=@status,approved_by_user_id=CASE WHEN @status='Approved' THEN @actor ELSE approved_by_user_id END,paid_by_user_id=CASE WHEN @status='Paid' THEN @actor ELSE paid_by_user_id END,approved_at=CASE WHEN @status='Approved' THEN now() ELSE approved_at END,paid_at=CASE WHEN @status='Paid' THEN now() ELSE paid_at END,updated_at=now() FROM clubcrm.venues v WHERE e.id=@id AND e.venue_id=v.id AND (NOT @restricted OR v.name=ANY(@venues)) AND ((@status='Approved' AND e.status='Draft') OR (@status='Paid' AND e.status='Approved') OR (@status='Rejected' AND e.status='Draft'))",c,tx);
  q.Parameters.AddWithValue("id",id);q.Parameters.AddWithValue("status",status);q.Parameters.AddWithValue("actor",actor);Scope(q,scope);
  if(await q.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Expense not found or its current status does not allow this action.");
  await tx.CommitAsync(ct);
 }
 private static void Scope(NpgsqlCommand q,VenueAccessScope s){q.Parameters.AddWithValue("restricted",s.IsRestricted);q.Parameters.AddWithValue("venues",s.AllowedVenueNames.ToArray());}
}
public sealed record FinanceVenueOption(Guid Id,string Name);