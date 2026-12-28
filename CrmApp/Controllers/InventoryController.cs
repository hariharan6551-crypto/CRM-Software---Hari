using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class InventoryController(InventoryStore store,AccessControlStore accessControlStore):Controller
{
 public async Task<IActionResult> Index(CancellationToken cancellationToken)
 {
  ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];
  return View(await store.GetPageAsync(await GetScopeAsync(cancellationToken),cancellationToken));
 }
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> AddItem(InventoryItemInput input,CancellationToken cancellationToken)
 {
  if(!ModelState.IsValid)TempData["Error"]="Complete the required item details.";
  else try{await store.AddItemAsync(input,Actor(),await GetScopeAsync(cancellationToken),cancellationToken);TempData["Success"]="Inventory item created. Add opening stock using Stock adjustment.";}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Index));
 }
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> AdjustStock(InventoryStockInput input,CancellationToken cancellationToken)
 {
  if(!ModelState.IsValid)TempData["Error"]="Enter a valid stock quantity and reason.";
  else try{await store.AdjustStockAsync(input,Actor(),await GetScopeAsync(cancellationToken),cancellationToken);TempData["Success"]="Stock movement recorded and on-hand quantity updated.";}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Index));
 }
 private Guid Actor()=>Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
 private Task<VenueAccessScope> GetScopeAsync(CancellationToken ct)=>accessControlStore.GetVenueScopeAsync(Actor(),ct);
}
