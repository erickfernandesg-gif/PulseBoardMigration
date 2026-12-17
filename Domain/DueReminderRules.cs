using System.Globalization;

namespace PulseBoardMigration.Domain;

public sealed record DueReminderRecipient(Guid? Id, bool Active, bool InApp, bool DueReminders);

public sealed record DueReminderCandidate(Guid TaskId, long RowVersion, DateTimeOffset DueAt,
    DueReminderRecipient Assignee, DueReminderRecipient Owner);

public sealed record DueReminderPlan(Guid TaskId, long RowVersion, DateTimeOffset DueAt,
    Guid RecipientId, string Type, string Title, string Priority, string DeduplicationKey);

public static class DueReminderRules
{
    private static readonly TimeZoneInfo BusinessZone = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");

    public static DateTimeOffset CandidateCutoff(DateTimeOffset now) => now.AddHours(24);

    public static IEnumerable<DueReminderPlan> Plan(DueReminderCandidate task, DateTimeOffset now, Guid? onlyRecipient)
    {
        if (task.DueAt >= CandidateCutoff(now)) yield break;

        var overdue = task.DueAt < now;
        var day = TimeZoneInfo.ConvertTime(now, BusinessZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var recipient in new[] { task.Assignee, task.Owner }.DistinctBy(person => person.Id))
        {
            if (recipient.Id is not Guid id || (onlyRecipient.HasValue && onlyRecipient.Value != id)
                || !recipient.Active || !recipient.InApp || !recipient.DueReminders)
                continue;

            var prefix = overdue ? "overdue" : "due";
            yield return new(task.TaskId, task.RowVersion, task.DueAt, id,
                overdue ? "task_overdue" : "task_due_soon",
                overdue ? "Tarefa atrasada" : "Prazo próximo",
                overdue ? "critical" : "high",
                $"{prefix}:{task.TaskId}:{id}:{day}");
        }
    }
}
