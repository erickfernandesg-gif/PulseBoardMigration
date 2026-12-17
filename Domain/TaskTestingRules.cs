namespace PulseBoardMigration.Domain;

public sealed record TaskTestOutcome(string Result, string? Note, string Message, string AssignmentStatus,
    string CommentType, string WorkflowState);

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
}
