using PulseBoardMigration.Models;

namespace PulseBoardMigration.Domain;

public sealed record TaskTestOutcome(string Result, string? Note, string Message, string AssignmentStatus,
    string CommentType, string WorkflowState);

public sealed record TaskTestReturnPlan(Guid ReturnTo, string OriginStage, Guid PreviousAssignmentId, TaskTestOutcome Outcome);

public static class TaskTestingRules
{
    public static void ValidateStart(bool archived, bool testing, string currentStatus, Guid? currentAssignee, Guid tester, string stage)
    {
        if (archived || testing || currentStatus == "done" || stage == currentStatus || stage == "done"
            || currentAssignee == tester)
            throw new InvalidOperationException("Selecione outra pessoa e uma etapa de teste diferente da etapa atual.");
    }

    public static TaskTestOutcome Finish(string result, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (result is not ("approve" or "return"))
            throw new InvalidOperationException("Selecione uma rodada e um resultado válidos.");
        if (note?.Length > 5000 || (result == "return" && note is null))
            throw new InvalidOperationException("Descreva as correções em até 5.000 caracteres.");

        var approved = result == "approve";
        var message = approved ? "Teste aprovado." : "Teste com correções necessárias.";
        if (note is not null) message += "\n" + note;
        return new(result, note, message, approved ? "completed" : "rejected",
            approved ? "comment" : "question", approved ? "in_progress" : "changes_requested");
    }

    public static TaskTestReturnPlan PlanReturn(PulseTask task, TaskAssignment round, Guid actor,
        Guid? activeRoundId, string? originStage, IEnumerable<TaskAssignment> history, string result, string? note)
    {
        if (task.ArchivedAt.HasValue || task.AssignedTo != actor || round.ToUserId != actor
            || round.TaskId != task.Id || round.Id != activeRoundId || round.Status != "accepted")
            throw new InvalidOperationException("Somente o testador responsável pode encerrar a rodada.");
        if (round.FromUserId is not { } recipient)
            throw new InvalidOperationException("O responsável anterior está indisponível; procure o gestor do projeto.");

        var outcome = Finish(result, note);
        var previous = TaskCompletionRules.FindReturnAssignment(round, history);
        if (previous is null || string.IsNullOrWhiteSpace(originStage))
            throw new InvalidOperationException("Não foi possível localizar a etapa anterior; procure o gestor do projeto.");

        return new(recipient, originStage, previous.Id, outcome);
    }
}
