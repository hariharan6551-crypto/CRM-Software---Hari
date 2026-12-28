using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class CampaignsController(CampaignStore store):Controller
{
 public async Task<IActionResult> Index(CancellationToken ct)
 {
  ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];
  return View(await store.GetPageAsync(ct));
 }
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> Create(CampaignInput input,CancellationToken ct)
 {
  if(!ModelState.IsValid)TempData["Error"]="Complete the required campaign details.";
  else try{await store.CreateCampaignAsync(input,Actor(),ct);TempData["Success"]="Campaign saved as Draft. No messages have been sent.";}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Index));
 }
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> Schedule(CampaignScheduleInput input,CancellationToken ct)
 {
  if(!ModelState.IsValid)TempData["Error"]="Select a valid future schedule time.";
  else try{await store.ScheduleAsync(input,ct);TempData["Success"]="Campaign scheduled. Delivery remains disabled until a verified provider is connected.";}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Index));
 }
 [HttpPost,ValidateAntiForgeryToken]
 public async Task<IActionResult> SaveTemplate(CampaignTemplateInput input,CancellationToken ct)
 {
  if(!ModelState.IsValid)TempData["Error"]="Complete the required template details.";
  else try{await store.SaveTemplateAsync(input,Actor(),ct);TempData["Success"]="Campaign template saved.";}
  catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
  return RedirectToAction(nameof(Index));
 }
 private Guid Actor()=>Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
