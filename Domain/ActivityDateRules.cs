using System.Globalization;

namespace PulseBoardMigration.Domain;

public enum ActivityDateField
{
    Start,
    End
}

public static class ActivityDateRules
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static bool TryParseGridDate(string? value, out DateTimeOffset? due)
    {
        due = null;
        if (value is null) return true;
        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return false;

        var midnight = day.ToDateTime(TimeOnly.MinValue);
        // PostgreSQL uses the pre-transition offset when local midnight falls in a DST gap.
        var offset = Zone.GetUtcOffset(Zone.IsInvalidTime(midnight) ? midnight.AddHours(-3) : midnight);
        due = new DateTimeOffset(midnight, offset).ToUniversalTime();
        return true;
    }
}
