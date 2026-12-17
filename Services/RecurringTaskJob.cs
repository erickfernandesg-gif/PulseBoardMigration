using System.Globalization;
using System.Text.Json;
using PulseBoardMigration.Domain;

namespace PulseBoardMigration.Services;

public sealed class RecurringTaskJob : IScheduledOperation
{
    private const int PageSize = 200;
    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web);
    private readonly SupabaseClientFactory _factory;

    public RecurringTaskJob(SupabaseClientFactory factory) => _factory = factory;
    public TimeSpan Interval => TimeSpan.FromMinutes(15);

    public async Task<int> RunAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var client = _factory.CreateServiceClient();
        Guid? after = null;
        string? afterDue = null;
        var applied = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await client.Rpc("read_recurring_task_candidates", new
            {
                p_now = Timestamp(now), p_after_due = afterDue, p_after = after, p_limit = PageSize
            });
            var rules = JsonSerializer.Deserialize<RecurrenceRow[]>(response.Content!, ResponseJson)!;
            foreach (var rule in rules)
            {
                cancellationToken.ThrowIfCancellationRequested();
                after = rule.Id;
                afterDue = Timestamp(rule.NextRunAt);
                var plan = RecurringTaskPlanner.Plan(new(rule.NextRunAt, rule.Cadence, rule.IntervalCount, rule.EndsAt,
                    rule.MaxOccurrences, rule.OccurrencesCreated, rule.TimeZone, rule.DueAfterDays,
                    rule.TargetStatus, rule.Columns), now);

                var saved = await client.Rpc("apply_recurring_task_plan", new
                {
                    p_id = rule.Id, p_rule_version = rule.RuleVersion, p_board_version = rule.BoardVersion,
                    p_status = plan?.Status,
                    p_scheduled_at = plan is null ? null : Timestamp(plan.ScheduledAt),
                    p_next_run_at = plan is null ? null : Timestamp(plan.NextRunAt),
                    p_start_date = plan?.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    p_due_date = plan?.DueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    p_active_after_insert = plan?.ActiveAfterInsert,
                    p_active_after_conflict = plan?.ActiveAfterConflict
                });
                if (JsonSerializer.Deserialize<bool>(saved.Content!)) applied++;
            }

            if (rules.Length < PageSize) return applied;
        }
    }

    private static string Timestamp(DateTimeOffset value) => value.ToString("O", CultureInfo.InvariantCulture);

    private sealed record RecurrenceRow(Guid Id, string RuleVersion, string BoardVersion, DateTimeOffset NextRunAt,
        string Cadence, int IntervalCount, DateTimeOffset? EndsAt, int? MaxOccurrences, int OccurrencesCreated,
        string TimeZone, int DueAfterDays, string TargetStatus, string[] Columns);
}
