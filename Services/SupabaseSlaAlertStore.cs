using System.Runtime.CompilerServices;
using System.Text.Json;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;

namespace PulseBoardMigration.Services;

/// <summary>Adaptador de persistência; decisões de atendimento permanecem no domínio C#.</summary>
public sealed class SupabaseSlaAlertStore : ISlaAlertStore
{
    private readonly SupabaseClientFactory _factory;
    public SupabaseSlaAlertStore(SupabaseClientFactory factory) => _factory = factory;

    public async IAsyncEnumerable<SlaAlertCandidate> ReadCandidatesAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var client = _factory.CreateServiceClient();
        var probe = await client.Rpc("sla_worker_probe", new { });
        if (string.IsNullOrWhiteSpace(probe.Content) || !JsonSerializer.Deserialize<bool>(probe.Content))
            throw new InvalidOperationException("Credencial de monitoramento sem acesso ao banco.");
        var boards = (await ReadAllAsync<Board>(client, x => x.Id)).ToDictionary(x => x.Id);
        var profiles = (await ReadAllAsync<Profile>(client, x => x.Id)).ToDictionary(x => x.Id);
        var holidays = await ReadAllAsync<CompanyHoliday>(client, x => x.Id);
        var tasks = await WorkManagementService.ReadManagementTasksAsync(client);
        foreach (var task in tasks.Where(t => t.Status != "done" && t.SlaDueAt.HasValue))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!boards.TryGetValue(task.BoardId, out var board))
                throw new InvalidOperationException("Quadro do SLA não encontrado.");
            var team = profiles.GetValueOrDefault(board.OwnerId)?.TeamId;
            var applicable = holidays.Where(h => h.TeamId == null || h.TeamId == team)
                .Select(h => DateOnly.FromDateTime(h.HolidayDate)).ToHashSet();
            var due = task.SlaDueAt!.Value;
            var utc = due.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(due, DateTimeKind.Utc) : due.ToUniversalTime();
            yield return new(task.Id, task.BoardId, task.Title, new DateTimeOffset(utc), task.SlaRevision,
                task.RowVersion, task.AssignedTo, task.AccountableOwnerId, board.OwnerId, applicable);
        }
    }

    private static async Task<List<T>> ReadAllAsync<T>(Supabase.Client client, Func<T, Guid> id)
        where T : Postgrest.Models.BaseModel, new()
    {
        const int size = 250;
        var result = new List<T>();
        Guid? last = null;
        while (true)
        {
            var query = client.From<T>().Order("id", Postgrest.Constants.Ordering.Ascending).Limit(size);
            if (last.HasValue) query = query.Filter("id", Postgrest.Constants.Operator.GreaterThan, last.Value.ToString());
            var page = (await query.Get()).Models;
            result.AddRange(page);
            if (page.Count < size) return result;
            last = id(page[^1]);
        }
    }

    public async Task<bool> ApplyAsync(SlaAlertPlan plan, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = await _factory.CreateServiceClient().Rpc("apply_sla_alert_plan", new
        {
            p_task_id = plan.TaskId, p_expected_version = plan.ExpectedVersion,
            p_expected_revision = plan.ExpectedRevision, p_expected_due = plan.ExpectedDueAt,
            p_recipient = plan.RecipientId, p_level = plan.Level, p_dedup = plan.DeduplicationKey
        });
        if (string.IsNullOrWhiteSpace(result.Content))
            throw new InvalidOperationException("A gravação do alerta não retornou resultado.");
        return JsonSerializer.Deserialize<bool>(result.Content);
    }
}
