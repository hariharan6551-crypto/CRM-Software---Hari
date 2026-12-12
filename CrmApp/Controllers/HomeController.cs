using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using CrmApp.Models;

namespace CrmApp.Controllers;

public class HomeController : Controller
{
    public IActionResult Index(string? section)
    {
        ViewBag.ActiveSection = string.IsNullOrWhiteSpace(section) ? "Overview" : section;
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
