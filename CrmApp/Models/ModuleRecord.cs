using System.ComponentModel.DataAnnotations;

namespace CrmApp.Models;

public sealed class ModuleRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    [Required, StringLength(120)]
    [Display(Name = "Name")]
    public string Name { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    [Required, StringLength(40)]
    public string Status { get; set; } = "Active";

    [StringLength(120)]
    [Display(Name = "Venue or location")]
    public string? Venue { get; set; }

    [Display(Name = "Date and time")]
    public DateTimeOffset? ScheduledAt { get; set; }

    [Range(typeof(decimal), "0", "999999999")]
    public decimal? Amount { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record ClubModuleDefinition(
    string Slug,
    string Title,
    string Description,
    IReadOnlyList<string> Statuses,
    IReadOnlyList<ModuleRecord> SampleRecords);

public static class ClubModuleCatalog
{
    private static readonly string[] CommonStatuses =
    [
        "Active", "Scheduled", "In Progress", "Completed", "Maintenance",
        "Pending", "Paid", "Cancelled", "Resolved", "Draft", "Published"
    ];

    public static IReadOnlyList<ClubModuleDefinition> All { get; } =
    [
        new("organization", "Organization", "Manage club organizations and operating locations.", CommonStatuses,
        [new() { Name = "ClubNex Downtown", Description = "Primary club organization", Venue = "Downtown", Status = "Active" }]),
        new("venues", "Venues", "Manage club venues and their operating status.", CommonStatuses,
        [new() { Name = "Riverside Club", Description = "Main community club venue", Venue = "Riverside", Status = "Active" }, new() { Name = "City Gaming Hub", Description = "Gaming and events venue", Venue = "Central City", Status = "Active" }]),
        new("memberships", "Memberships", "Manage membership plans and member subscriptions.", CommonStatuses,
        [new() { Name = "Gold Membership", Description = "Annual premium membership plan", Amount = 9999, Status = "Active" }]),
        new("gaming-stations", "Gaming Stations", "Track stations, availability, and maintenance.", CommonStatuses,
        [new() { Name = "Station G-12", Description = "Gaming station 12", Venue = "City Gaming Hub", Status = "Active" }, new() { Name = "Station G-13", Description = "Awaiting hardware maintenance", Venue = "City Gaming Hub", Status = "Maintenance" }]),
        new("bookings", "Bookings", "Manage venue and gaming station reservations.", CommonStatuses,
        [new() { Name = "Evening station reservation", Description = "Member reservation for a gaming station", Venue = "City Gaming Hub", ScheduledAt = DateTimeOffset.UtcNow.AddDays(1), Status = "Scheduled" }]),
        new("gaming-sessions", "Gaming Sessions", "Review gaming sessions and their status.", CommonStatuses,
        [new() { Name = "Gaming Session 1286", Description = "Member gaming session", Venue = "City Gaming Hub", ScheduledAt = DateTimeOffset.UtcNow, Amount = 49, Status = "Completed" }]),
        new("tickets-events", "Tickets & Events", "Create events and manage ticketed activities.", CommonStatuses,
        [new() { Name = "Gaming Tournament 2025", Description = "Open club gaming tournament", Venue = "Riverside Club", ScheduledAt = DateTimeOffset.UtcNow.AddDays(3), Amount = 99, Status = "Scheduled" }]),
        new("rewards", "Rewards", "Manage loyalty rewards and member redemptions.", CommonStatuses,
        [new() { Name = "500 Point Voucher", Description = "Member loyalty points reward", Amount = 500, Status = "Active" }]),
        new("promotions", "Promotions", "Manage club offers and promotional codes.", CommonStatuses,
        [new() { Name = "Summer Welcome Offer", Description = "Welcome offer for new members", Status = "Active" }]),
        new("campaigns", "Campaigns", "Plan and track member communication campaigns.", CommonStatuses,
        [new() { Name = "April Member Newsletter", Description = "Monthly club news and updates", ScheduledAt = DateTimeOffset.UtcNow.AddDays(2), Status = "Draft" }]),
        new("payments-finance", "Payments & Finance", "Track payments and finance records.", CommonStatuses,
        [new() { Name = "Membership Renewal", Description = "Member subscription renewal", Amount = 199, Status = "Paid" }]),
        new("customer-support", "Customer Support", "Track member support requests and resolutions.", CommonStatuses,
        [new() { Name = "Access card request", Description = "Member requested a replacement access card", Status = "Pending" }]),
        new("employees", "Employees", "Manage club team members and staff records.", CommonStatuses,
        [new() { Name = "Sarah Mitchell", Description = "Club administrator", Venue = "Riverside Club", Status = "Active" }]),
        new("reports-analytics", "Reports & Analytics", "Organize saved reports and analytics requests.", CommonStatuses,
        [new() { Name = "Monthly Revenue Report", Description = "Monthly club revenue summary", Status = "Completed" }]),
        new("website-cms", "Website CMS", "Manage website content and publishing status.", CommonStatuses,
        [new() { Name = "Homepage Hero Banner", Description = "Club homepage promotional banner", Status = "Published" }]),
        new("settings", "Settings", "Manage club configuration records.", CommonStatuses,
        [new() { Name = "Club Operating Hours", Description = "Default operating hours configuration", Status = "Active" }]),
        new("draws", "Draw Management", "Manage club draws, schedules, entries and winner records.", CommonStatuses,
        [new() { Name = "Draw Management", Description = "Create and administer club prize draws. Configure actual draw dates and entries.", Status = "Draft" }]),
        new("system-monitoring", "System Monitoring", "Review application health, database connectivity and operational incidents.", CommonStatuses,
        [new() { Name = "Application Health", Description = "System monitoring dashboard. Live health checks are required for operational status.", Status = "Active" }])
    ];

    public static ClubModuleDefinition? Find(string? slug) =>
        All.FirstOrDefault(module => string.Equals(module.Slug, slug, StringComparison.OrdinalIgnoreCase));
}
