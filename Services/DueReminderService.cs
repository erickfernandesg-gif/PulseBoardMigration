using System.Globalization;
using System.Text.Json;
using PulseBoardMigration.Domain;

namespace PulseBoardMigration.Services;

public sealed class DueReminderService
{
    private const int PageSize = 200;
    private readonly SupabaseClientFactory _clientFactory;

    public DueReminderService(SupabaseClientFactory clientFactory) => _clientFactory = clientFactory;

    public async Task<int> GenerateAsync(DateTimeOffset now, Guid? recipientId, CancellationToken cancellationToken)
    {
        var client = _clientFactory.CreateServiceClient();
        var cutoff = DueReminderRules.CandidateCutoff(now).ToString("O", CultureInfo.InvariantCulture);
        var applied = 0;
        Guid? after = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await client.Rpc("read_due_reminder_candidates", new
            {
                p_before = cutoff, p_recipient = recipientId, p_after = after, p_limit = PageSize
            });
            using var document = JsonDocument.Parse(response.Content!);
            var rows = document.RootElement;
            var plans = new List<DueReminderPlan>();
            foreach (var row in rows.EnumerateArray())
            {
                var id = row.GetProperty("task_id").GetGuid();
                after = id;
                var candidate = new DueReminderCandidate(id, row.GetProperty("row_version").GetInt64(),
                    row.GetProperty("due_at").GetDateTimeOffset(),
                    ReadRecipient(row, "assignee"), ReadRecipient(row, "owner"));
                plans.AddRange(DueReminderRules.Plan(candidate, now, recipientId));
            }

            if (plans.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var written = await client.Rpc("apply_due_reminder_plans", new
                {
                    p_plans = plans.Select(plan => new
                    {
                        task_id = plan.TaskId, row_version = plan.RowVersion,
                        due_at = plan.DueAt.ToString("O", CultureInfo.InvariantCulture),
                        recipient_id = plan.RecipientId, type = plan.Type, title = plan.Title,
                        priority = plan.Priority, deduplication_key = plan.DeduplicationKey
                    }).ToArray()
                });
                applied += JsonSerializer.Deserialize<int>(written.Content!);
            }

            if (rows.GetArrayLength() < PageSize) return applied;
        }
    }

    private static DueReminderRecipient ReadRecipient(JsonElement row, string role)
    {
        var id = row.GetProperty(role + "_id");
        return new(id.ValueKind == JsonValueKind.Null ? null : id.GetGuid(),
            row.GetProperty(role + "_active").GetBoolean(),
            row.GetProperty(role + "_in_app").GetBoolean(),
            row.GetProperty(role + "_due_reminders").GetBoolean());
    }
}
