using CrmApp.Models;
using CrmApp.Security;
using CrmApp.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
// Vercel terminates HTTPS at its edge and forwards the original scheme to the container.
// Honor the forwarded scheme so secure antiforgery/authentication cookies work behind the proxy.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});
var platformPortConfigured = int.TryParse(builder.Configuration["PORT"], out var platformPort) && platformPort is > 0 and <= 65535;
if (platformPortConfigured)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{platformPort}");
}

var connectionString = PostgresConnectionStringFactory.Create(
    builder.Configuration, builder.Environment.IsProduction());
var databaseConnection = new NpgsqlConnectionStringBuilder(connectionString);
var dataSource = NpgsqlDataSource.Create(connectionString);
var dataProtectionEncryptionKey = builder.Configuration["CLUBNEX_DATA_PROTECTION_KEY"];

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
builder.Services.AddDataProtection().SetApplicationName("CLUBNEX");
builder.Services.Configure<KeyManagementOptions>(options =>
    options.XmlRepository = new PostgresXmlRepository(dataSource, dataProtectionEncryptionKey));
builder.Services.AddSingleton<ContactStore>();
builder.Services.AddSingleton<MemberOperationsStore>();
builder.Services.AddSingleton<EventTicketStore>();
builder.Services.AddSingleton<GamingOperationsStore>();
builder.Services.AddSingleton<SupportTicketStore>();
builder.Services.AddSingleton<VenueAccessStore>();
builder.Services.AddSingleton<ModuleRecordStore>();
builder.Services.AddSingleton<MembershipPackageStore>();
builder.Services.AddSingleton<GamerStore>();
builder.Services.AddSingleton<DashboardStore>();
builder.Services.AddSingleton<NexoConversationStore>();
builder.Services.AddHttpClient<NexoAiService>(client => client.Timeout = TimeSpan.FromSeconds(25));

var app = builder.Build();
// The production crm_app role is intentionally not a schema owner. Schema changes belong
// to reviewed database migrations; application startup must only verify connectivity.
await using (var startupConnection = await dataSource.OpenConnectionAsync())
{
    await using var startupCommand = new NpgsqlCommand("SELECT 1", startupConnection);
    await startupCommand.ExecuteScalarAsync();
}
app.Logger.LogInformation("PostgreSQL connection verified at startup for {DatabaseName} on {DatabaseHost}.",
    databaseConnection.Database, databaseConnection.Host);

// Configure the HTTP request pipeline. This must run before HTTPS/HSTS, auth and antiforgery.
app.UseForwardedHeaders();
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
    return Results.Ok(new { status = "ready", database = "connected", aiConfigured = (!string.IsNullOrWhiteSpace(app.Configuration["NEXO_AI_API_KEY"]) || !string.IsNullOrWhiteSpace(app.Configuration["OPENAI_API_KEY"]) || !string.IsNullOrWhiteSpace(app.Configuration["NEON_AI_GATEWAY_TOKEN"])) && (!string.IsNullOrWhiteSpace(app.Configuration["NEXO_AI_MODEL"]) || !string.IsNullOrWhiteSpace(app.Configuration["OPENAI_MODEL"]) || !string.IsNullOrWhiteSpace(app.Configuration["NEON_AI_GATEWAY_MODEL"])) });
}).AllowAnonymous();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();
