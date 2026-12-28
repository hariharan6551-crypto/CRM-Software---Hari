using CrmApp.Models;
using Npgsql;
namespace CrmApp.Services;
public sealed class ReportsStore(NpgsqlDataSource dataSource)
{
 public async Task<ReportsPageViewModel> GetAsync(DateOnly from,DateOnly to,Guid? venueId,VenueAccessScope scope,CancellationToken ct)
 {
  if(to<from||to.DayNumber-from.DayNumber>366)throw new InvalidOperationException("Choose a date range of up to 367 days.");
  var fromUtc=DateTime.SpecifyKind(from.ToDateTime(TimeOnly.MinValue),DateTimeKind.Utc);
  var untilUtc=DateTime.SpecifyKind(to.AddDays(1).ToDateTime(TimeOnly.MinValue),DateTimeKind.Utc);
  await using var c=await dataSource.OpenConnectionAsync(ct);
  var venues=new List<ReportVenueOption>();
  await using(var q=new NpgsqlCommand("SELECT id,name FROM clubcrm.venues WHERE is_active AND (NOT @restricted OR name=ANY(@venues)) ORDER BY name",c)){Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))venues.Add(new(r.GetGuid(0),r.GetString(1)));}
  if(venueId.HasValue&&!venues.Any(x=>x.Id==venueId.Value))throw new InvalidOperationException("Selected venue is outside your access.");
  var posTotals=new List<ReportCurrencySummary>();long orders=0,refunds=0,newMembers=0,low=0,shifts=0;decimal hours=0;
  await using(var q=new NpgsqlCommand("SELECT o.currency_code,count(*) FILTER(WHERE o.status='Paid'),coalesce(sum(o.total_amount) FILTER(WHERE o.status='Paid'),0),count(*) FILTER(WHERE o.status='Refunded'),coalesce(sum(o.total_amount) FILTER(WHERE o.status='Refunded'),0) FROM clubcrm.pos_orders o JOIN clubcrm.venues v ON v.id=o.venue_id WHERE o.paid_at>=@from AND o.paid_at<@until AND (@venue IS NULL OR o.venue_id=@venue) AND (NOT @restricted OR v.name=ANY(@venues)) GROUP BY o.currency_code ORDER BY o.currency_code",c))
  {q.Parameters.AddWithValue("from",fromUtc);q.Parameters.AddWithValue("until",untilUtc);q.Parameters.AddWithValue("venue",(object?)venueId??DBNull.Value);Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct)){var paid=r.GetInt64(1);var refunded=r.GetInt64(3);orders+=paid;refunds+=refunded;posTotals.Add(new(r.GetString(0),paid,r.GetDecimal(2),refunded,r.GetDecimal(4)));}}
  await using(var q=new NpgsqlCommand("SELECT count(*) FROM clubcrm.members WHERE joined_at>=@from AND joined_at<@until",c)){q.Parameters.AddWithValue("from",fromUtc);q.Parameters.AddWithValue("until",untilUtc);newMembers=(long)(await q.ExecuteScalarAsync(ct)??0L);}
  await using(var q=new NpgsqlCommand("SELECT count(*) FROM clubcrm.inventory_items i JOIN clubcrm.venues v ON v.id=i.venue_id WHERE i.is_active AND i.quantity_on_hand<=i.reorder_level AND (@venue IS NULL OR i.venue_id=@venue) AND (NOT @restricted OR v.name=ANY(@venues))",c)){q.Parameters.AddWithValue("venue",(object?)venueId??DBNull.Value);Scope(q,scope);low=(long)(await q.ExecuteScalarAsync(ct)??0L);}
  await using(var q=new NpgsqlCommand("SELECT count(*),coalesce(sum(extract(epoch FROM (coalesce(a.check_out_at,a.check_in_at)-a.check_in_at))/3600),0) FROM clubcrm.staff_attendance a JOIN clubcrm.venues v ON v.id=a.venue_id WHERE a.check_in_at>=@from AND a.check_in_at<@until AND (@venue IS NULL OR a.venue_id=@venue) AND (NOT @restricted OR v.name=ANY(@venues))",c)){q.Parameters.AddWithValue("from",fromUtc);q.Parameters.AddWithValue("until",untilUtc);q.Parameters.AddWithValue("venue",(object?)venueId??DBNull.Value);Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);if(await r.ReadAsync(ct)){shifts=r.GetInt64(0);hours=r.GetDecimal(1);}}
  var paidExpenses=new List<FinanceCurrencyTotal>();
  await using(var q=new NpgsqlCommand("SELECT e.currency_code,coalesce(sum(e.amount),0) FROM clubcrm.expenses e JOIN clubcrm.venues v ON v.id=e.venue_id WHERE e.status='Paid' AND e.expense_date>=@from AND e.expense_date<=@to AND (@venue IS NULL OR e.venue_id=@venue) AND (NOT @restricted OR v.name=ANY(@venues)) GROUP BY e.currency_code ORDER BY e.currency_code",c)){q.Parameters.AddWithValue("from",from);q.Parameters.AddWithValue("to",to);q.Parameters.AddWithValue("venue",(object?)venueId??DBNull.Value);Scope(q,scope);await using var r=await q.ExecuteReaderAsync(ct);while(await r.ReadAsync(ct))paidExpenses.Add(new(r.GetString(0),r.GetDecimal(1)));}
  return new(){FromDate=from,ToDate=to,VenueId=venueId,Venues=venues,PosOrders=orders,RefundedOrders=refunds,PosTotals=posTotals,NewMembers=newMembers,LowStockItems=low,StaffShifts=shifts,StaffHours=hours,PaidExpenses=paidExpenses};
 }
 private static void Scope(NpgsqlCommand q,VenueAccessScope s){q.Parameters.AddWithValue("restricted",s.IsRestricted);q.Parameters.AddWithValue("venues",s.AllowedVenueNames.ToArray());}
}