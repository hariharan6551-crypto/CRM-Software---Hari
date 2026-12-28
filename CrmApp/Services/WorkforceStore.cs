using CrmApp.Models;
using Npgsql;

namespace CrmApp.Services;

public sealed class WorkforceStore(NpgsqlDataSource dataSource)
{
    private static readonly string[] TaskStatuses = ["Open", "In Progress", "Blocked", "Completed", "Cancelled"];
    private static readonly string[] Priorities = ["Low", "Normal", "High", "Urgent"];

    public async Task<WorkforcePageViewModel> GetPageAsync(Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var venues = new List<WorkforceVenueOption>();
        await using (var command = new NpgsqlCommand("""
            SELECT id,name FROM clubcrm.venues
            WHERE is_active AND (NOT @restricted OR name=ANY(@venues))
            ORDER BY name;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) venues.Add(new(reader.GetGuid(0), reader.GetString(1)));
        }

        var staff = new List<WorkforceStaffOption>();
        await using (var command = new NpgsqlCommand("""
            SELECT DISTINCT u.id,u.display_name,u.email
            FROM clubcrm.users u
            WHERE u.is_active
              AND (NOT @restricted OR EXISTS (
                SELECT 1 FROM clubcrm.user_venue_access a
                JOIN clubcrm.venues v ON v.id=a.venue_id
                WHERE a.user_id=u.id AND a.is_allowed AND a.is_active AND v.name=ANY(@venues)))
            ORDER BY u.display_name;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken)) staff.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2)));
        }

        var attendance = new List<WorkforceAttendanceRow>();
        await using (var command = new NpgsqlCommand("""
            SELECT a.id,u.display_name,v.name,a.check_in_at,a.check_out_at,a.notes
            FROM clubcrm.staff_attendance a
            JOIN clubcrm.users u ON u.id=a.staff_user_id
            JOIN clubcrm.venues v ON v.id=a.venue_id
            WHERE a.check_in_at >= current_date AND (NOT @restricted OR v.name=ANY(@venues))
            ORDER BY a.check_in_at DESC LIMIT 100;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                attendance.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
                    reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        var shifts = new List<WorkforceShiftRow>();
        await using (var command = new NpgsqlCommand("""
            SELECT s.id,u.display_name,v.name,s.role_title,s.starts_at,s.ends_at,s.status
            FROM clubcrm.staff_shifts s
            JOIN clubcrm.users u ON u.id=s.staff_user_id
            JOIN clubcrm.venues v ON v.id=s.venue_id
            WHERE s.ends_at >= now() AND s.status <> 'Cancelled'
              AND (NOT @restricted OR v.name=ANY(@venues))
            ORDER BY s.starts_at LIMIT 100;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                shifts.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetFieldValue<DateTimeOffset>(4), reader.GetFieldValue<DateTimeOffset>(5), reader.GetString(6)));
        }

        var tasks = new List<WorkforceTaskRow>();
        long openTasks = 0, overdueTasks = 0;
        await using (var command = new NpgsqlCommand("""
            SELECT t.id,u.display_name,v.name,t.title,t.priority,t.status,t.due_at,
                   count(*) FILTER (WHERE t.status IN ('Open','In Progress','Blocked')) OVER(),
                   count(*) FILTER (WHERE t.status IN ('Open','In Progress','Blocked') AND t.due_at < now()) OVER()
            FROM clubcrm.staff_tasks t
            JOIN clubcrm.users u ON u.id=t.assigned_to_user_id
            JOIN clubcrm.venues v ON v.id=t.venue_id
            WHERE (NOT @restricted OR v.name=ANY(@venues))
            ORDER BY CASE t.status WHEN 'Urgent' THEN 0 ELSE 1 END,
                     t.due_at NULLS LAST,t.created_at DESC LIMIT 100;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                openTasks = reader.GetInt64(7); overdueTasks = reader.GetInt64(8);
                tasks.Add(new(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.GetString(4), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6)));
            }
        }

        var performance = new List<WorkforcePerformanceRow>();
        await using (var command = new NpgsqlCommand("""
            WITH attendance_stats AS (
              SELECT a.staff_user_id,count(*) AS shifts,
                round((sum(extract(epoch FROM (coalesce(a.check_out_at,now())-a.check_in_at))/3600))::numeric,1) AS hours_logged
              FROM clubcrm.staff_attendance a JOIN clubcrm.venues v ON v.id=a.venue_id
              WHERE a.check_in_at>=current_date-30 AND (NOT @restricted OR v.name=ANY(@venues))
              GROUP BY a.staff_user_id
            ), task_stats AS (
              SELECT t.assigned_to_user_id,
                count(*) FILTER(WHERE t.status='Completed') AS completed,
                count(*) FILTER(WHERE t.due_at<now() AND t.status IN ('Open','In Progress','Blocked')) AS overdue
              FROM clubcrm.staff_tasks t JOIN clubcrm.venues v ON v.id=t.venue_id
              WHERE t.created_at>=current_date-30 AND (NOT @restricted OR v.name=ANY(@venues))
              GROUP BY t.assigned_to_user_id
            )
            SELECT u.display_name,coalesce(a.shifts,0),coalesce(a.hours_logged,0),
                   coalesce(t.completed,0),coalesce(t.overdue,0)
            FROM clubcrm.users u
            LEFT JOIN attendance_stats a ON a.staff_user_id=u.id
            LEFT JOIN task_stats t ON t.assigned_to_user_id=u.id
            WHERE u.is_active AND (a.staff_user_id IS NOT NULL OR t.assigned_to_user_id IS NOT NULL)
            ORDER BY coalesce(t.overdue,0) DESC,coalesce(t.completed,0) DESC,u.display_name;
            """, connection))
        {
            AddScope(command, scope);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                performance.Add(new(reader.GetString(0),reader.GetInt64(1),reader.GetDecimal(2),reader.GetInt64(3),reader.GetInt64(4)));
        }

        var checkedIn = false;
        await using (var command = new NpgsqlCommand("SELECT EXISTS(SELECT 1 FROM clubcrm.staff_attendance WHERE staff_user_id=@actor AND check_out_at IS NULL);", connection))
        {
            command.Parameters.AddWithValue("actor", actorId);
            checkedIn = (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
        }

        long onSite;
        await using (var command = new NpgsqlCommand("""
            SELECT count(*) FROM clubcrm.staff_attendance a
            JOIN clubcrm.venues v ON v.id=a.venue_id
            WHERE a.check_out_at IS NULL AND (NOT @restricted OR v.name=ANY(@venues));
            """, connection))
        {
            AddScope(command, scope);
            onSite = (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 0L);
        }
        return new WorkforcePageViewModel { Venues=venues, Staff=staff, Attendance=attendance, Shifts=shifts, Tasks=tasks, Performance=performance,
            IsCheckedIn=checkedIn, OpenTasks=openTasks, OverdueTasks=overdueTasks, StaffOnSite=onSite };
    }

    public async Task CheckInAsync(Guid venueId, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.staff_attendance(venue_id,staff_user_id,check_in_by_user_id)
            SELECT v.id,@actor,@actor FROM clubcrm.venues v
            WHERE v.id=@venue AND v.is_active AND (NOT @restricted OR v.name=ANY(@venues));
            """, connection);
        command.Parameters.AddWithValue("venue", venueId); command.Parameters.AddWithValue("actor", actorId); AddScope(command, scope);
        try { if (await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("Choose an active venue within your assigned access."); }
        catch (PostgresException ex) when (ex.SqlState=="23505") { throw new InvalidOperationException("You already have an open attendance record. Check out before starting another shift."); }
    }

    public async Task CheckOutAsync(Guid actorId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE clubcrm.staff_attendance SET check_out_at=now(),check_out_by_user_id=@actor
            WHERE staff_user_id=@actor AND check_out_at IS NULL;
            """, connection);
        command.Parameters.AddWithValue("actor", actorId);
        if (await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("No open attendance record was found for your account.");
    }

    public async Task CreateShiftAsync(WorkforceShiftInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        if (input.EndsAt<=input.StartsAt) throw new InvalidOperationException("Shift end must be after shift start.");
        if (input.StartsAt < DateTimeOffset.UtcNow.AddMinutes(-1)) throw new InvalidOperationException("A new shift must start in the future.");
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            INSERT INTO clubcrm.staff_shifts(venue_id,staff_user_id,role_title,starts_at,ends_at,notes,created_by_user_id)
            SELECT v.id,u.id,@role,@starts,@ends,@notes,@actor
            FROM clubcrm.venues v CROSS JOIN clubcrm.users u
            WHERE v.id=@venue AND v.is_active AND u.id=@staff AND u.is_active
              AND (NOT @restricted OR v.name=ANY(@venues))
              AND (NOT @restricted OR EXISTS(SELECT 1 FROM clubcrm.user_venue_access a WHERE a.user_id=u.id AND a.venue_id=v.id AND a.is_allowed AND a.is_active));
            """, connection);
        command.Parameters.AddWithValue("venue",input.VenueId); command.Parameters.AddWithValue("staff",input.StaffUserId);
        command.Parameters.AddWithValue("role",input.RoleTitle.Trim()); command.Parameters.AddWithValue("starts",input.StartsAt);
        command.Parameters.AddWithValue("ends",input.EndsAt); command.Parameters.AddWithValue("notes",(object?)input.Notes?.Trim()??DBNull.Value);
        command.Parameters.AddWithValue("actor",actorId); AddScope(command,scope);
        if(await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("The selected staff member is not active or is outside your venue access.");
    }

    public async Task CreateTaskAsync(WorkforceTaskInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        if (!Priorities.Contains(input.Priority,StringComparer.Ordinal)) throw new InvalidOperationException("Choose a valid task priority.");
        await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command=new NpgsqlCommand("""
            INSERT INTO clubcrm.staff_tasks(venue_id,assigned_to_user_id,title,description,priority,due_at,created_by_user_id)
            SELECT v.id,u.id,@title,@description,@priority,@due,@actor
            FROM clubcrm.venues v CROSS JOIN clubcrm.users u
            WHERE v.id=@venue AND v.is_active AND u.id=@staff AND u.is_active
              AND (NOT @restricted OR v.name=ANY(@venues))
              AND (NOT @restricted OR EXISTS(SELECT 1 FROM clubcrm.user_venue_access a WHERE a.user_id=u.id AND a.venue_id=v.id AND a.is_allowed AND a.is_active));
            """,connection);
        command.Parameters.AddWithValue("venue",input.VenueId); command.Parameters.AddWithValue("staff",input.AssignedToUserId);
        command.Parameters.AddWithValue("title",input.Title.Trim()); command.Parameters.AddWithValue("description",(object?)input.Description?.Trim()??DBNull.Value);
        command.Parameters.AddWithValue("priority",input.Priority); command.Parameters.AddWithValue("due",(object?)input.DueAt??DBNull.Value);
        command.Parameters.AddWithValue("actor",actorId); AddScope(command,scope);
        if(await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("The selected staff member is not active or is outside your venue access.");
    }

    public async Task UpdateTaskStatusAsync(WorkforceTaskStatusInput input, Guid actorId, VenueAccessScope scope, CancellationToken cancellationToken)
    {
        if (!TaskStatuses.Contains(input.Status,StringComparer.Ordinal)) throw new InvalidOperationException("Choose a valid task status.");
        await using var connection=await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command=new NpgsqlCommand("""
            UPDATE clubcrm.staff_tasks t
            SET status=@status,completed_at=CASE WHEN @status='Completed' THEN now() ELSE NULL END,updated_at=now()
            FROM clubcrm.venues v
            WHERE t.id=@id AND t.venue_id=v.id
              AND (NOT @restricted OR v.name=ANY(@venues))
              AND (t.assigned_to_user_id=@actor OR EXISTS(
                SELECT 1 FROM clubcrm.user_roles ur JOIN clubcrm.roles r ON r.id=ur.role_id
                WHERE ur.user_id=@actor AND r.name IN ('Super Administrator','Administrator','Manager')));
            """,connection);
        command.Parameters.AddWithValue("id",input.Id); command.Parameters.AddWithValue("status",input.Status); command.Parameters.AddWithValue("actor",actorId); AddScope(command,scope);
        if(await command.ExecuteNonQueryAsync(cancellationToken)!=1) throw new InvalidOperationException("Task not found, outside your venue access, or not assigned to you.");
    }

    private static void AddScope(NpgsqlCommand command, VenueAccessScope scope)
    {
        command.Parameters.AddWithValue("restricted",scope.IsRestricted);
        command.Parameters.AddWithValue("venues",scope.AllowedVenueNames.ToArray());
    }
}
