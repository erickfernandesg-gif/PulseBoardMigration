namespace PulseBoardMigration.Domain;

public sealed record TaskAutomationRule(Guid Id, string Trigger, string? TriggerValue, string Action, string? Value,
    Guid? ActiveAssignee, bool ExistingStage, int? DueDays);

public sealed record TaskAutomationValues(string? Stage, string? Priority, Guid? Assignee);

public sealed record TaskAutomationDecision(string? Stage, string? Priority, Guid? Assignee,
    DateOnly? DueDate, IReadOnlyList<Guid> FiredRules, IReadOnlyList<Guid> Notifications);

public static class TaskAutomationRules
{
    // Rules are supplied in the same order in which the existing trigger sees them.
    public static TaskAutomationDecision Decide(DateOnly today, TaskAutomationValues before, TaskAutomationValues after,
        IEnumerable<TaskAutomationRule> rules)
    {
        string? stage = null;
        string? priority = null;
        Guid? assignee = null;
        DateOnly? dueDate = null;
        var fired = new List<Guid>();
        var notifications = new List<Guid>();

        foreach (var rule in rules)
        {
            if (!Matches(rule, before, after)) continue;
            fired.Add(rule.Id);
            switch (rule.Action)
            {
                case "move_status" when rule.ExistingStage:
                    stage = rule.Value;
                    break;
                case "set_priority" when rule.Value is "low" or "medium" or "high" or "critical":
                    priority = rule.Value;
                    break;
                case "assign_user" when rule.ActiveAssignee.HasValue:
                    assignee = rule.ActiveAssignee;
                    break;
                case "set_due_days" when rule.DueDays is >= 0 and <= 3650:
                    dueDate = today.AddDays(rule.DueDays.Value);
                    break;
                case "notify_manager":
                    notifications.Add(rule.Id);
                    break;
            }
        }

        return new(stage, priority, assignee, dueDate, fired, notifications);
    }

    private static bool Matches(TaskAutomationRule rule, TaskAutomationValues before, TaskAutomationValues after) =>
        rule.Trigger switch
        {
            "status_change" => before.Stage != after.Stage && rule.TriggerValue is not null && rule.TriggerValue == after.Stage,
            "priority_change" => before.Priority != after.Priority && rule.TriggerValue is not null && rule.TriggerValue == after.Priority,
            "assignment_change" => before.Assignee != after.Assignee,
            _ => false
        };
}
