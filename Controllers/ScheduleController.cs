using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseBoardMigration.Services;
using PulseBoardMigration.Security;
using PulseBoardMigration.Models;
using System.Globalization;

namespace PulseBoardMigration.Controllers;

[Authorize(Policy = PulsePolicies.ManagerOrAdmin)]
public class ScheduleController : Controller
{
    private readonly WorkManagementService _service;
    private readonly SupabaseClientFactory _factory;

    public ScheduleController(WorkManagementService service, SupabaseClientFactory factory)
    {
        _service = service;
        _factory = factory;
    }

    public async Task<IActionResult> Index(DateTime? from, DateTime? to)
    {
        return View(await _service.GetCompanyScheduleAsync(from, to));
    }

    public async Task<IActionResult> Calendar(string? month, Guid? team, Guid? person)
    {
        var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Sao_Paulo");
        if (!DateTime.TryParseExact(month ?? today.ToString("yyyy-MM"), "yyyy-MM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date.Year is < 1901 or > 9998)
            return BadRequest("Mês inválido.");
        var client = await _factory.CreateForCurrentUserAsync();
        var tasks = await WorkManagementService.ReadManagementTasksAsync(client);
        var model = new CalendarViewModel(date, team, person, tasks,
            (await client.From<Profile>().Get()).Models,
            (await client.From<Team>().Get()).Models,
            (await client.From<Board>().Get()).Models);
        return View(model);
    }
}
