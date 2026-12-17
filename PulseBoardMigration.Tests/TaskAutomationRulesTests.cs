using PulseBoardMigration.Domain;
using Xunit;

namespace PulseBoardMigration.Tests;

public sealed class TaskAutomationRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);
    private static readonly TaskAutomationValues Before = new("todo", "low", null);
    private static readonly Guid Assignee = Guid.Parse("10000000-0000-0000-0000-000000000001");

    [Fact]
    public void StagePriorityAndAssignmentAreEvaluatedAgainstTheOriginalMutation()
    {
        var after = new TaskAutomationValues("review", "high", Assignee);
        var replacement = Guid.NewGuid();
        var rules = new[]
        {
            Rule("status_change", "review", "move_status", "testing", stageExists: true),
            Rule("priority_change", "high", "set_priority", "critical"),
            Rule("assignment_change", "any", "assign_user", replacement.ToString(), activeAssignee: replacement),
            Rule("status_change", "testing", "set_priority", "low"),
            Rule("assignment_change", "legacy-placeholder", "set_due_days", "2", days: 2),
            Rule("priority_change", "high", "notify_manager", null)
        };

        var decision = TaskAutomationRules.Decide(Today, Before, after, rules);

        Assert.Equal("testing", decision.Stage);
        Assert.Equal("critical", decision.Priority);
        Assert.Equal(replacement, decision.Assignee);
        Assert.Equal(Today.AddDays(2), decision.DueDate);
        Assert.Equal(rules.Where((_, index) => index != 3).Select(rule => rule.Id), decision.FiredRules);
        Assert.Equal(new[] { rules[5].Id }, decision.Notifications);
    }

    [Fact]
    public void InvalidTargetsDoNotReplaceAValidEarlierAction()
    {
        var rules = new[]
        {
            Rule("status_change", "review", "set_priority", "medium"),
            Rule("status_change", "review", "set_priority", "critical"),
            Rule("status_change", "review", "set_priority", "unknown"),
            Rule("status_change", "review", "assign_user", Assignee.ToString()),
            Rule("status_change", "review", "move_status", "removed"),
            Rule("status_change", "review", "set_due_days", "-1", days: -1)
        };

        var decision = TaskAutomationRules.Decide(Today, Before, Before with { Stage = "review" }, rules);

        Assert.Equal("critical", decision.Priority);
        Assert.Null(decision.Assignee);
        Assert.Null(decision.Stage);
        Assert.Null(decision.DueDate);
        Assert.Equal(rules.Select(rule => rule.Id), decision.FiredRules);
    }

    [Fact]
    public void RemovingTheAssigneeFiresTheAssignmentRuleButUnchangedValuesDoNot()
    {
        var assigned = Before with { Assignee = Assignee };
        var rule = Rule("assignment_change", "any", "notify_manager", null);

        Assert.Empty(TaskAutomationRules.Decide(Today, assigned, assigned, new[] { rule }).FiredRules);
        Assert.Equal(rule.Id, Assert.Single(TaskAutomationRules.Decide(Today, assigned, Before, new[] { rule }).Notifications));
    }

    private static TaskAutomationRule Rule(string trigger, string? triggerValue, string action, string? value,
        Guid? activeAssignee = null, bool stageExists = false, int? days = null) =>
        new(Guid.NewGuid(), trigger, triggerValue, action, value, activeAssignee, stageExists, days);
}
