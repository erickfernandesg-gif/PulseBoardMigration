using PulseBoardMigration.Domain;
using Xunit;

namespace PulseBoardMigration.Tests;

public class PortableRuleTests
{
    [Fact]
    public void RecurrenceUsesLatestMissedOccurrenceAndPreservesItsFraction()
    {
        var now = new DateTimeOffset(2026, 12, 16, 1, 15, 0, TimeSpan.Zero);
        var initial = new DateTimeOffset(2026, 12, 12, 1, 0, 0, TimeSpan.Zero).AddTicks(1234560);
        var input = new RecurringTaskSchedule(initial, "daily", 1, null, 2, 1, "America/Sao_Paulo",
            3, "removed", new[] { "done", "todo" });

        var plan = Assert.IsType<RecurringTaskPlan>(RecurringTaskPlanner.Plan(input, now));
        Assert.Equal(initial.AddDays(4), plan.ScheduledAt);
        Assert.Equal(initial.AddDays(5), plan.NextRunAt);
        Assert.Equal(new DateOnly(2026, 12, 15), plan.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 18), plan.DueDate);
        Assert.Equal("todo", plan.Status);
        Assert.False(plan.ActiveAfterInsert);
        Assert.True(plan.ActiveAfterConflict);
    }

    [Fact]
    public void MonthlyRecurrenceUsesEachPreviousOccurrenceAsTheAnchor()
    {
        var initial = new DateTimeOffset(2026, 1, 31, 12, 0, 0, TimeSpan.Zero);
        var rule = new RecurringTaskSchedule(initial, "monthly", 1, null, null, 0, "UTC", 0, "todo", new[] { "todo" });
        var throughMarch = new DateTimeOffset(2026, 3, 31, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(28, RecurringTaskPlanner.Plan(rule, throughMarch)!.ScheduledAt.Day);
        Assert.Null(RecurringTaskPlanner.Plan(rule with { EndsAt = initial.AddDays(-1) }, throughMarch));
    }

    [Theory]
    [InlineData(79, null, null)]
    [InlineData(80, "8", "80")]
    [InlineData(85, "8", "85")]
    [InlineData(90, "9", "90")]
    public void BudgetAlertsUseTheExistingThresholdAndBand(int spent, string? band, string? display)
    {
        var board = new BudgetAlertInput(Guid.NewGuid(), "Projeto", Guid.NewGuid(), 100, spent, 80, true, true, true);
        var plan = BudgetAlertRules.Plan(board);
        if (band is null) Assert.Null(plan);
        else
        {
            Assert.Equal($"budget:{board.BoardId}:{band}", plan!.DeduplicationKey);
            Assert.Contains($"atingiu {display}%", plan.Message);
        }
        Assert.Null(BudgetAlertRules.Plan(board with { BudgetAlerts = false }));
    }

    [Fact]
    public void GridDateUsesBrasiliaIncludingHistoricalMidnightGap()
    {
        Assert.True(ActivityDateRules.TryParseGridDate("2026-12-15", out var date));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 3, 0, 0, TimeSpan.Zero), date);
        Assert.True(ActivityDateRules.TryParseGridDate("2018-11-04", out date));
        Assert.Equal(new DateTimeOffset(2018, 11, 4, 3, 0, 0, TimeSpan.Zero), date);
        Assert.True(ActivityDateRules.TryParseGridDate(null, out date));
        Assert.Null(date);
        Assert.False(ActivityDateRules.TryParseGridDate("2026-02-30", out _));
    }

    [Fact]
    public void FinalizingTestsChoosesOutcomeAndRequiresNotesForCorrections()
    {
        Assert.Equal(new TaskTestOutcome("approve", null, "Teste aprovado.", "completed", "comment", "in_progress"),
            TaskTestingRules.Finish("approve", " "));
        Assert.Equal(new TaskTestOutcome("return", "rever", "Teste com correções necessárias.\nrever",
            "rejected", "question", "changes_requested"), TaskTestingRules.Finish("return", " rever "));
        Assert.Throws<InvalidOperationException>(() => TaskTestingRules.Finish("return", null));
    }

    [Fact]
    public void InvoiceRoundsAggregateSeparatelyFromItemsAndUsesTheHistoricalRate()
    {
        var a = new InvoiceDraftLog(Guid.NewGuid(), true, "approved", "unbilled", 1, 0.30m);
        var b = a with { Id = Guid.NewGuid() };
        var pending = a with { Id = Guid.NewGuid(), ApprovalStatus = "pending", Rate = 999m };
        var invoiced = a with { Id = Guid.NewGuid(), BillingStatus = "invoiced", Rate = 999m };
        var draft = InvoiceDraftRules.Calculate(new[] { a, b, pending, invoiced });
        Assert.Equal(0.01m, draft.Total);
        Assert.Equal(new[] { new InvoiceDraftItem(a.Id, 0.01m), new InvoiceDraftItem(b.Id, 0.01m) }, draft.Items);
        Assert.Throws<InvalidOperationException>(() => InvoiceDraftRules.Calculate(new[] { pending, invoiced }));
    }
}
