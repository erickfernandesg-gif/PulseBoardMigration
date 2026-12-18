using PulseBoardMigration.Models;

namespace PulseBoardMigration.Domain;

public enum TaskHandoffKind
{
    Handoff,
    Test,
    Question
}

public sealed record TaskHandoffRequest(TaskHandoffKind Kind, Guid Recipient, string? Stage,
    DateTime? DueDate, int EstimatedMinutes, string? Notes, string? Criteria);

public sealed record TaskHandoffPlan(string Operation, Guid Recipient, string Stage, DateTime? DueDate,
    int EstimatedMinutes, string? Notes, string? Criteria, Guid? PreviousAssignmentId, string? TestOriginStage);

public static class TaskHandoffRules
{
    public static TaskHandoffPlan Plan(PulseTask task, IEnumerable<TaskAssignment> history,
        TaskHandoffRequest request, Guid actor, bool isManager)
    {
        if (task.ArchivedAt.HasValue)
            throw new InvalidOperationException("Atividade arquivada.");
        if (task.IsInTesting)
            throw new InvalidOperationException("Encerre a rodada pela ação de teste.");
        if (request.Recipient == Guid.Empty)
            throw new InvalidOperationException("Informe o novo executor.");

        var stage = Normalize(request.Stage);
        var notes = Normalize(request.Notes);
        var criteria = Normalize(request.Criteria);
        var due = request.DueDate;
        var minutes = Math.Max(0, request.EstimatedMinutes);
        var operation = "handoff";
        string? origin = null;
        switch (request.Kind)
        {
            case TaskHandoffKind.Handoff:
                break;
            case TaskHandoffKind.Test:
                if (task.AssignedTo != actor || stage is null)
                    throw new InvalidOperationException("Somente o executor atual pode enviar para teste e deve indicar a etapa.");
                TaskTestingRules.ValidateStart(false, false, task.Status, task.AssignedTo, request.Recipient, stage);
                operation = "test";
                origin = task.Status;
                notes = string.Join("\n\n", new[] { notes, criteria }.OfType<string>());
                criteria = null;
                due = null;
                minutes = 0;
                break;
            case TaskHandoffKind.Question:
                if (task.AssignedTo != actor && !isManager)
                    throw new InvalidOperationException("Somente o executor atual ou um gestor pode devolver a ação.");
                if (request.Recipient == task.AssignedTo)
                    throw new InvalidOperationException("Selecione outra pessoa para responder.");
                if (notes is null || notes.Length > 5000)
                    throw new InvalidOperationException("Descreva a dúvida em até 5.000 caracteres.");
                operation = "question";
                stage = task.Status;
                due = null;
                minutes = task.EstimatedMinutes;
                criteria = null;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request.Kind));
        }

        if (stage is null)
            throw new InvalidOperationException("Informe a etapa e o novo executor.");

        var previous = history.Where(item => item.TaskId == task.Id && item.ToUserId == task.AssignedTo
                && item.Status is "pending" or "accepted")
            .OrderByDescending(item => item.CreatedAt)
            .ThenByDescending(item => item.Id.ToString(), StringComparer.Ordinal)
            .FirstOrDefault();

        return new(operation, request.Recipient, stage, due, minutes, Normalize(notes), criteria, previous?.Id, origin);
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
