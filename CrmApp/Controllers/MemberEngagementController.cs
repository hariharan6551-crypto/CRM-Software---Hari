using System.Security.Claims;
using CrmApp.Models;
using CrmApp.Services;
using Microsoft.AspNetCore.Mvc;

namespace CrmApp.Controllers;

public sealed class MemberEngagementController(MemberEngagementStore store):Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewBag.Success=TempData["Success"];ViewBag.Error=TempData["Error"];
        var actor=Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        return View(await store.GetPageAsync(actor,cancellationToken));
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> LogInteraction(MemberInteractionInput input,CancellationToken cancellationToken)
    {
        if(!ModelState.IsValid) TempData["Error"]="Complete the required interaction details.";
        else try{await store.LogInteractionAsync(input,Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!),cancellationToken);TempData["Success"]="Member interaction recorded."; }
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Index));
    }
    [HttpPost,ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateFollowUp(MemberFollowUpUpdateInput input,CancellationToken cancellationToken)
    {
        if(!ModelState.IsValid) TempData["Error"]="Choose a valid follow-up status.";
        else try{await store.UpdateFollowUpAsync(input,cancellationToken);TempData["Success"]="Follow-up updated.";}
        catch(InvalidOperationException ex){TempData["Error"]=ex.Message;}
        return RedirectToAction(nameof(Index));
    }
}
