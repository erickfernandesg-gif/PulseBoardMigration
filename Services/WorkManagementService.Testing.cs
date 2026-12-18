using Newtonsoft.Json.Linq;
using Postgrest;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;

namespace PulseBoardMigration.Services;

public partial class WorkManagementService
{
    public Task StartTestingAsync(Guid taskId, Guid tester, string stage, string? notes, string? criteria) =>
        TransferTaskAsync(taskId, new(TaskHandoffKind.Test, tester, stage, null, 0, notes, criteria));

    private async Task TransferTaskAsync(Guid taskId, TaskHandoffRequest request)
    {
        if (taskId == Guid.Empty)
            throw new InvalidOperationException("Atividade inválida.");
        var actor = _clientFactory.RequireActiveWorkspaceActor();
        var client = await _clientFactory.CreateForCurrentUserAsync();
        try
        {
            var task = await client.From<PulseTask>().Where(x => x.Id == taskId).Single()
                ?? throw new InvalidOperationException("Atividade não encontrada ou sem acesso.");
            var isManager = false;
            if (request.Kind == TaskHandoffKind.Question && task.AssignedTo != actor)
            {
                var profile = await client.From<Profile>().Where(x => x.Id == actor).Single();
                isManager = profile is { IsActive: true, Role: "admin" or "manager" };
            }
            var plan = TaskHandoffRules.Plan(task, await ReadAssignmentHistoryAsync(client, taskId), request, actor, isManager);
            if (!await HasActiveProfileAsync(client, plan.Recipient))
                throw new InvalidOperationException("O novo executor está indisponível.");

            await _clientFactory.RunTaskMutationAsync(client, "persist_task_handoff_plan", new
            {
                p_task_id = taskId, p_version = task.RowVersion, p_operation = plan.Operation,
                p_to_user_id = plan.Recipient, p_stage = plan.Stage, p_due_date = plan.DueDate,
                p_estimated_minutes = plan.EstimatedMinutes, p_notes = plan.Notes, p_criteria = plan.Criteria,
                p_previous_assignment = plan.PreviousAssignmentId, p_test_origin_stage = plan.TestOriginStage
            });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(BoardService.PostgrestMessage(exception, "Não foi possível transferir a atividade."), exception);
        }
    }

    public async Task FinishTestingAsync(Guid taskId, Guid assignmentId, string result, string? note)
    {
        if (taskId == Guid.Empty || assignmentId == Guid.Empty)
            throw new InvalidOperationException("Selecione uma rodada e um resultado válidos.");
        var actor = _clientFactory.RequireActiveWorkspaceActor();
        var client = await _clientFactory.CreateForCurrentUserAsync();
        try
        {
            var task = await client.From<PulseTask>().Where(x => x.Id == taskId).Single()
                ?? throw new InvalidOperationException("Atividade não encontrada ou sem acesso.");
            var history = await ReadAssignmentHistoryAsync(client, taskId);
            var round = history.FirstOrDefault(item => item.Id == assignmentId)
                ?? throw new InvalidOperationException("Rodada não encontrada ou sem acesso.");
            var marker = task.CustomFields.GetValueOrDefault("testing") as JObject;
            var activeRound = Guid.TryParse(marker?["assignment"]?.ToString(), out var id) ? (Guid?)id : null;
            var plan = TaskTestingRules.PlanReturn(task, round, actor, activeRound,
                marker?["development"]?.ToString(), history, result, note);
            if (!await HasActiveProfileAsync(client, plan.ReturnTo))
                throw new InvalidOperationException("O responsável anterior está indisponível; procure o gestor do projeto.");

            var outcome = plan.Outcome;
            await _clientFactory.RunTaskMutationAsync(client, "persist_task_test_return_plan", new
            {
                p_task = taskId, p_round = assignmentId, p_expected_version = task.RowVersion,
                p_result = outcome.Result, p_note = outcome.Note, p_message = outcome.Message,
                p_assignment_status = outcome.AssignmentStatus, p_comment_type = outcome.CommentType,
                p_workflow_state = outcome.WorkflowState, p_return_to = plan.ReturnTo,
                p_origin_stage = plan.OriginStage, p_previous_assignment = plan.PreviousAssignmentId
            });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(BoardService.PostgrestMessage(exception, "Não foi possível encerrar o teste."), exception);
        }
    }

    private static async Task<bool> HasActiveProfileAsync(Supabase.Client client, Guid userId) =>
        (await client.From<Profile>().Where(profile => profile.Id == userId)
            .Where(profile => profile.IsActive == true).Get()).Models.Count != 0;

    private static async Task<List<TaskAssignment>> ReadAssignmentHistoryAsync(Supabase.Client client, Guid taskId)
    {
        const int pageSize = 250;
        var history = new List<TaskAssignment>();
        while (true)
        {
            var query = client.From<TaskAssignment>().Where(item => item.TaskId == taskId)
                .Order("id", Constants.Ordering.Ascending).Limit(pageSize);
            if (history.Count != 0)
                query = query.Filter("id", Constants.Operator.GreaterThan, history[^1].Id.ToString());

            var page = (await query.Get()).Models;
            history.AddRange(page);
            if (page.Count < pageSize) return history;
        }
    }
}
