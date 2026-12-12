using CrmApp.Models;
using CrmApp.Security;
using CrmApp.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var platformPortConfigured = int.TryParse(builder.Configuration["PORT"], out var platformPort) && platformPort is > 0 and <= 65535;
if (platformPortConfigured)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{platformPort}");
}

var databaseHost = builder.Configuration["Database:Host"];
var databaseName = builder.Configuration["Database:Name"];
var databaseUser = builder.Configuration["Database:User"];
var databasePassword = builder.Configuration["Database:Password"];
if (string.IsNullOrWhiteSpace(databasePassword))
{
    throw new InvalidOperationException("Configure Database:Password with a secret provider or the Database__Password environment variable.");
}

if (builder.Environment.IsProduction())
{
    if (string.IsNullOrWhiteSpace(databaseHost) || databaseHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
        databaseHost is "127.0.0.1" or "::1")
    {
        throw new InvalidOperationException("Production requires a network-accessible PostgreSQL host; localhost is not supported.");
    }

    if (!string.Equals(databaseUser, "crm_app", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("Production database access must use the least-privilege crm_app role.");
    }
}

if (!Enum.TryParse<Npgsql.SslMode>(builder.Configuration["Database:SslMode"], true, out var sslMode) ||
    (builder.Environment.IsProduction() && sslMode is not (Npgsql.SslMode.Require or Npgsql.SslMode.VerifyCA or Npgsql.SslMode.VerifyFull)))
{
    throw new InvalidOperationException("Configure Database:SslMode. Production PostgreSQL connections require TLS (Require, VerifyCA, or VerifyFull).");
}

var connectionString = new NpgsqlConnectionStringBuilder
{
    Host = databaseHost ?? "127.0.0.1",
    Port = builder.Configuration.GetValue("Database:Port", 5432),
    Database = string.IsNullOrWhiteSpace(databaseName) ? "clubconnect_crm" : databaseName,
    Username = string.IsNullOrWhiteSpace(databaseUser) ? "crm_app" : databaseUser,
    Password = databasePassword,
    SslMode = sslMode,
    Pooling = true,
    Timeout = 10,
    CommandTimeout = 30
}.ConnectionString;
var dataSource = NpgsqlDataSource.Create(connectionString);

builder.Services.AddControllersWithViews(options => options.Filters.AddService<PermissionAuthorizationFilter>());
builder.Services.AddScoped<AccessControlStore>();
builder.Services.AddScoped<PermissionAuthorizationFilter>();
builder.Services.AddScoped<IPasswordHasher<ClubUser>, PasswordHasher<ClubUser>>();
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = CookieAuthenticationDefaults.CookiePrefix + CookieAuthenticationDefaults.AuthenticationScheme;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.LoginPath = "/Account/Login";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
    });
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("account", limiter =>
    {
        limiter.PermitLimit = 10;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
        limiter.AutoReplenishment = true;
    });
});
builder.Services.AddSingleton(dataSource);
builder.Services.AddSingleton<ContactStore>();
builder.Services.AddSingleton<MemberOperationsStore>();
builder.Services.AddSingleton<EventTicketStore>();
builder.Services.AddSingleton<GamingOperationsStore>();
builder.Services.AddSingleton<SupportTicketStore>();
builder.Services.AddSingleton<VenueAccessStore>();
builder.Services.AddSingleton<ModuleRecordStore>();
builder.Services.AddSingleton<GamerStore>();
builder.Services.AddSingleton<DashboardStore>();

var app = builder.Build();
await using (var startupConnection = await dataSource.OpenConnectionAsync())
{
    await using var startupCommand = new NpgsqlCommand("SELECT 1", startupConnection);
    await startupCommand.ExecuteScalarAsync();
}
app.Logger.LogInformation("PostgreSQL connection verified at startup for {DatabaseName} on {DatabaseHost}.",
    string.IsNullOrWhiteSpace(databaseName) ? "clubconnect_crm" : databaseName,
    string.IsNullOrWhiteSpace(databaseHost) ? "127.0.0.1" : databaseHost);

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (!platformPortConfigured)
{
    app.UseHttpsRedirection();
}

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapStaticAssets().AllowAnonymous();
app.MapGet("/health/ready", async (NpgsqlDataSource database, CancellationToken cancellationToken) =>
{
    await using var connection = await database.OpenConnectionAsync(cancellationToken);
    await using var command = new NpgsqlCommand("SELECT 1", connection);
    await command.ExecuteScalarAsync(cancellationToken);
    return Results.Ok(new { status = "ready", database = "connected" });
}).AllowAnonymous();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
