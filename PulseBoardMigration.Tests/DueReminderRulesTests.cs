using PulseBoardMigration.Domain;
using Xunit;

namespace PulseBoardMigration.Tests;

public class DueReminderRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 1, 30, 0, TimeSpan.Zero);
    private static readonly Guid Assignee = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Owner = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid TaskId = Guid.Parse("20000000-0000-0000-0000-000000000001");

    [Theory]
    [InlineData(-1, "task_overdue", "critical", "overdue")]
    [InlineData(0, "task_due_soon", "high", "due")]
    [InlineData(86399, "task_due_soon", "high", "due")]
    public void UsesTheLegacyKeyWithTheDateInBrasilia(int seconds, string type, string priority, string prefix)
    {
        var task = Candidate(Now.AddSeconds(seconds));
        var plans = DueReminderRules.Plan(task, Now, null).ToArray();
        Assert.Equal(new[] { Assignee, Owner }, plans.Select(plan => plan.RecipientId));
        Assert.All(plans, plan =>
        {
            Assert.Equal(type, plan.Type);
            Assert.Equal(priority, plan.Priority);
            Assert.Equal($"{prefix}:{TaskId}:{plan.RecipientId}:2026-12-15", plan.DeduplicationKey);
        });
    }

    [Fact]
    public void ExcludesExactlyTwentyFourHoursAndLater()
    {
        Assert.Empty(DueReminderRules.Plan(Candidate(Now.AddHours(24)), Now, null));
        Assert.Empty(DueReminderRules.Plan(Candidate(Now.AddHours(25)), Now, null));
    }

    [Fact]
    public void TheCentralOnlyGeneratesForTheRequestedRecipient()
    {
        var task = Candidate(Now);
        Assert.Equal(Owner, Assert.Single(DueReminderRules.Plan(task, Now, Owner)).RecipientId);
        Assert.Empty(DueReminderRules.Plan(task, Now, Guid.NewGuid()));
    }

    [Fact]
    public void AnEligibleRecipientAppearsOnceWhenBothRolesMatch()
    {
        var task = Candidate(Now);
        Assert.Single(DueReminderRules.Plan(task with { Owner = task.Assignee }, Now, null));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void RespectsActiveProfileAndPreferences(bool active, bool inApp, bool dueReminders)
    {
        var task = Candidate(Now) with { Owner = new(Owner, active, inApp, dueReminders) };
        Assert.Equal(Assignee, Assert.Single(DueReminderRules.Plan(task, Now, null)).RecipientId);
    }

    private static DueReminderCandidate Candidate(DateTimeOffset due) =>
        new(TaskId, 7, due, new(Assignee, true, true, true), new(Owner, true, true, true));
}
