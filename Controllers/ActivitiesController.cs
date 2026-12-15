using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseBoardMigration.Models;
using PulseBoardMigration.Services;
using System.Security.Claims;

namespace PulseBoardMigration.Controllers;

[Authorize]
public class ActivitiesController : Controller
{
    private readonly SupabaseClientFactory _factory;
    public ActivitiesController(SupabaseClientFactory factory) => _factory = factory;

    public async Task<IActionResult> Index(string tab = "", int? year = null, string? month = null)
    {
        var today = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTimeOffset.UtcNow, "America/Sao_Paulo");
        var selectedYear = year ?? today.Year;
        month ??= today.Month.ToString("00");
        if (!ModelState.IsValid || selectedYear is < 1 or > 9999 ||
            (month != "all" && month != "none" && !Enumerable.Range(1, 12).Any(m => m.ToString("00") == month)))
            return BadRequest("Período inválido.");
        var client = await _factory.CreateForCurrentUserAsync();
        var user = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var tasks = await WorkManagementService.ReadManagementTasksAsync(client, year: selectedYear, month: month);
        var boards = (await client.From<Board>().Get()).Models.Where(b => b.Status != "archived").ToList();
        var grid = new ActivityGrid(tasks, boards, (await client.From<Team>().Get()).Models,
            (await client.From<Profile>().Get()).Models, (await client.From<ClientAccount>().Get()).Models, user, tab ?? "", selectedYear, month);
        return View(grid);
    }

    [HttpPost]
    public async Task<IActionResult> Save(Guid? id, long version, string field, string? value,
        Guid? board, Guid? team, string? month, bool mine = false)
    {
        if (!ModelState.IsValid) return BadRequest("Valor inválido.");
        var client = await _factory.CreateForCurrentUserAsync();
        try
        {
            if (field == "create" && id == null)
                await client.Rpc("create_grid_activity", new { p_title = value, p_team = team?.ToString(), p_month = month, p_board = board, p_mine = mine });
            else if (id.HasValue)
            {
                if (field == "sla")
                {
                    if (!string.IsNullOrWhiteSpace(value) && (!int.TryParse(value, out var parsed) || parsed < 0 || parsed > 6000000))
                        return BadRequest("SLA inválido.");
                    var task = await client.From<PulseTask>().Where(x => x.Id == id.Value).Single();
                    if (task == null) return BadRequest("Atividade indisponível.");
                    if (!PulseBoardMigration.Domain.SlaRules.IsSupport(task.CustomFields.GetValueOrDefault("activity_project")?.ToString()) && !task.SlaMinutes.HasValue)
                        return BadRequest("SLA disponível para atividade de suporte.");
                    int? minutes = string.IsNullOrWhiteSpace(value) ? null : int.Parse(value);
                    var due = await SlaDeadlineService.CalculateAsync(client, task, minutes);
                    var saved = await client.Rpc("apply_sla_deadline_plan", new { p_task_id = id, p_expected_version = version, p_minutes = minutes, p_due_at = due });
                    return Json(new { version = saved.Content });
                }
                var result = await client.Rpc("edit_grid_activity", new { p_id = id, p_version = version, p_field = field, p_value = value });
                return Json(new { version = result.Content });
            }
            else return BadRequest("Selecione uma atividade.");
            return Ok();
        }
        catch (Postgrest.Exceptions.PostgrestException ex)
        {
            return BadRequest(BoardService.PostgrestMessage(ex, "Não foi possível salvar a atividade."));
        }
    }
}
