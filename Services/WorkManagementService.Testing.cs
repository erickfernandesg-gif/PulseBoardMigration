using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;

namespace PulseBoardMigration.Services;

public partial class WorkManagementService
{
    public async Task StartTestingAsync(Guid taskId, Guid tester, string stage, string? notes, string? criteria)
    {
        if (taskId == Guid.Empty || tester == Guid.Empty || string.IsNullOrWhiteSpace(stage))
            throw new InvalidOperationException("Informe a etapa e a pessoa que vai testar.");
        var instructions = string.Join("\n\n", new[] { notes?.Trim(), criteria?.Trim() }.Where(s => !string.IsNullOrEmpty(s)));
        var client = await _clientFactory.CreateForCurrentUserAsync();
        try
        {
            var task = await client.From<PulseTask>().Where(x => x.Id == taskId).Single()
                ?? throw new InvalidOperationException("Atividade não encontrada ou sem acesso.");
            stage = stage.Trim();
            TaskTestingRules.ValidateStart(task.ArchivedAt.HasValue, task.IsInTesting, task.Status, task.AssignedTo, tester, stage);
            await _clientFactory.RunTaskMutationAsync(client, "apply_task_test_start_plan", new
            {
                p_task = taskId, p_version = task.RowVersion, p_tester = tester, p_stage = stage, p_note = instructions
            });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(BoardService.PostgrestMessage(exception, "Não foi possível enviar para teste."), exception);
        }
    }

    public async Task FinishTestingAsync(Guid taskId, Guid assignmentId, string result, string? note)
    {
        if (taskId == Guid.Empty || assignmentId == Guid.Empty)
            throw new InvalidOperationException("Selecione uma rodada e um resultado válidos.");
        var outcome = TaskTestingRules.Finish(result, note);
        var client = await _clientFactory.CreateForCurrentUserAsync();
        try
        {
            var task = await client.From<PulseTask>().Where(x => x.Id == taskId).Single()
                ?? throw new InvalidOperationException("Atividade não encontrada ou sem acesso.");
            await _clientFactory.RunTaskMutationAsync(client, "apply_task_test_result_plan", new
            {
                p_task = taskId, p_round = assignmentId, p_expected_version = task.RowVersion,
                p_result = outcome.Result, p_note = outcome.Note, p_message = outcome.Message,
                p_assignment_status = outcome.AssignmentStatus, p_comment_type = outcome.CommentType,
                p_workflow_state = outcome.WorkflowState
            });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(BoardService.PostgrestMessage(exception, "Não foi possível encerrar o teste."), exception);
        }
    }
}
