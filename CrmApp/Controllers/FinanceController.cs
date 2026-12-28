using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
namespace CrmApp.Controllers;
public sealed class FinanceController(FinanceStore store,AccessControlStore access):Controller
{
 public async Task<IActionResult> Index(CancellationToken ct){var scope=await Scope(ct);ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];ViewBag.Venues=await store.GetVenuesAsync(scope,ct);return View(await store.GetPageAsync(scope,ct));}
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> CreateExpense(ExpenseInput x,CancellationToken ct){if(!ModelState.IsValid)TempData["Error"]="Complete the required expense details.";else try{await store.CreateExpenseAsync(x,Actor(),await Scope(ct),ct);TempData["Success"]="Expense recorded as Draft and awaits approval.";}catch(InvalidOperationException e){TempData["Error"]=e.Message;}return RedirectToAction(nameof(Index));}
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Approve(Guid id,CancellationToken ct)=>await Change(id,"Approved",ct);
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> MarkPaid(Guid id,CancellationToken ct)=>await Change(id,"Paid",ct);
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Reject(Guid id,CancellationToken ct)=>await Change(id,"Rejected",ct);
 private async Task<IActionResult> Change(Guid id,string status,CancellationToken ct){try{await store.SetStatusAsync(id,status,Actor(),await Scope(ct),ct);TempData["Success"]="Expense status updated to "+status+".";}catch(InvalidOperationException e){TempData["Error"]=e.Message;}return RedirectToAction(nameof(Index));}
 private Guid Actor()=>Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 private Task<VenueAccessScope> Scope(CancellationToken ct)=>access.GetVenueScopeAsync(Actor(),ct);
}