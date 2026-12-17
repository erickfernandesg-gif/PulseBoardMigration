using PulseBoardMigration.Domain;
using Xunit;

namespace PulseBoardMigration.Tests;

public class SlaAlertProcessorTests
{
    [Fact]
    public void EscalationGoesToAccountableAndChangesKeyForNewRevision()
    {
        var accountable = Guid.NewGuid();
        var task = new SlaAlertCandidate(Guid.NewGuid(), Guid.NewGuid(), "Atividade",
            DateTimeOffset.Parse("2026-12-18T18:00:00-03:00"), 2, 7,
            Guid.NewGuid(), accountable, Guid.NewGuid(), new HashSet<DateOnly>());
        var first = SlaAlertProcessor.Plan(task, DateTimeOffset.Parse("2026-12-21T10:00:00-03:00"));
        var second = SlaAlertProcessor.Plan(task with { Revision = 3 }, DateTimeOffset.Parse("2026-12-21T10:00:00-03:00"));
        Assert.NotNull(first);
        Assert.Equal("escalated", first.Level);
        Assert.Equal(accountable, first.RecipientId);
        Assert.Equal(7, first.ExpectedVersion);
        Assert.NotEqual(first.DeduplicationKey, second!.DeduplicationKey);
    }

    [Fact]
    public void NoAlertIsPlannedBeforeWarningWindow()
    {
        var task = new SlaAlertCandidate(Guid.NewGuid(), Guid.NewGuid(), "Atividade",
            DateTimeOffset.Parse("2026-12-18T16:00:00-03:00"), 1, 1,
            Guid.NewGuid(), null, Guid.NewGuid(), new HashSet<DateOnly>());
        Assert.Null(SlaAlertProcessor.Plan(task, DateTimeOffset.Parse("2026-12-18T10:00:00-03:00")));
    }
}
