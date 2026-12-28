using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class CampaignStore(NpgsqlDataSource dataSource)
{
 private static readonly string[] Types=["One-Time","Recurring","Birthday","Membership","Expiry","Promotional","Attendance","Loyalty","Custom"];
 private static readonly string[] Channels=["Email","SMS","Push"];
 private static readonly string[] Tiers=["Bronze","Silver","Gold","Platinum","VIP"];

 public async Task<CampaignPageViewModel> GetPageAsync(CancellationToken ct)
 {
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  var venues=new List<CampaignVenueOption>();
  await using(var cmd=new NpgsqlCommand("SELECT id,name FROM clubcrm.venues WHERE is_active ORDER BY name",connection))
  {await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))venues.Add(new(rd.GetGuid(0),rd.GetString(1)));}
  var campaigns=new List<CampaignRow>();
  await using(var cmd=new NpgsqlCommand("""
   SELECT c.id,c.name,c.campaign_type,c.channel,c.status,c.audience_tier,v.name,c.scheduled_at,
    (SELECT count(*) FROM clubcrm.members m WHERE m.record_status='LIVE'
      AND (c.audience_tier IS NULL OR m.gaming_tier=c.audience_tier)
      AND ((c.channel='Email' AND m.enable_email AND m.email IS NOT NULL)
        OR (c.channel='SMS' AND m.enable_sms AND m.phone IS NOT NULL)
        OR (c.channel='Push' AND m.enable_push))) AS estimated_audience,
    (SELECT count(*) FROM clubcrm.campaign_deliveries d WHERE d.campaign_id=c.id) AS delivery_count
   FROM clubcrm.campaigns c LEFT JOIN clubcrm.venues v ON v.id=c.venue_id
   ORDER BY c.created_at DESC LIMIT 100;
   """,connection))
  {await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))campaigns.Add(new(rd.GetGuid(0),rd.GetString(1),rd.GetString(2),rd.GetString(3),rd.GetString(4),rd.IsDBNull(5)?null:rd.GetString(5),rd.IsDBNull(6)?null:rd.GetString(6),rd.IsDBNull(7)?null:rd.GetFieldValue<DateTimeOffset>(7),rd.GetInt64(8),rd.GetInt64(9)));}
  var templates=new List<CampaignTemplateRow>();
  await using(var cmd=new NpgsqlCommand("SELECT id,name,channel,subject,body,is_active FROM clubcrm.campaign_templates ORDER BY name",connection))
  {await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))templates.Add(new(rd.GetGuid(0),rd.GetString(1),rd.GetString(2),rd.IsDBNull(3)?null:rd.GetString(3),rd.GetString(4),rd.GetBoolean(5)));}
  return new CampaignPageViewModel{Venues=venues,Campaigns=campaigns,Templates=templates};
 }

 public async Task CreateCampaignAsync(CampaignInput input,Guid actor,CancellationToken ct)
 {
  if(!Types.Contains(input.CampaignType,StringComparer.Ordinal)||!Channels.Contains(input.Channel,StringComparer.Ordinal))throw new InvalidOperationException("Choose a valid campaign type and channel.");
  if(!string.IsNullOrWhiteSpace(input.AudienceTier)&&!Tiers.Contains(input.AudienceTier,StringComparer.Ordinal))throw new InvalidOperationException("Choose a valid gaming tier.");
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  await using var cmd=new NpgsqlCommand("""
   INSERT INTO clubcrm.campaigns(id,name,campaign_type,channel,status,priority,delivery_mode,audience_filter,audience_tier,venue_id,
    sender_name,sender_email,subject,preview_text,message_body,created_by_user_id)
   VALUES(@id,@name,@type,@channel,'Draft','Normal','Scheduled','LIVE members with channel consent',@tier,@venue,
    @sender,@email,@subject,@preview,@body,@actor);
   """,connection);
  cmd.Parameters.AddWithValue("id",Guid.NewGuid());cmd.Parameters.AddWithValue("name",input.Name.Trim());cmd.Parameters.AddWithValue("type",input.CampaignType);
  cmd.Parameters.AddWithValue("channel",input.Channel);cmd.Parameters.AddWithValue("tier",(object?)input.AudienceTier??DBNull.Value);
  cmd.Parameters.AddWithValue("venue",(object?)input.VenueId??DBNull.Value);cmd.Parameters.AddWithValue("sender",(object?)input.SenderName?.Trim()??DBNull.Value);
  cmd.Parameters.AddWithValue("email",(object?)input.SenderEmail?.Trim()??DBNull.Value);cmd.Parameters.AddWithValue("subject",(object?)input.Subject?.Trim()??DBNull.Value);
  cmd.Parameters.AddWithValue("preview",(object?)input.PreviewText?.Trim()??DBNull.Value);cmd.Parameters.AddWithValue("body",input.MessageBody.Trim());cmd.Parameters.AddWithValue("actor",actor);
  await cmd.ExecuteNonQueryAsync(ct);
 }

 public async Task ScheduleAsync(CampaignScheduleInput input,CancellationToken ct)
 {
  if(input.ScheduledAt<=DateTimeOffset.UtcNow)throw new InvalidOperationException("Choose a future date and time.");
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  await using var cmd=new NpgsqlCommand("UPDATE clubcrm.campaigns SET status='Scheduled',delivery_mode='Scheduled',scheduled_at=@at,updated_at=now() WHERE id=@id AND status='Draft'",connection);
  cmd.Parameters.AddWithValue("at",input.ScheduledAt);cmd.Parameters.AddWithValue("id",input.Id);
  if(await cmd.ExecuteNonQueryAsync(ct)!=1)throw new InvalidOperationException("Only draft campaigns can be scheduled.");
 }

 public async Task SaveTemplateAsync(CampaignTemplateInput input,Guid actor,CancellationToken ct)
 {
  if(!Channels.Contains(input.Channel,StringComparer.Ordinal))throw new InvalidOperationException("Choose a valid template channel.");
  await using var connection=await dataSource.OpenConnectionAsync(ct);
  await using var cmd=new NpgsqlCommand("""
   INSERT INTO clubcrm.campaign_templates(id,name,channel,subject,preview_text,body,is_active,created_by_user_id)
   VALUES(@id,@name,@channel,@subject,@preview,@body,true,@actor);
   """,connection);
  cmd.Parameters.AddWithValue("id",Guid.NewGuid());cmd.Parameters.AddWithValue("name",input.Name.Trim());cmd.Parameters.AddWithValue("channel",input.Channel);
  cmd.Parameters.AddWithValue("subject",(object?)input.Subject?.Trim()??DBNull.Value);cmd.Parameters.AddWithValue("preview",(object?)input.PreviewText?.Trim()??DBNull.Value);
  cmd.Parameters.AddWithValue("body",input.Body.Trim());cmd.Parameters.AddWithValue("actor",actor);
  try{await cmd.ExecuteNonQueryAsync(ct);}catch(PostgresException ex) when(ex.SqlState=="23505"){throw new InvalidOperationException("A template with that name already exists.");}
 }
}
