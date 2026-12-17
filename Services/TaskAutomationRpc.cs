using System.Globalization;
using System.Text.Json;
using Postgrest.Exceptions;
using Postgrest.Responses;
using PulseBoardMigration.Domain;

namespace PulseBoardMigration.Services;

internal static class TaskAutomationRpc
{
    internal const string Header = "x-pulseboard-automation-token";
    private const string ObservationCode = "PBA01";
    private const string ConflictCode = "PBA02";
    private const int MaxAttempts = 3;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<BaseResponse> ExecuteAsync(Supabase.Client service, Guid actor, string rpc,
        Func<Guid, Task<BaseResponse>> mutate)
    {
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var probe = await StageAsync(service, actor, rpc, null, null);
            try
            {
                return await mutate(probe);
            }
            catch (PostgrestException conflict) when (GetError(conflict)?.Code == ConflictCode)
            {
                continue;
            }
            catch (PostgrestException exception) when (GetError(exception)?.Code == ObservationCode)
            {
                var planJson = BuildPlan(GetError(exception)!.Details);
                var staged = await StageAsync(service, actor, rpc, planJson, probe);
                try
                {
                    return await mutate(staged);
                }
                catch (PostgrestException conflict) when (GetError(conflict)?.Code == ConflictCode)
                {
                    // A conflict guarantees that the preceding mutation was rolled back.
                }
            }
        }

        throw new InvalidOperationException("A tarefa ou as regras de automação mudaram. Atualize a página e tente novamente.");
    }

    private static async Task<Guid> StageAsync(Supabase.Client service, Guid actor, string rpc, string? plan, Guid? probe)
    {
        var token = await service.Rpc<Guid>("stage_task_automation", new
        {
            p_actor = actor, p_rpc = rpc, p_plan = plan, p_replace = probe
        });
        if (token == Guid.Empty)
            throw new InvalidOperationException("Não foi possível preparar as automações da tarefa.");
        return token;
    }

    private static string BuildPlan(string? details)
    {
        try
        {
            using var document = JsonDocument.Parse(details ?? "null");
            var entries = document.RootElement.EnumerateArray().Select(entry =>
            {
                var today = entry.GetProperty("today").Deserialize<DateOnly>(Json);
                var rules = entry.GetProperty("rules").Deserialize<TaskAutomationRule[]>(Json)!;
                var before = entry.GetProperty("before").Deserialize<TaskAutomationValues>(Json)!;
                var after = entry.GetProperty("after").Deserialize<TaskAutomationValues>(Json)!;
                var decision = TaskAutomationRules.Decide(today, before, after, rules);
                var task = entry.GetProperty("taskId").GetGuid();
                var version = entry.GetProperty("version").GetInt64();
                return new { key = string.Create(CultureInfo.InvariantCulture, $"{task}:{version}"), snapshot = entry, decision };
            }).ToDictionary(entry => entry.key, entry => new { entry.snapshot, entry.decision });
            if (entries.Count == 0)
                throw new InvalidOperationException("O banco não retornou as mudanças para avaliar as automações.");
            return JsonSerializer.Serialize(entries, Json);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidOperationException("O banco retornou uma avaliação de automações inválida.");
        }
    }

    private static DatabaseError? GetError(PostgrestException exception)
    {
        if (string.IsNullOrEmpty(exception.Content)) return null;
        try { return JsonSerializer.Deserialize<DatabaseError>(exception.Content, Json); }
        catch (JsonException) { return null; }
    }

    private sealed record DatabaseError(string Code, string? Details);
}
