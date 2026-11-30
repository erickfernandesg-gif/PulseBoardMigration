using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseBoardMigration.Services;
using PulseBoardMigration.Security;

namespace PulseBoardMigration.Controllers;

[Authorize(Policy = PulsePolicies.ManagerOrAdmin)]
public class ScheduleController : Controller
{
    private readonly WorkManagementService _service;

    public ScheduleController(WorkManagementService service) => _service = service;

    public async Task<IActionResult> Index(DateTime? from, DateTime? to)
    {
        return View(await _service.GetCompanyScheduleAsync(from, to));
    }
}
