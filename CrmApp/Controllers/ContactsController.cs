using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace CrmApp.Controllers;

public sealed class ContactsController(ContactStore contactStore) : Controller
{
    public async Task<IActionResult> Index(string? search, CancellationToken cancellationToken)
    {
        var contacts = await contactStore.GetAllAsync(cancellationToken);
        var filtered = string.IsNullOrWhiteSpace(search)
            ? contacts
            : contacts.Where(contact =>
                contact.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                (contact.Email?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (contact.Phone?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (contact.Company?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        ViewBag.Search = search;
        ViewBag.TotalContacts = contacts.Count;
        ViewBag.Companies = contacts.Count(contact => !string.IsNullOrWhiteSpace(contact.Company));
        ViewBag.AddedThisMonth = contacts.Count(contact =>
            contact.CreatedAt.Month == DateTimeOffset.UtcNow.Month &&
            contact.CreatedAt.Year == DateTimeOffset.UtcNow.Year);
        return View(filtered);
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

        if (ModelState.IsValid && await contactStore.EmailExistsAsync(contact.Email, contact.Id, cancellationToken))
        {
            ModelState.AddModelError(nameof(contact.Email), "A member with this email address already exists.");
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

    private static bool IsEmailUniqueViolation(PostgresException exception) =>
        exception.SqlState == PostgresErrorCodes.UniqueViolation &&
        exception.ConstraintName is "members_email_key" or "ux_members_email_lower";
}
