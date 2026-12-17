using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseBoardMigration.Services;
using PulseBoardMigration.Security;
using System.Globalization;
using System.Security.Claims;

namespace PulseBoardMigration.Controllers;

[Authorize(Policy = PulsePolicies.ManagerOrAdmin)]
public class ManagementController : Controller
{
    private readonly WorkManagementService _service;

    public ManagementController(WorkManagementService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> Index(string? period, Guid? teamId, Guid? boardId, string? focus,
        string? month, Guid? personId, int? week)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Unauthorized();
        DateTime? reportMonth = null;
        if (period == null && focus == null)
        {
            var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Sao_Paulo");
            if (!DateTime.TryParseExact(month ?? today.ToString("yyyy-MM"), "yyyy-MM", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed) || parsed.Year is < 1900 or > 9998)
                return BadRequest("Mês inválido.");
            reportMonth = parsed;
        }
        var model = await _service.GetManagementAsync(userId, period, teamId, boardId, focus, reportMonth, personId, week);
        if (model == null) return Forbid();
        return reportMonth.HasValue ? View("Monthly", model) : View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Person(Guid id, string? period, Guid? teamId, Guid? boardId)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Unauthorized();
        var model = await _service.GetManagementPersonAsync(actorId, id);
        if (model == null) return NotFound();
        ViewData["ReturnPeriod"] = period;
        ViewData["ReturnTeamId"] = teamId;
        ViewData["ReturnBoardId"] = boardId;
        return View(model);
    }

    [HttpPost]
    public async Task<IActionResult> SaveCapacity(Guid userId, string? weeklyHours, bool returnToPerson = false,
        string? period = null, Guid? teamId = null, Guid? boardId = null)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Unauthorized();
        try
        {
            const NumberStyles hourFormat = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
            if (!ModelState.IsValid ||
                (!decimal.TryParse(weeklyHours, hourFormat, CultureInfo.InvariantCulture, out var hours) &&
                 !decimal.TryParse(weeklyHours, hourFormat, CultureInfo.CurrentCulture, out hours)))
                throw new InvalidOperationException("Informe uma capacidade semanal válida.");
            await _service.SaveWorkScheduleAsync(actorId, userId, (int)Math.Round(Math.Clamp(hours, 0, 168) * 60));
            TempData["Success"] = "Capacidade semanal atualizada.";
        }
        catch (Exception exception)
        {
            TempData["Error"] = exception.Message;
        }
        return returnToPerson
            ? RedirectToAction(nameof(Person), new { id = userId, period, teamId, boardId })
            : RedirectToAction(nameof(Index), new { period, teamId, boardId });
    }
}
