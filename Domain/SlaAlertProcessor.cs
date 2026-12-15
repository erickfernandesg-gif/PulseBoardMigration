namespace PulseBoardMigration.Domain;

public sealed record SlaAlertCandidate(Guid TaskId, Guid BoardId, string Title, DateTimeOffset DueAt,
    long Revision, long RowVersion, Guid? AssigneeId, Guid? AccountableId, Guid OwnerId,
    IReadOnlySet<DateOnly> Holidays);

public sealed record SlaAlertPlan(Guid TaskId, Guid BoardId, long ExpectedVersion, long ExpectedRevision,
    DateTimeOffset ExpectedDueAt, Guid RecipientId, string Level, string Title, string DeduplicationKey);

public static class SlaAlertProcessor
{
    // O chamador persiste o plano atomicamente, confirmando versão, prazo e revisão.
    public static SlaAlertPlan? Plan(SlaAlertCandidate task, DateTimeOffset now)
    {
        var level = SlaRules.AlertLevel(now, task.DueAt, task.Holidays.ToHashSet());
        if (level == null) return null;
        var recipient = level == "escalated"
            ? task.AccountableId ?? task.OwnerId
            : task.AssigneeId ?? task.AccountableId ?? task.OwnerId;
        var suffix = task.Revision == 0 ? "" : $":{task.Revision}";
        return new(task.TaskId, task.BoardId, task.RowVersion, task.Revision, task.DueAt,
            recipient, level, task.Title, $"sla:{task.TaskId}:{level}{suffix}");
    }
}
