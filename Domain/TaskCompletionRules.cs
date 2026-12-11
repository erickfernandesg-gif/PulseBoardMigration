using PulseBoardMigration.Models;

namespace PulseBoardMigration.Domain;

public sealed record TaskCompletionPlan(string Mode, Guid? ReturnTo, Guid? ParentAssignmentId,
    Guid? PreviousSender, Guid? PreviousAssignmentId);

public static class TaskCompletionRules
{
    public static TaskCompletionPlan Plan(TaskAssignment current, PulseTask task, IEnumerable<TaskAssignment> history)
    {
        if (current.Status != "accepted" || task.ArchivedAt != null || task.Status == "done" || task.AssignedTo != current.ToUserId)
            throw new InvalidOperationException("A atribuição não é mais a etapa atual.");
        if (task.IsInTesting)
            throw new InvalidOperationException("Encerre a rodada pela ação de teste.");
        if (!current.FromUserId.HasValue || current.FromUserId == current.ToUserId)
            return new("finish", null, null, null, null);

        var candidates = history.Where(x => x.TaskId == current.TaskId && x.ToUserId == current.FromUserId);
        var parent = current.ReturnToAssignmentId.HasValue
            ? candidates.FirstOrDefault(x => x.Id == current.ReturnToAssignmentId)
            : candidates.Where(x => x.Status == "completed" && x.CreatedAt <= current.CreatedAt && x.Id != current.Id)
                .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.CompletedAt)
                .ThenByDescending(x => x.Id.ToString(), StringComparer.Ordinal).FirstOrDefault();
        if (parent == null)
            throw new InvalidOperationException("Não foi possível localizar a etapa anterior; transfira a atividade ao responsável adequado.");
        return new("return", current.FromUserId, parent.Id, parent.FromUserId, parent.ReturnToAssignmentId);
    }
}
