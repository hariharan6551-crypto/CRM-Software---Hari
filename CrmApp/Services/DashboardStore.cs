using CrmApp.Models;
using Npgsql;
using NpgsqlTypes;

namespace CrmApp.Services;

public sealed class DashboardStore(NpgsqlDataSource dataSource)
{
    private bool testData;
    private string RecordStatus => testData ? "TEST" : "LIVE";

    // A separate instance keeps the registered singleton on LIVE data.
    public DashboardStore ForTestData() => new(dataSource) { testData = true };

    public async Task<DashboardViewModel> GetAsync(bool canViewMembers, bool canViewMemberships,
        bool canViewFinancialData, bool canViewGaming, bool canViewRewards, bool canViewEvents,
        CancellationToken cancellationToken = default, VenueAccessScope? venueScope = null,
        bool canViewVenueAccess = false, bool canViewCampaigns = false, bool canViewPromotions = false,
        IReadOnlyList<string>? visibleModuleSlugs = null)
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
        long testMembers;

        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            await using var command = new NpgsqlCommand("""
                SELECT
                    CASE WHEN @can_view_members THEN (SELECT count(*) FROM clubcrm.members WHERE record_status = @record_status) ELSE 0 END,
                    CASE WHEN @can_view_memberships THEN (SELECT count(*) FROM clubcrm.memberships AS membership
                     JOIN clubcrm.members AS member ON member.id = membership.member_id AND member.record_status = @record_status
                     WHERE membership.status IN ('Active', 'Expiring Soon')
                       AND membership.expires_at > now() + interval '30 days'
                       AND member.membership_status NOT IN ('Inactive', 'Suspended', 'Self-Excluded', 'Partial-Excluded')) ELSE 0 END,
                    CASE WHEN @can_view_memberships THEN (SELECT count(*) FROM clubcrm.memberships AS membership
                     JOIN clubcrm.members AS member ON member.id = membership.member_id AND member.record_status = @record_status
                     WHERE membership.status IN ('Active', 'Expiring Soon')
                       AND membership.expires_at > now()
                       AND membership.expires_at <= now() + interval '30 days'
                       AND member.membership_status NOT IN ('Inactive', 'Suspended', 'Self-Excluded', 'Partial-Excluded')) ELSE 0 END,
                    CASE WHEN @can_view_memberships THEN (SELECT count(*) FROM clubcrm.memberships AS membership
                     JOIN clubcrm.members AS member ON member.id = membership.member_id AND member.record_status = @record_status
                     WHERE (membership.status = 'Expired' OR membership.expires_at <= now())
                       AND member.membership_status NOT IN ('Inactive', 'Suspended', 'Self-Excluded', 'Partial-Excluded')) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_activities AS activity
                     LEFT JOIN clubcrm.gaming_machines AS station ON station.id = activity.machine_id
                     WHERE activity.started_at >= date_trunc('day', now())
                       AND (activity.member_id IS NULL OR EXISTS (SELECT 1 FROM clubcrm.members member WHERE member.id = activity.member_id AND member.record_status = @record_status))
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_rewards THEN (SELECT COALESCE(sum(points_change), 0)
                     FROM clubcrm.loyalty_transactions AS loyalty
                     JOIN clubcrm.members AS member ON member.id = loyalty.member_id AND member.record_status = @record_status
                     WHERE loyalty.points_change > 0) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'Online' AND (station.machine_number LIKE 'TEST-%') = @test_data
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'In Use' AND (station.machine_number LIKE 'TEST-%') = @test_data
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'Maintenance' AND (station.machine_number LIKE 'TEST-%') = @test_data
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_gaming THEN (SELECT count(*) FROM clubcrm.gaming_machines AS station WHERE station.status = 'Offline' AND (station.machine_number LIKE 'TEST-%') = @test_data
                       AND (@venue_restricted = false OR station.venue = ANY(@allowed_venues))) ELSE 0 END,
                    CASE WHEN @can_view_members THEN (SELECT count(*) FROM clubcrm.members WHERE record_status = 'TEST') ELSE 0 END;
                """, connection);
            AddMode(command);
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
            testMembers = reader.GetInt64(10);
        }

        var canViewScopedMembers = canViewMembers && !(venueScope?.IsRestricted ?? false);
        var canViewScopedMemberships = canViewMemberships && !(venueScope?.IsRestricted ?? false);
        var revenueTask = canViewFinancialData
            ? GetRevenueByCurrencyAsync(cancellationToken)
            : Task.FromResult(((IReadOnlyList<CurrencyRevenueSummary>)Array.Empty<CurrencyRevenueSummary>(), 0L));
        var recentTransactionsTask = canViewFinancialData
            ? GetRecentTransactionsAsync(cancellationToken)
            : Task.FromResult<IReadOnlyList<DashboardTransaction>>([]);
        var upcomingEventsTask = canViewEvents
            ? GetUpcomingEventsAsync(cancellationToken, venueScope)
            : Task.FromResult<IReadOnlyList<ModuleRecord>>([]);
        var paymentTrendTask = canViewFinancialData
            ? GetDailyCompletedPaymentCountsAsync(cancellationToken)
            : Task.FromResult<IReadOnlyList<DashboardDayCount>>([]);
        var sessionTrendTask = canViewGaming
            ? GetDailyGamingSessionCountsAsync(cancellationToken, venueScope)
            : Task.FromResult<IReadOnlyList<DashboardDayCount>>([]);
        var membershipBreakdownTask = canViewScopedMemberships
            ? GetMembershipStatusBreakdownAsync(cancellationToken)
            : Task.FromResult<IReadOnlyList<DashboardCategoryCount>>([]);
        var occupancyTask = canViewVenueAccess
            ? GetVenueOccupancyAsync(venueScope, cancellationToken)
            : Task.FromResult<IReadOnlyList<DashboardVenueOccupancy>>([]);
        var marketingTask = canViewCampaigns || canViewPromotions
            ? GetMarketingSummaryAsync(canViewCampaigns, canViewPromotions, venueScope, cancellationToken)
            : Task.FromResult(new DashboardMarketingSummary(0, 0, 0, 0));
        var moduleRecordsTask = visibleModuleSlugs is { Count: > 0 }
            ? GetModuleRecordSummariesAsync(visibleModuleSlugs, venueScope, cancellationToken)
            : Task.FromResult<IReadOnlyList<DashboardModuleRecordSummary>>([]);

        await Task.WhenAll(revenueTask, recentTransactionsTask, upcomingEventsTask,
            paymentTrendTask, sessionTrendTask, membershipBreakdownTask, occupancyTask, marketingTask, moduleRecordsTask);
        var (revenueByCurrency, paymentsMissingCurrency) = await revenueTask;
        var recentTransactions = await recentTransactionsTask;
        var upcomingEvents = await upcomingEventsTask;
        var paymentTrend = await paymentTrendTask;
        var sessionTrend = await sessionTrendTask;
        var membershipBreakdown = await membershipBreakdownTask;
        var venueOccupancy = await occupancyTask;
        var marketingSummary = await marketingTask;
        var moduleRecordSummaries = await moduleRecordsTask;
        return new DashboardViewModel
        {
            TotalMembers = canViewScopedMembers ? totalMembers : 0,
            TestMembers = canViewMembers ? testMembers : 0,
            ActiveMembers = canViewScopedMemberships ? activeMembers : 0,
            ExpiringMembers = canViewScopedMemberships ? expiringMembers : 0,
            ExpiredMembers = canViewScopedMemberships ? expiredMembers : 0,
            RevenueByCurrency = revenueByCurrency,
            CompletedPaymentsMissingCurrency = paymentsMissingCurrency,
            CompletedPaymentsByDay = paymentTrend,
            GamingSessionsByDay = sessionTrend,
            MembershipStatusBreakdown = membershipBreakdown,
            GamingSessionsToday = canViewGaming ? gamingSessionsToday : 0,
            LoyaltyPointsIssued = canViewRewards ? loyaltyPointsIssued : 0,
            MachinesOnline = canViewGaming ? machinesOnline : 0,
            MachinesInUse = canViewGaming ? machinesInUse : 0,
            MachinesMaintenance = canViewGaming ? machinesMaintenance : 0,
            MachinesOffline = canViewGaming ? machinesOffline : 0,
            VisitorsToday = canViewVenueAccess ? venueOccupancy.Sum(venue => venue.VisitorsToday) : 0,
            VenueOccupancy = venueOccupancy,
            CanViewVenueAccess = canViewVenueAccess,
            CanViewMembers = canViewScopedMembers,
            CanViewMemberships = canViewScopedMemberships,
            CanViewFinancialData = canViewFinancialData,
            CanViewGaming = canViewGaming,
            CanViewRewards = canViewRewards,
            CanViewEvents = canViewEvents,
            CanViewCampaigns = canViewCampaigns,
            CanViewPromotions = canViewPromotions,
            TotalCampaigns = marketingSummary.TotalCampaigns,
            PublishedCampaigns = marketingSummary.PublishedCampaigns,
            TotalPromotions = marketingSummary.TotalPromotions,
            ActivePromotions = marketingSummary.ActivePromotions,
            ModuleRecordSummaries = moduleRecordSummaries,
            LastUpdatedUtc = DateTimeOffset.UtcNow,
            RecentTransactions = canViewFinancialData ? recentTransactions : [],
            UpcomingEvents = canViewEvents ? upcomingEvents : []
        };
    }



    private async Task<IReadOnlyList<DashboardModuleRecordSummary>> GetModuleRecordSummariesAsync(
        IReadOnlyList<string> visibleModuleSlugs, VenueAccessScope? venueScope,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT module_slug, count(*)
            FROM clubcrm.club_module_records
            WHERE module_slug = ANY(@visible_modules)
              AND (name LIKE 'TEST %') = @test_data
              AND (@venue_restricted = false OR
                   (module_slug = 'venues' AND name = ANY(@allowed_venues)) OR
                   (module_slug <> 'venues' AND venue = ANY(@allowed_venues)))
            GROUP BY module_slug
            ORDER BY module_slug;
            """, connection);
        AddMode(command);
        command.Parameters.AddWithValue("visible_modules", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            visibleModuleSlugs.ToArray());
        command.Parameters.AddWithValue("venue_restricted", venueScope?.IsRestricted ?? false);
        command.Parameters.AddWithValue("allowed_venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            venueScope?.AllowedVenueNames.ToArray() ?? []);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var summaries = new List<DashboardModuleRecordSummary>();
        while (await reader.ReadAsync(cancellationToken))
            summaries.Add(new DashboardModuleRecordSummary(reader.GetString(0), reader.GetInt64(1)));
        return summaries;
    }

    private async Task<DashboardMarketingSummary> GetMarketingSummaryAsync(
        bool canViewCampaigns, bool canViewPromotions, VenueAccessScope? venueScope,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT
                CASE WHEN @can_view_campaigns THEN (
                    SELECT count(*) FROM clubcrm.campaigns AS campaign
                    WHERE (@venue_restricted = false OR campaign.venue_id IS NULL OR EXISTS (
                        SELECT 1 FROM clubcrm.venues AS venue
                        WHERE venue.id = campaign.venue_id AND venue.name = ANY(@allowed_venues))))
                ELSE 0 END,
                CASE WHEN @can_view_campaigns THEN (
                    SELECT count(*) FROM clubcrm.campaigns AS campaign
                    WHERE campaign.status = 'Published'
                      AND (@venue_restricted = false OR campaign.venue_id IS NULL OR EXISTS (
                        SELECT 1 FROM clubcrm.venues AS venue
                        WHERE venue.id = campaign.venue_id AND venue.name = ANY(@allowed_venues))))
                ELSE 0 END,
                CASE WHEN @can_view_promotions THEN (
                    SELECT count(*) FROM clubcrm.promotions AS promotion
                    WHERE (@venue_restricted = false OR promotion.venue_id IS NULL OR EXISTS (
                        SELECT 1 FROM clubcrm.venues AS venue
                        WHERE venue.id = promotion.venue_id AND venue.name = ANY(@allowed_venues))))
                ELSE 0 END,
                CASE WHEN @can_view_promotions THEN (
                    SELECT count(*) FROM clubcrm.promotions AS promotion
                    WHERE promotion.is_enabled = true AND promotion.status = 'Active'
                      AND (promotion.starts_at IS NULL OR promotion.starts_at <= now())
                      AND (promotion.ends_at IS NULL OR promotion.ends_at >= now())
                      AND (@venue_restricted = false OR promotion.venue_id IS NULL OR EXISTS (
                        SELECT 1 FROM clubcrm.venues AS venue
                        WHERE venue.id = promotion.venue_id AND venue.name = ANY(@allowed_venues))))
                ELSE 0 END;
            """, connection);
        AddMode(command);
        command.Parameters.AddWithValue("can_view_campaigns", canViewCampaigns);
        command.Parameters.AddWithValue("can_view_promotions", canViewPromotions);
        command.Parameters.AddWithValue("venue_restricted", venueScope?.IsRestricted ?? false);
        command.Parameters.AddWithValue("allowed_venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            venueScope?.AllowedVenueNames.ToArray() ?? []);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The PostgreSQL marketing dashboard query returned no row.");
        }

        return new DashboardMarketingSummary(reader.GetInt64(0), reader.GetInt64(1),
            reader.GetInt64(2), reader.GetInt64(3));
    }

    private async Task<IReadOnlyList<DashboardVenueOccupancy>> GetVenueOccupancyAsync(
        VenueAccessScope? venueScope, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT venue.name, venue.max_capacity,
                   count(entry.id) FILTER (WHERE entry.exited_at IS NULL),
                   count(entry.id) FILTER (WHERE entry.entered_at >= current_date
                       AND entry.access_type IN ('Guest', 'Visitor', 'Temporary Access')),
                   CASE WHEN venue.max_capacity > 0 THEN
                       count(entry.id) FILTER (WHERE entry.exited_at IS NULL) * 100.0 / venue.max_capacity
                   ELSE NULL END
            FROM clubcrm.venues AS venue
            LEFT JOIN clubcrm.venue_entries AS entry ON entry.venue_id = venue.id
              AND (entry.member_id IS NULL OR EXISTS (SELECT 1 FROM clubcrm.members member WHERE member.id = entry.member_id AND member.record_status = @record_status))
              AND (entry.host_member_id IS NULL OR EXISTS (SELECT 1 FROM clubcrm.members host WHERE host.id = entry.host_member_id AND host.record_status = @record_status))
            WHERE venue.is_active AND (@restricted = false OR venue.name = ANY(@allowed_venues))
            GROUP BY venue.id, venue.name, venue.max_capacity
            ORDER BY venue.name;
            """, connection);
        AddMode(command);
        command.Parameters.AddWithValue("restricted", venueScope?.IsRestricted ?? false);
        command.Parameters.AddWithValue("allowed_venues", venueScope?.AllowedVenueNames.ToArray() ?? []);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var venues = new List<DashboardVenueOccupancy>();
        while (await reader.ReadAsync(cancellationToken))
        {
            venues.Add(new DashboardVenueOccupancy(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt32(1),
                reader.GetInt64(2), reader.GetInt64(3), reader.IsDBNull(4) ? null : reader.GetDecimal(4)));
        }
        return venues;
    }

    private async Task<IReadOnlyList<DashboardDayCount>> GetDailyCompletedPaymentCountsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT days.day::date, count(payment.id)
            FROM generate_series((current_date - 6)::timestamp, current_date::timestamp, interval '1 day') AS days(day)
            LEFT JOIN clubcrm.payment_transactions AS payment
              ON payment.created_at >= days.day
             AND payment.created_at < days.day + interval '1 day'
             AND payment.status = 'Completed'
             AND (payment.member_id IS NULL OR EXISTS (SELECT 1 FROM clubcrm.members member WHERE member.id = payment.member_id AND member.record_status = @record_status))
            GROUP BY days.day
            ORDER BY days.day;
            """, connection);
        AddMode(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var points = new List<DashboardDayCount>(7);
        while (await reader.ReadAsync(cancellationToken))
        {
            points.Add(new DashboardDayCount(DateOnly.FromDateTime(reader.GetDateTime(0)), reader.GetInt64(1)));
        }

        return points;
    }

    private async Task<IReadOnlyList<DashboardDayCount>> GetDailyGamingSessionCountsAsync(
        CancellationToken cancellationToken, VenueAccessScope? venueScope)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT days.day::date, count(activity.id)
            FROM generate_series((current_date - 6)::timestamp, current_date::timestamp, interval '1 day') AS days(day)
            LEFT JOIN clubcrm.gaming_activities AS activity
              ON activity.started_at >= days.day
             AND activity.started_at < days.day + interval '1 day'
             AND (activity.member_id IS NULL OR EXISTS (SELECT 1 FROM clubcrm.members member WHERE member.id = activity.member_id AND member.record_status = @record_status))
             AND (@venue_restricted = false OR EXISTS (
                 SELECT 1 FROM clubcrm.gaming_machines AS station
                 WHERE station.id = activity.machine_id AND station.venue = ANY(@allowed_venues)))
            GROUP BY days.day
            ORDER BY days.day;
            """, connection);
        AddMode(command);
        command.Parameters.AddWithValue("venue_restricted", venueScope?.IsRestricted ?? false);
        command.Parameters.AddWithValue("allowed_venues", NpgsqlDbType.Array | NpgsqlDbType.Varchar,
            venueScope?.AllowedVenueNames.ToArray() ?? []);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var points = new List<DashboardDayCount>(7);
        while (await reader.ReadAsync(cancellationToken))
        {
            points.Add(new DashboardDayCount(DateOnly.FromDateTime(reader.GetDateTime(0)), reader.GetInt64(1)));
        }

        return points;
    }

    private async Task<IReadOnlyList<DashboardCategoryCount>> GetMembershipStatusBreakdownAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT status_category, count(*)
            FROM (
                SELECT CASE
                    WHEN member.membership_status IN ('Suspended', 'Self-Excluded', 'Partial-Excluded', 'Inactive')
                        THEN member.membership_status
                    WHEN membership.status = 'Cancelled' THEN 'Cancelled'
                    WHEN membership.expires_at <= now() OR membership.status = 'Expired' THEN 'Expired'
                    WHEN membership.expires_at <= now() + interval '30 days' OR membership.status = 'Expiring Soon'
                        THEN 'Expiring Soon'
                    ELSE 'Active'
                END AS status_category
                FROM clubcrm.memberships AS membership
                JOIN clubcrm.members AS member ON member.id = membership.member_id
                WHERE member.record_status = @record_status
            ) AS live_memberships
            GROUP BY status_category
            ORDER BY CASE status_category
                WHEN 'Active' THEN 1 WHEN 'Expiring Soon' THEN 2 WHEN 'Expired' THEN 3
                WHEN 'Inactive' THEN 4 WHEN 'Suspended' THEN 5
                WHEN 'Self-Excluded' THEN 6 WHEN 'Partial-Excluded' THEN 7 WHEN 'Cancelled' THEN 8 ELSE 9 END;
            """, connection);
        AddMode(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var categories = new List<DashboardCategoryCount>();
        while (await reader.ReadAsync(cancellationToken))
        {
            categories.Add(new DashboardCategoryCount(reader.GetString(0), reader.GetInt64(1)));
        }

        return categories;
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
              AND ((member_id IS NULL AND COALESCE(metadata->>'classification', 'LIVE') = @record_status) OR EXISTS (SELECT 1 FROM clubcrm.members member WHERE member.id = payment_transactions.member_id AND member.record_status = @record_status))
            GROUP BY currency_code
            ORDER BY currency_code;
            """, connection);
        AddMode(command);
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
              AND created_at >= date_trunc('month', now())
              AND ((member_id IS NULL AND COALESCE(metadata->>'classification', 'LIVE') = @record_status) OR EXISTS (SELECT 1 FROM clubcrm.members member WHERE member.id = payment_transactions.member_id AND member.record_status = @record_status));
            """, connection);
        AddMode(missingCurrencyCommand);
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
            LEFT JOIN clubcrm.members m ON m.id = p.member_id AND m.record_status = @record_status
            WHERE (p.member_id IS NULL AND COALESCE(p.metadata->>'classification', 'LIVE') = @record_status) OR m.id IS NOT NULL
            ORDER BY p.created_at DESC
            LIMIT 8;
            """, connection);
        AddMode(command);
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
            WHERE module_slug = 'tickets-events' AND scheduled_at >= now() AND (name LIKE 'TEST %') = @test_data
              AND (@venue_restricted = false OR venue = ANY(@allowed_venues))
            ORDER BY scheduled_at
            LIMIT 5;
            """, connection);
        AddMode(command);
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
    private void AddMode(NpgsqlCommand command)
    {
        command.Parameters.AddWithValue("record_status", RecordStatus);
        command.Parameters.AddWithValue("test_data", testData);
    }
}
