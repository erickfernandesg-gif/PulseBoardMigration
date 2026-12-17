namespace PulseBoardMigration.Domain;

/// <summary>Regras de horário e progressão de SLA independentes da persistência.</summary>
public static class SlaRules
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
    private static readonly TimeSpan Open = TimeSpan.FromHours(9);
    private static readonly TimeSpan Close = TimeSpan.FromHours(18);

    public static bool IsSupport(string? classification) =>
        string.Equals(classification, "Suporte", StringComparison.OrdinalIgnoreCase);

    public static DateTimeOffset BusinessDue(DateTimeOffset start, int minutes, ISet<DateOnly> holidays)
    {
        if (minutes < 0) throw new ArgumentOutOfRangeException(nameof(minutes));
        if (minutes == 0) return start;
        var local = TimeZoneInfo.ConvertTime(start, Zone).DateTime;
        var remaining = TimeSpan.FromMinutes(minutes);
        while (remaining > TimeSpan.Zero)
        {
            if (local.TimeOfDay < Open) local = local.Date.Add(Open);
            if (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ||
                holidays.Contains(DateOnly.FromDateTime(local)) || local.TimeOfDay >= Close)
            {
                local = local.Date.AddDays(1).Add(Open);
                continue;
            }
            var available = local.Date.Add(Close) - local;
            var portion = remaining < available ? remaining : available;
            local = local.Add(portion);
            remaining -= portion;
        }
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    public static string? AlertLevel(DateTimeOffset now, DateTimeOffset due, ISet<DateOnly> holidays)
    {
        if (now >= BusinessDue(due, 60, holidays)) return "escalated";
        if (now >= due) return "breached";
        return BusinessDue(now, 60, holidays) >= due ? "warning" : null;
    }
}
