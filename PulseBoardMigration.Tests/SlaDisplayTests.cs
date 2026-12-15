using PulseBoardMigration.Models;
using Xunit;

namespace PulseBoardMigration.Tests;

public class SlaDisplayTests
{
    [Fact]
    public void SlaDeadlineUsesBrasiliaTimeForUtcTimestamp()
    {
        var task = new PulseTask { SlaDueAt = new DateTime(2026, 12, 15, 15, 30, 0, DateTimeKind.Utc) };
        Assert.Equal(new DateTime(2026, 12, 15, 12, 30, 0), task.SlaDueAtBrasilia);
    }

    [Fact]
    public void MissingSlaDeadlineStaysEmpty()
    {
        Assert.Null(new PulseTask().SlaDueAtBrasilia);
    }
}
