using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;
namespace CrmApp.Controllers;
public sealed class ProcurementController(ProcurementStore store,AccessControlStore access):Controller
{
 public async Task<IActionResult> Index(CancellationToken ct){ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];return View(await store.GetPageAsync(await Scope(ct),ct));}
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> AddSupplier(SupplierInput x,CancellationToken ct){if(!ModelState.IsValid)TempData["Error"]="Complete the required supplier details.";else try{await store.AddSupplierAsync(x,Actor(),await Scope(ct),ct);TempData["Success"]="Supplier saved.";}catch(InvalidOperationException e){TempData["Error"]=e.Message;}return RedirectToAction(nameof(Index));}
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> CreateOrder(PurchaseOrderInput x,CancellationToken ct){if(!ModelState.IsValid)TempData["Error"]="Select a venue and supplier.";else try{await store.CreateOrderAsync(x,Actor(),await Scope(ct),ct);TempData["Success"]="Draft purchase order created. Add inventory lines before receiving.";}catch(InvalidOperationException e){TempData["Error"]=e.Message;}return RedirectToAction(nameof(Index));}
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> AddLine(PurchaseOrderLineInput x,CancellationToken ct){if(!ModelState.IsValid)TempData["Error"]="Enter a valid item, quantity and unit cost.";else try{await store.AddLineAsync(x,await Scope(ct),ct);TempData["Success"]="Purchase order line saved.";}catch(InvalidOperationException e){TempData["Error"]=e.Message;}return RedirectToAction(nameof(Index));}
 [HttpPost,ValidateAntiForgeryToken] public async Task<IActionResult> Receive(PurchaseOrderReceiveInput x,CancellationToken ct){if(!ModelState.IsValid)TempData["Error"]="Select a valid purchase order.";else try{await store.ReceiveAsync(x,Actor(),await Scope(ct),ct);TempData["Success"]="Purchase order received. Inventory quantities and stock ledger updated.";}catch(InvalidOperationException e){TempData["Error"]=e.Message;}return RedirectToAction(nameof(Index));}
 private Guid Actor()=>Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 private Task<VenueAccessScope> Scope(CancellationToken ct)=>access.GetVenueScopeAsync(Actor(),ct);
}