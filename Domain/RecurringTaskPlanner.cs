namespace PulseBoardMigration.Domain;

public sealed record RecurringTaskSchedule(DateTimeOffset NextRunAt, string Cadence, int IntervalCount,
    DateTimeOffset? EndsAt, int? MaxOccurrences, int OccurrencesCreated, string TimeZone,
    int DueAfterDays, string TargetStatus, IReadOnlyList<string> Columns);

public sealed record RecurringTaskPlan(string Status, DateTimeOffset ScheduledAt, DateTimeOffset NextRunAt,
    DateOnly StartDate, DateOnly DueDate, bool ActiveAfterInsert, bool ActiveAfterConflict);

public static class RecurringTaskPlanner
{
    public static RecurringTaskPlan? Plan(RecurringTaskSchedule rule, DateTimeOffset now)
    {
        if (rule.NextRunAt > now)
            throw new ArgumentOutOfRangeException(nameof(rule), "A recorrência ainda não venceu.");

        if (HasEnded(rule, rule.NextRunAt, rule.OccurrencesCreated)) return null;

        var status = rule.Columns.Contains(rule.TargetStatus)
            ? rule.TargetStatus
            : rule.Columns.FirstOrDefault(column => column != "done");
        if (status is null) return null;

        // The previous cron advanced intervals in UTC. The rule's zone defines the civil dates.
        var scheduled = rule.NextRunAt.ToUniversalTime();
        var following = Advance(scheduled, rule);
        while (following <= now)
        {
            scheduled = following;
            following = Advance(scheduled, rule);
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZone);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(scheduled, zone).DateTime);
        return new(status, scheduled, following, day, day.AddDays(rule.DueAfterDays),
            !HasEnded(rule, following, rule.OccurrencesCreated + 1),
            !HasEnded(rule, following, rule.OccurrencesCreated));
    }

    private static bool HasEnded(RecurringTaskSchedule rule, DateTimeOffset next, int count) =>
        (rule.EndsAt.HasValue && next > rule.EndsAt.Value)
        || (rule.MaxOccurrences.HasValue && count >= rule.MaxOccurrences.Value);

    private static DateTimeOffset Advance(DateTimeOffset date, RecurringTaskSchedule rule)
    {
        if (rule.IntervalCount < 1) throw new ArgumentOutOfRangeException(nameof(rule));
        return rule.Cadence switch
        {
            "daily" => date.AddDays(rule.IntervalCount),
            "weekly" => date.AddDays(7 * rule.IntervalCount),
            _ => date.AddMonths(rule.IntervalCount)
        };
    }
}
