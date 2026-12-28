using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class PosController(PosStore store,AccessControlStore access):Controller
{
 public async Task<IActionResult> Index(CancellationToken ct){ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];return View(await store.GetPageAsync(await Scope(ct),ct));}
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> Checkout(PosOrderInput input,CancellationToken ct)
 {
  if(!ModelState.IsValid)TempData["Error"]="Complete the sale details and at least one valid line item.";
  else try{var id=await store.CreateOrderAsync(input,Actor(),await Scope(ct),ct);return RedirectToAction(nameof(Receipt),new{id});}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Index));
 }
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> Refund(PosRefundInput input,CancellationToken ct)
 {
  if(!ModelState.IsValid)TempData["Error"]="Enter a reason for the refund.";
  else try{await store.RefundAsync(input,Actor(),await Scope(ct),ct);TempData["Success"]="Refund recorded and order updated.";}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Receipt),new{id=input.OrderId});
 }
 public async Task<IActionResult> Receipt(Guid id,CancellationToken ct){ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];var receipt=await store.GetReceiptAsync(id,await Scope(ct),ct);return receipt is null?NotFound():View(receipt);}
 private Guid Actor()=>Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 private Task<VenueAccessScope> Scope(CancellationToken ct)=>access.GetVenueScopeAsync(Actor(),ct);
}
