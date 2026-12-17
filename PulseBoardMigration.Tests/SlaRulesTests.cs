using PulseBoardMigration.Domain;
using Xunit;

namespace PulseBoardMigration.Tests;

public class SlaRulesTests
{
    [Fact]
    public void DeadlineSkipsWeekendAndHoliday()
    {
        var friday = DateTimeOffset.Parse("2030-01-04T17:30:00-03:00");
        var holidays = new HashSet<DateOnly> { new(2030, 1, 7) };
        Assert.Equal(DateTimeOffset.Parse("2030-01-08T09:30:00-03:00"), SlaRules.BusinessDue(friday, 60, holidays));
    }

    [Fact]
    public void WarningAndEscalationUseBusinessTime()
    {
        var holidays = new HashSet<DateOnly>();
        var due = DateTimeOffset.Parse("2026-12-18T18:00:00-03:00");
        Assert.Equal("warning", SlaRules.AlertLevel(DateTimeOffset.Parse("2026-12-18T17:15:00-03:00"), due, holidays));
        Assert.Equal("breached", SlaRules.AlertLevel(DateTimeOffset.Parse("2026-12-21T09:30:00-03:00"), due, holidays));
        Assert.Equal("escalated", SlaRules.AlertLevel(DateTimeOffset.Parse("2026-12-21T10:00:00-03:00"), due, holidays));
    }
}
