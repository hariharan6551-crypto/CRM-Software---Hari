using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class AccountController : Controller
{
    private static readonly TimeSpan AuthenticationLifetime = TimeSpan.FromHours(8);
    private static readonly string CookieName = CookieAuthenticationDefaults.CookiePrefix + CookieAuthenticationDefaults.AuthenticationScheme;
    private readonly IConfiguration _configuration;
    private readonly IWebHostEnvironment _environment;
    private readonly UserStore _userStore;
    private readonly AccessControlStore _accessControlStore;
    private readonly IDataProtector _ticketProtector;

    public AccountController(IConfiguration configuration, IWebHostEnvironment environment, AccessControlStore accessControlStore, IDataProtectionProvider dataProtectionProvider)
    {
        _configuration = configuration;
        _environment = environment;
        _accessControlStore = accessControlStore;
        IPasswordHasher<ClubUser> passwordHasher = new PasswordHasher<ClubUser>();
        _userStore = new UserStore(configuration, passwordHasher);
        _ticketProtector = dataProtectionProvider.CreateProtector(
            "Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationMiddleware",
            CookieAuthenticationDefaults.AuthenticationScheme,
            "v2");
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        ViewData["ReturnUrl"] = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        return View(new LoginModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [EnableRateLimiting("account")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginModel model, string? returnUrl, CancellationToken cancellationToken)
    {
        ViewData["ReturnUrl"] = Url.IsLocalUrl(returnUrl) ? returnUrl : null;
        if (!ModelState.IsValid)
        {
            ClearPassword(model);
            return View(model);
        }

        var loginIdentifier = model.Username.Trim();
        var normalizedLogin = loginIdentifier.Contains('@', StringComparison.Ordinal)
            ? UserStore.NormalizeEmail(loginIdentifier)
            : loginIdentifier.ToLowerInvariant();
        try
        {
            var user = await _userStore.FindByLoginAsync(normalizedLogin, cancellationToken);
            var verification = _userStore.VerifyPassword(user, model.Password);
            await _accessControlStore.RecordLoginAsync(user?.Id, normalizedLogin,
                user is not null && user.IsActive && verification != PasswordVerificationResult.Failed,
                HttpContext.Connection.RemoteIpAddress, Request.Headers.UserAgent.ToString(), cancellationToken);
            if (user is null || !user.IsActive || verification == PasswordVerificationResult.Failed)
            {
                ModelState.AddModelError(string.Empty, "The email or password is incorrect.");
                ClearPassword(model);
                return View(model);
            }

            if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            {
                await _userStore.UpdatePasswordHashAsync(user, model.Password, cancellationToken);
            }

            IssueAuthenticationCookie(user, model.RememberMe);
            return Url.IsLocalUrl(returnUrl)
                ? LocalRedirect(returnUrl!)
                : RedirectToAction("Index", "Home");
        }
        catch (NpgsqlException)
        {
            ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Please try again later.");
            ClearPassword(model);
            return View(model);
        }
        catch (InvalidOperationException)
        {
            ModelState.AddModelError(string.Empty, "Sign-in is temporarily unavailable. Please try again later.");
            ClearPassword(model);
            return View(model);
        }
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Setup(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(GetConfiguredSetupKey()))
        {
            return NotFound();
        }

        try
        {
            return await _userStore.IsInitialSetupAvailableAsync(cancellationToken)
                    ? View(new InitialAdminSetupModel { DisplayName = "Hari" })
                    : NotFound();
        }
        catch (NpgsqlException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Account setup is temporarily unavailable.");
        }
        catch (InvalidOperationException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Account setup is temporarily unavailable.");
        }
    }

    [AllowAnonymous]
    [HttpPost]
    [EnableRateLimiting("account")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Setup(InitialAdminSetupModel model, CancellationToken cancellationToken)
    {
        var configuredKey = GetConfiguredSetupKey();
        if (string.IsNullOrEmpty(configuredKey))
        {
            return NotFound();
        }

        try
        {
            if (!await _userStore.IsInitialSetupAvailableAsync(cancellationToken))
            {
                return RedirectToAction(nameof(Login));
            }

            if (!IsSetupKeyValid(configuredKey, model.SetupKey))
            {
                ModelState.AddModelError(string.Empty, "Initial administrator setup could not be completed.");
                ClearSetupSecrets(model);
                return View(model);
            }

            if (!ModelState.IsValid)
            {
                ClearSetupSecrets(model);
                return View(model);
            }

            var result = await _userStore.CreateInitialAdministratorAsync(
                UserStore.NormalizeEmail(model.Email), "Hari", model.Password, cancellationToken);
            if (result == InitialAdminSetupResult.Created)
            {
                TempData["AccountMessage"] = "Administrator account created. Sign in to continue.";
                return RedirectToAction(nameof(Login));
            }

            if (result == InitialAdminSetupResult.AlreadyConfigured)
            {
                return RedirectToAction(nameof(Login));
            }

            ModelState.AddModelError(string.Empty, "Initial administrator setup could not be completed.");
            ClearSetupSecrets(model);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(model);
        }
        catch (NpgsqlException)
        {
            ModelState.AddModelError(string.Empty, "Initial administrator setup is temporarily unavailable.");
            ClearSetupSecrets(model);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(model);
        }
        catch (InvalidOperationException)
        {
            ModelState.AddModelError(string.Empty, "Initial administrator setup is temporarily unavailable.");
            ClearSetupSecrets(model);
            Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return View(model);
        }
    }

    [HttpGet]
    public IActionResult Profile(string? section = "profile")
    {
        ViewData["Section"] = section == "settings" ? "Account Settings" : "My Profile";
        ViewData["AccountRole"] = User.FindFirst(ClaimTypes.Role)?.Value ?? "Staff";
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public IActionResult Logout()
    {
        Response.Cookies.Delete(CookieName, CreateCookieOptions(DateTimeOffset.UtcNow));
        return RedirectToAction(nameof(Login));
    }

    private void IssueAuthenticationCookie(ClubUser user, bool rememberMe)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.DisplayName),
            new(ClaimTypes.Email, user.Email)
        };
        claims.AddRange(user.Roles.Select(role => new Claim(ClaimTypes.Role, role)));

        var identity = new ClaimsIdentity(
            claims,
            CookieAuthenticationDefaults.AuthenticationScheme,
            ClaimTypes.Name,
            ClaimTypes.Role);
        var principal = new ClaimsPrincipal(identity);
        var expiresAt = DateTimeOffset.UtcNow.Add(rememberMe ? TimeSpan.FromDays(30) : AuthenticationLifetime);
        var properties = new AuthenticationProperties
        {
            IsPersistent = rememberMe,
            ExpiresUtc = expiresAt,
            AllowRefresh = true
        };
        var ticket = new AuthenticationTicket(principal, properties, CookieAuthenticationDefaults.AuthenticationScheme);
        var protectedTicket = new TicketDataFormat(_ticketProtector).Protect(ticket);
        Response.Cookies.Append(CookieName, protectedTicket, CreateCookieOptions(expiresAt));
    }

    private CookieOptions CreateCookieOptions(DateTimeOffset expiresAt) => new()
    {
        HttpOnly = true,
        Secure = !_environment.IsDevelopment() || Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        IsEssential = true,
        Path = "/",
        Expires = expiresAt
    };

    private string? GetConfiguredSetupKey() => _configuration["Security:InitialAdminSetupKey"];

    private static bool IsSetupKeyValid(string configuredKey, string suppliedKey)
    {
        var expected = Encoding.UTF8.GetBytes(configuredKey);
        var actual = Encoding.UTF8.GetBytes(suppliedKey ?? string.Empty);
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private void ClearPassword(LoginModel model)
    {
        model.Password = string.Empty;
        ModelState.Remove(nameof(model.Password));
    }

    private void ClearSetupSecrets(InitialAdminSetupModel model)
    {
        model.Password = string.Empty;
        model.ConfirmPassword = string.Empty;
        model.SetupKey = string.Empty;
        ModelState.Remove(nameof(model.Password));
        ModelState.Remove(nameof(model.ConfirmPassword));
        ModelState.Remove(nameof(model.SetupKey));
    }
}
