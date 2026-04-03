using Microsoft.AspNetCore.Mvc;
using TransactionPortal.Models;
using TransactionPortal.Services;

namespace TransactionPortal.Controllers;

public class HomeController : Controller
{
    private readonly PortalQueryService _service;

    public HomeController(PortalQueryService service)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] PortalFilter filter)
    {
        if (string.IsNullOrWhiteSpace(filter.Category))
        {
            filter.Category = "Incoming Transactions";
        }

        var model = await _service.BuildDashboardAsync(filter);
        return View(model);
    }
}
