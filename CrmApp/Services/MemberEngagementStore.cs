using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class MemberEngagementStore(NpgsqlDataSource dataSource)
{
    private static readonly string[] Types=["Call","Email","SMS","WhatsApp","Visit","Note"];
    private static readonly string[] FollowUpStatuses=["Completed","Cancelled"];

    public async Task<MemberEngagementPageViewModel> GetPageAsync(Guid actorId,CancellationToken cancellationToken)
    {
        await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
        var members=new List<MemberOption>();
        await using(var command=new NpgsqlCommand("""
            SELECT id,full_name,member_number FROM clubcrm.members
            WHERE record_status='LIVE' ORDER BY full_name,member_number;
            """,connection))
        {
            await using var reader=await command.ExecuteReaderAsync(cancellationToken);
            while(await reader.ReadAsync(cancellationToken)) members.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2)));
        }
        var interactions=new List<MemberInteractionRow>();
        await using(var command=new NpgsqlCommand("""
            SELECT i.id,m.full_name,m.member_number,u.display_name,i.interaction_type,i.subject,i.notes,
                   i.occurred_at,i.follow_up_at,i.follow_up_status
            FROM clubcrm.member_interactions i
            JOIN clubcrm.members m ON m.id=i.member_id AND m.record_status='LIVE'
            JOIN clubcrm.users u ON u.id=i.staff_user_id
            ORDER BY i.occurred_at DESC LIMIT 100;
            """,connection))
        {
            await using var reader=await command.ExecuteReaderAsync(cancellationToken);
            while(await reader.ReadAsync(cancellationToken))
                interactions.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),
                    reader.GetString(5),reader.IsDBNull(6)?null:reader.GetString(6),reader.GetFieldValue<DateTimeOffset>(7),
                    reader.IsDBNull(8)?null:reader.GetFieldValue<DateTimeOffset>(8),reader.GetString(9)));
        }
        var followups=new List<MemberFollowUpRow>();
        await using(var command=new NpgsqlCommand("""
            SELECT i.id,m.full_name,m.member_number,i.subject,i.interaction_type,i.follow_up_at,u.display_name
            FROM clubcrm.member_interactions i
            JOIN clubcrm.members m ON m.id=i.member_id AND m.record_status='LIVE'
            JOIN clubcrm.users u ON u.id=i.staff_user_id
            WHERE i.follow_up_status='Pending' AND i.follow_up_at IS NOT NULL
            ORDER BY i.follow_up_at LIMIT 100;
            """,connection))
        {
            await using var reader=await command.ExecuteReaderAsync(cancellationToken);
            while(await reader.ReadAsync(cancellationToken))
                followups.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),reader.GetString(3),reader.GetString(4),reader.GetFieldValue<DateTimeOffset>(5),reader.GetString(6)));
        }
        var birthdays=new List<MemberBirthdayRow>();
        await using(var command=new NpgsqlCommand("""
            WITH birthday_dates AS (
              SELECT id,full_name,member_number,birthday,
                make_date(extract(year from current_date)::int,extract(month from birthday)::int,
                  least(extract(day from birthday)::int,
                    extract(day from (date_trunc('month',make_date(extract(year from current_date)::int,extract(month from birthday)::int,1))
                      + interval '1 month - 1 day'))::int)) AS this_year
              FROM clubcrm.members WHERE record_status='LIVE' AND birthday IS NOT NULL
            ), upcoming AS (
              SELECT *,CASE WHEN this_year<current_date THEN (this_year+interval '1 year')::date ELSE this_year END AS next_birthday
              FROM birthday_dates
            )
            SELECT id,full_name,member_number,birthday,next_birthday,(next_birthday-current_date)::int
            FROM upcoming WHERE next_birthday BETWEEN current_date AND current_date+30
            ORDER BY next_birthday,full_name;
            """,connection))
        {
            await using var reader=await command.ExecuteReaderAsync(cancellationToken);
            while(await reader.ReadAsync(cancellationToken))
                birthdays.Add(new(reader.GetGuid(0),reader.GetString(1),reader.GetString(2),DateOnly.FromDateTime(reader.GetDateTime(3)),
                    DateOnly.FromDateTime(reader.GetDateTime(4)),reader.GetInt32(5)));
        }
        return new MemberEngagementPageViewModel{Members=members,Interactions=interactions,FollowUps=followups,Birthdays=birthdays};
    }

    public async Task LogInteractionAsync(MemberInteractionInput input,Guid actorId,CancellationToken cancellationToken)
    {
        if(!Types.Contains(input.InteractionType,StringComparer.Ordinal)) throw new InvalidOperationException("Choose a valid interaction type.");
        if(input.FollowUpAt is not null && input.FollowUpAt < DateTimeOffset.UtcNow.AddMinutes(-1)) throw new InvalidOperationException("Follow-up must be in the future.");
        await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command=new NpgsqlCommand("""
            INSERT INTO clubcrm.member_interactions(member_id,staff_user_id,interaction_type,subject,notes,follow_up_at,follow_up_status)
            SELECT m.id,@actor,@type,@subject,@notes,@followup,CASE WHEN @followup IS NULL THEN 'None' ELSE 'Pending' END
            FROM clubcrm.members m WHERE m.id=@member AND m.record_status='LIVE';
            """,connection);
        command.Parameters.AddWithValue("actor",actorId);command.Parameters.AddWithValue("type",input.InteractionType);
        command.Parameters.AddWithValue("subject",input.Subject.Trim());command.Parameters.AddWithValue("notes",(object?)input.Notes?.Trim()??DBNull.Value);
        command.Parameters.AddWithValue("followup",(object?)input.FollowUpAt??DBNull.Value);command.Parameters.AddWithValue("member",input.MemberId);
        if(await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("Only verified LIVE members can have engagement history.");
    }

    public async Task UpdateFollowUpAsync(MemberFollowUpUpdateInput input,CancellationToken cancellationToken)
    {
        if(!FollowUpStatuses.Contains(input.Status,StringComparer.Ordinal)) throw new InvalidOperationException("Choose Completed or Cancelled.");
        await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command=new NpgsqlCommand("""
            UPDATE clubcrm.member_interactions SET follow_up_status=@status,updated_at=now()
            WHERE id=@id AND follow_up_status='Pending';
            """,connection);
        command.Parameters.AddWithValue("status",input.Status);command.Parameters.AddWithValue("id",input.Id);
        if(await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("Pending follow-up not found.");
    }
}
