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
            await client.Rpc("start_task_test", new { p_task = taskId, p_tester = tester, p_stage = stage.Trim(), p_note = instructions });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(BoardService.PostgrestMessage(exception, "Não foi possível enviar para teste."), exception);
        }
    }

    public async Task FinishTestingAsync(Guid taskId, Guid assignmentId, string result, string? note)
    {
        note = note?.Trim();
        if (taskId == Guid.Empty || assignmentId == Guid.Empty || result is not ("approve" or "return"))
            throw new InvalidOperationException("Selecione uma rodada e um resultado válidos.");
        if (note?.Length > 5000 || (result == "return" && string.IsNullOrEmpty(note)))
            throw new InvalidOperationException("Descreva as correções em até 5.000 caracteres.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        try
        {
            await client.Rpc("finish_task_test", new { p_task = taskId, p_round = assignmentId, p_result = result, p_note = note });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(BoardService.PostgrestMessage(exception, "Não foi possível encerrar o teste."), exception);
        }
    }
}
