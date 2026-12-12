using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class ContactsController(ContactStore contactStore) : Controller
{
    public async Task<IActionResult> Index(string? search)
    {
        var contacts = await contactStore.GetAllAsync();
        var filtered = string.IsNullOrWhiteSpace(search)
            ? contacts
            : contacts.Where(contact =>
                contact.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                contact.Email.Contains(search, StringComparison.OrdinalIgnoreCase) ||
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
    public async Task<IActionResult> Create(Contact contact)
    {
        if (!ModelState.IsValid)
        {
            return View(contact);
        }

        await contactStore.AddAsync(contact);
        TempData["Success"] = "Contact created.";
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Edit(Guid id)
    {
        var contact = await contactStore.GetAsync(id);
        return contact is null ? NotFound() : View(contact);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(Guid id, Contact contact)
    {
        if (id != contact.Id)
        {
            return BadRequest();
        }

        if (!ModelState.IsValid)
        {
            return View(contact);
        }

        if (!await contactStore.UpdateAsync(contact))
        {
            return NotFound();
        }

        TempData["Success"] = "Contact updated.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (!await contactStore.DeleteAsync(id))
        {
            return NotFound();
        }

        TempData["Success"] = "Contact deleted.";
        return RedirectToAction(nameof(Index));
    }
}
