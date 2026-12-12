using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class DashboardStore(NpgsqlDataSource dataSource)
{
    public async Task<DashboardViewModel> GetAsync(bool canViewMembers, bool canViewMemberships,
        bool canViewFinancialData, bool canViewGaming, bool canViewRewards, bool canViewEvents,
        CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null)
    {
        long totalMembers;
        long activeMembers;
        long expiringMembers;
        long expiredMembers;
        long gamingSessionsToday;
        long loyaltyPointsIssued;
        long machinesOnline;
        long machinesInUse;
        long machinesMaintenance;
        long machinesOffline;
        long syntheticGamerCount;
        long syntheticRenewalsNext30Days;

        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            await using var command = new NpgsqlCommand("""
                SELECT
                    CASE WHEN @can_view_members THEN (SELECT count(*) FROM clubcrm.members) ELSE 0 END,
                    CASE WHEN @can_view_memberships THEN (SELECT count(*) FROM clubcrm.memberships AS membership
                     JOIN clubcrm.members AS member ON member.id = membership.member_id
                     WHERE membership.status IN ('Active', 'Expiring Soon')
                       AND membership.expires_at > now() + interval '30 days'
                       AND member.membership_status NOT IN ('Inactive', 'Suspended')) ELSE 0 END,
                    CASE WHEN @can_view_memberships THEN (SELECT count(*) FROM clubcrm.memberships AS membership
                     JOIN clubcrm.members AS member ON member.id = membership.member_id
                     WHERE membership.status IN ('Active', 'Expiring Soon')
                       AND membership.expires_at > now()
                       AND membership.expires_at <= now() + interval '30 days'
                       AND member.membership_status NOT IN ('Inactive', 'Suspended')) ELSE 0 END,
                    CASE WHEN @can_view_memberships THEN (SELECT count(*) FROM clubcrm.memberships AS membership
                     JOIN clubcrm.members AS member ON member.id = membership.member_id
                     WHERE (membership.status = 'Expired' OR membership.expires_at <= now())
                       AND member.membership_status NOT IN ('Inactive', 'Suspended')) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_activities AS activity
                     LEFT JOIN clubcrm.gaming_machines AS station ON station.id = activity.machine_id
                     WHERE activity.started_at >= date_trunc('day', now())
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_rewards THEN (SELECT COALESCE(sum(points_change), 0)
                     FROM clubcrm.loyalty_transactions WHERE points_change > 0) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'Online'
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'In Use'
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'Maintenance'
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'Offline'
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_members THEN (SELECT count(*) FROM clubnex.gamers WHERE record_status='TEST') ELSE 0 END,
                    CASE WHEN @can_view_members THEN (SELECT count(*) FROM clubnex.gamers
                       WHERE record_status='TEST' AND renewal_date >= current_date
                         AND renewal_date <= current_date + interval '30 days') ELSE 0 END;
                """, connection);
            command.Parameters.AddWithValue("can_view_members", canViewMembers && !(venueScope?.IsRestricted ?? false));
            command.Parameters.AddWithValue("can_view_memberships", canViewMemberships && !(venueScope?.IsRestricted ?? false));
            command.Parameters.AddWithValue("can_view_rewards", canViewRewards && !(venueScope?.IsRestricted ?? false));
            command.Parameters.AddWithValue("can_view_gaming", canViewGaming);
            command.Parameters.AddWithValue("venue_restricted", venueScope?.IsRestricted ?? false);
            command.Parameters.AddWithValue("allowed_venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
                venueScope?.AllowedVenueNames.ToArray() ?? []);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The PostgreSQL dashboard metrics query returned no row.");
            }

            totalMembers = reader.GetInt64(0);
            activeMembers = reader.GetInt64(1);
            expiringMembers = reader.GetInt64(2);
            expiredMembers = reader.GetInt64(3);
            gamingSessionsToday = reader.GetInt64(4);
            loyaltyPointsIssued = reader.GetInt64(5);
            machinesOnline = reader.GetInt64(6);
            machinesInUse = reader.GetInt64(7);
            machinesMaintenance = reader.GetInt64(8);
            machinesOffline = reader.GetInt64(9);
            syntheticGamerCount = reader.GetInt64(10);
            syntheticRenewalsNext30Days = reader.GetInt64(11);
        }

        var (revenueByCurrency, paymentsMissingCurrency) = canViewFinancialData
            ? await GetRevenueByCurrencyAsync(cancellationToken)
            : (Array.Empty<CurrencyRevenueSummary>(), 0L);
        var recentTransactions = canViewFinancialData
            ? await GetRecentTransactionsAsync(cancellationToken)
            : [];
        var upcomingEvents = canViewEvents
            ? await GetUpcomingEventsAsync(cancellationToken, venueScope)
            : [];
        return new DashboardViewModel
        {
            TotalMembers = canViewMembers ? totalMembers : 0,
            ActiveMembers = canViewMemberships ? activeMembers : 0,
            ExpiringMembers = canViewMemberships ? expiringMembers : 0,
            ExpiredMembers = canViewMemberships ? expiredMembers : 0,
            RevenueByCurrency = revenueByCurrency,
            CompletedPaymentsMissingCurrency = paymentsMissingCurrency,
            GamingSessionsToday = canViewGaming ? gamingSessionsToday : 0,
            LoyaltyPointsIssued = canViewRewards ? loyaltyPointsIssued : 0,
            MachinesOnline = canViewGaming ? machinesOnline : 0,
            MachinesInUse = canViewGaming ? machinesInUse : 0,
            MachinesMaintenance = canViewGaming ? machinesMaintenance : 0,
            MachinesOffline = canViewGaming ? machinesOffline : 0,
            SyntheticGamerCount = canViewMembers ? syntheticGamerCount : 0,
            SyntheticRenewalsNext30Days = canViewMembers ? syntheticRenewalsNext30Days : 0,
            CanViewMembers = canViewMembers,
            CanViewMemberships = canViewMemberships,
            CanViewFinancialData = canViewFinancialData,
            CanViewGaming = canViewGaming,
            CanViewRewards = canViewRewards,
            CanViewEvents = canViewEvents,
            LastUpdatedUtc = DateTimeOffset.UtcNow,
            RecentTransactions = canViewFinancialData ? recentTransactions : [],
            UpcomingEvents = canViewEvents ? upcomingEvents : []
        };
    }

    private async Task<(IReadOnlyList<CurrencyRevenueSummary> Revenue, long MissingCurrency)> GetRevenueByCurrencyAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT currency_code::text,
                   COALESCE(sum(amount) FILTER (WHERE created_at >= date_trunc('day', now())), 0),
                   COALESCE(sum(amount), 0)
            FROM clubcrm.payment_transactions
            WHERE status = 'Completed' AND currency_code IS NOT NULL
              AND created_at >= date_trunc('month', now())
            GROUP BY currency_code
            ORDER BY currency_code;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var revenue = new List<CurrencyRevenueSummary>();
        while (await reader.ReadAsync(cancellationToken))
        {
            revenue.Add(new CurrencyRevenueSummary(reader.GetString(0).Trim(), reader.GetDecimal(1), reader.GetDecimal(2)));
        }

        await reader.DisposeAsync();
        await using var missingCurrencyCommand = new NpgsqlCommand("""
            SELECT count(*) FROM clubcrm.payment_transactions
            WHERE status = 'Completed' AND currency_code IS NULL
              AND created_at >= date_trunc('month', now());
            """, connection);
        var missingCurrency = (long)(await missingCurrencyCommand.ExecuteScalarAsync(cancellationToken) ?? 0L);
        return (revenue, missingCurrency);
    }

    private async Task<IReadOnlyList<DashboardTransaction>> GetRecentTransactionsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT p.created_at, COALESCE(m.full_name, 'Unassigned'), p.transaction_type,
                   p.amount, p.currency_code, p.status
            FROM clubcrm.payment_transactions p
            LEFT JOIN clubcrm.members m ON m.id = p.member_id
            ORDER BY p.created_at DESC
            LIMIT 8;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var transactions = new List<DashboardTransaction>();
        while (await reader.ReadAsync(cancellationToken))
        {
            transactions.Add(new DashboardTransaction(
                reader.GetFieldValue<DateTimeOffset>(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetDecimal(3),
                reader.IsDBNull(4) ? null : reader.GetString(4).Trim(),
                reader.GetString(5)));
        }

        return transactions;
    }

    private async Task<IReadOnlyList<ModuleRecord>> GetUpcomingEventsAsync(CancellationToken cancellationToken, VenueAccessScope? venueScope)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT id, name, description, status, venue, scheduled_at, amount, created_at
            FROM clubcrm.club_module_records
            WHERE module_slug = 'tickets-events' AND scheduled_at >= now()
              AND (@venue_restricted = false OR venue = ANY(@allowed_venues))
            ORDER BY scheduled_at
            LIMIT 5;
            """, connection);
        command.Parameters.AddWithValue("venue_restricted", venueScope?.IsRestricted ?? false);
        command.Parameters.AddWithValue("allowed_venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            venueScope?.AllowedVenueNames.ToArray() ?? []);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var events = new List<ModuleRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            events.Add(new ModuleRecord
            {
                Id = reader.GetGuid(0),
                Name = reader.GetString(1),
                Description = reader.IsDBNull(2) ? null : reader.GetString(2),
                Status = reader.GetString(3),
                Venue = reader.IsDBNull(4) ? null : reader.GetString(4),
                ScheduledAt = reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                Amount = reader.IsDBNull(6) ? null : reader.GetDecimal(6),
                CreatedAt = reader.GetFieldValue<DateTimeOffset>(7)
            });
        }

        return events;
    }
}
