using System.Globalization;
using System.Security.Claims;
using System.Text;
using CrmApp.Models;
using CrmApp.Security;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class ContactsController(ContactStore contactStore, AccessControlStore accessControlStore) : Controller
{
    public async Task<IActionResult> Index(string? search, CancellationToken cancellationToken)
    {
        var contacts = await contactStore.GetAllAsync(cancellationToken);
        ViewBag.CanExport = await CanExportMembersAsync(cancellationToken);
        var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var filtered = normalizedSearch is null
            ? contacts
            : contacts.Where(contact =>
                contact.Name.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ||
                (contact.Email?.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (contact.Phone?.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (contact.Company?.Contains(normalizedSearch, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        ViewBag.Search = normalizedSearch;
        ViewBag.TotalContacts = contacts.Count;
        ViewBag.Companies = contacts.Count(contact => !string.IsNullOrWhiteSpace(contact.Company));
        ViewBag.AddedThisMonth = contacts.Count(contact =>
            contact.CreatedAt.Month == DateTimeOffset.UtcNow.Month &&
            contact.CreatedAt.Year == DateTimeOffset.UtcNow.Year);
        return View(filtered);
    }

    [HttpGet]
    public async Task<IActionResult> Export(string? search, CancellationToken cancellationToken)
    {
        var actorId = GetAuthenticatedUserId();
        if (actorId is null || !await accessControlStore.IsAuthorizedAsync(actorId.Value, "members", "export", cancellationToken))
        {
            return Forbid();
        }

        var records = await contactStore.GetExportRecordsAsync(search, cancellationToken);
        await contactStore.RecordMemberExportAsync(actorId.Value, records.Count,
            !string.IsNullOrWhiteSpace(search), cancellationToken);
        var csv = BuildCsv(records);
        var fileName = $"clubnex-members-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        return File(new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetBytes(csv), "text/csv; charset=utf-8", fileName);
    }

    public IActionResult Create() => View(new Contact());

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(Contact contact, CancellationToken cancellationToken)
    {
        if (ModelState.IsValid && await contactStore.EmailExistsAsync(contact.Email, cancellationToken: cancellationToken))
        {
            ModelState.AddModelError(nameof(contact.Email), "A member with this email address already exists.");
        }
        if (ModelState.IsValid && await contactStore.PhoneExistsAsync(contact.Phone, cancellationToken: cancellationToken))
        {
            ModelState.AddModelError(nameof(contact.Phone), "A live member with this phone number already exists.");
        }

        if (!ModelState.IsValid)
        {
            return View(contact);
        }

        try
        {
            await contactStore.AddAsync(contact, cancellationToken);
        }
        catch (PostgresException exception) when (IsEmailUniqueViolation(exception))
        {
            ModelState.AddModelError(nameof(contact.Email), "A member with this email address already exists.");
            return View(contact);
        }
        catch (PostgresException exception) when (IsPhoneUniqueViolation(exception))
        {
            ModelState.AddModelError(nameof(contact.Phone), "A live member with this phone number already exists.");
            return View(contact);
        }
        catch (PostgresException exception) when (IsGamingTierCheckViolation(exception))
        {
            ModelState.AddModelError(nameof(contact.GamingTier), "Select a supported tier: Bronze, Silver, Gold, Platinum, or VIP.");
            return View(contact);
        }

        TempData["Success"] = "Member saved from the submitted details. No membership or payment was created without an actual package and verified transaction.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(Guid id)
    {
        var contact = await contactStore.GetAsync(id);
        return contact is null ? NotFound() : View(contact);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, Contact contact, CancellationToken cancellationToken)
    {
        if (id != contact.Id)
        {
            return BadRequest();
        }

        // Older or cached clients may submit the edit form without the membership-status field.
        // Preserve the stored value rather than silently resetting it to the model default.
        if (!Request.HasFormContentType || !Request.Form.ContainsKey(nameof(Contact.MembershipStatus)))
        {
            var existingContact = await contactStore.GetAsync(id, cancellationToken);
            if (existingContact is null)
            {
                return NotFound();
            }

            contact.MembershipStatus = existingContact.MembershipStatus;
        }

        if (ModelState.IsValid && await contactStore.EmailExistsAsync(contact.Email, contact.Id, cancellationToken))
        {
            ModelState.AddModelError(nameof(contact.Email), "A member with this email address already exists.");
        }
        if (ModelState.IsValid && await contactStore.PhoneExistsAsync(contact.Phone, contact.Id, cancellationToken))
        {
            ModelState.AddModelError(nameof(contact.Phone), "A live member with this phone number already exists.");
        }

        if (!ModelState.IsValid)
        {
            return View(contact);
        }

        try
        {
            if (!await contactStore.UpdateAsync(contact, cancellationToken))
            {
                return NotFound();
            }
        }
        catch (PostgresException exception) when (IsEmailUniqueViolation(exception))
        {
            ModelState.AddModelError(nameof(contact.Email), "A member with this email address already exists.");
            return View(contact);
        }
        catch (PostgresException exception) when (IsPhoneUniqueViolation(exception))
        {
            ModelState.AddModelError(nameof(contact.Phone), "A live member with this phone number already exists.");
            return View(contact);
        }
        catch (PostgresException exception) when (IsGamingTierCheckViolation(exception))
        {
            ModelState.AddModelError(nameof(contact.GamingTier), "Select a supported tier: Bronze, Silver, Gold, Platinum, or VIP.");
            return View(contact);
        }

        TempData["Success"] = "Member updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!await contactStore.DeleteAsync(id, cancellationToken))
        {
            return NotFound();
        }

        TempData["Success"] = "Member deactivated and membership cancelled.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<bool> CanExportMembersAsync(CancellationToken cancellationToken)
    {
        var actorId = GetAuthenticatedUserId();
        return actorId is not null &&
               await accessControlStore.IsAuthorizedAsync(actorId.Value, "members", "export", cancellationToken);
    }

    private Guid? GetAuthenticatedUserId() =>
        Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId) ? actorId : null;

    private static string BuildCsv(IEnumerable<MemberExportRecord> records)
    {
        var builder = new StringBuilder();
        AppendCsvRow(builder,
        [
            "Member number", "Full name", "Email", "Company", "Mobile number", "Address line 1",
            "Address line 2", "City", "State / province", "Postal code", "Country code", "Birthday",
            "Gamer pass card", "Card created date", "Verified gaming tier", "SMS", "Email communication",
            "Push notifications", "Door access", "Notes", "Created at (UTC)"
        ]);
        foreach (var record in records)
        {
            AppendCsvRow(builder,
            [
                record.MemberNumber, record.FullName, record.Email, record.Company, record.Phone,
                record.AddressLine1, record.AddressLine2, record.City, record.StateProvince, record.PostalCode,
                record.CountryCode, record.Birthday?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                record.GamerPassCard, record.CardCreatedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                record.GamingTier, FormatBoolean(record.EnableSms), FormatBoolean(record.EnableEmail),
                FormatBoolean(record.EnablePush), FormatBoolean(record.EnableDoorAccess), record.Notes,
                record.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)
            ]);
        }

        return builder.ToString();
    }

    private static void AppendCsvRow(StringBuilder builder, IEnumerable<string?> fields)
    {
        builder.AppendJoin(',', fields.Select(EscapeCsvField));
        builder.Append("\r\n");
    }

    private static string EscapeCsvField(string? value)
    {
        var field = value ?? string.Empty;
        var firstNonWhitespace = 0;
        while (firstNonWhitespace < field.Length && char.IsWhiteSpace(field[firstNonWhitespace]))
        {
            firstNonWhitespace++;
        }

        if (firstNonWhitespace < field.Length && field[firstNonWhitespace] is '=' or '+' or '-' or '@')
        {
            field = "'" + field;
        }

        return $"\"{field.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static string FormatBoolean(bool value) => value ? "true" : "false";

    private static bool IsEmailUniqueViolation(PostgresException exception) =>
        exception.SqlState == PostgresErrorCodes.UniqueViolation &&
        exception.ConstraintName is "members_email_key" or "ux_members_email_lower" or "ux_members_email_lower_live";

    private static bool IsPhoneUniqueViolation(PostgresException exception) =>
        exception.SqlState == PostgresErrorCodes.UniqueViolation &&
        exception.ConstraintName == "ux_members_phone_digits_live";

    private static bool IsGamingTierCheckViolation(PostgresException exception) =>
        exception.SqlState == PostgresErrorCodes.CheckViolation &&
        exception.ConstraintName == "ck_members_gaming_tier";
}
