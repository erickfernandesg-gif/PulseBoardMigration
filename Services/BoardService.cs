using PulseBoardMigration.Models;
using System.Text.Json;
using PulseBoardMigration.Domain;

#pragma warning disable CS8603 // Postgrest Set<T?> expression trees report nullable false positives.
namespace PulseBoardMigration.Services;

public class BoardService
{
    private const string TaskChatBucket = "task-chat";
    private const string TaskFilesBucket = "task-files";
    private readonly SupabaseClientFactory _clientFactory;
    private readonly ILogger<BoardService> _logger;

    public BoardService(SupabaseClientFactory clientFactory, ILogger<BoardService> logger)
    {
        _clientFactory = clientFactory;
        _logger = logger;
    }

    public async Task<List<BoardListItem>> GetBoardsAsync()
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        var response = await client.From<Board>().Get();
        var accessibleBoards = response.Models.ToDictionary(board => board.Id);
        var session = await _clientFactory.CreateForCurrentUserAsync();
        var summaries = await session.Rpc<List<BoardSummary>>("list_board_summaries", new { })
            ?? throw new InvalidOperationException("Não foi possível carregar a lista de projetos.");

        return summaries.Select(summary => new BoardListItem(
            summary, accessibleBoards.GetValueOrDefault(summary.Id))).ToList();
    }

    public async Task<Board?> CreateBoardAsync(string name, string? description, Guid ownerId, string? operationProfile = null, DateTime? plannedStart = null, DateTime? plannedEnd = null, decimal? budgetAmount = null)
    {
        ValidateBoardInput(name, plannedStart, plannedEnd, budgetAmount);
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var board = new Board
        {
            Name = name.Trim(),
            Description = description?.Trim(),
            OwnerId = ownerId,
            Status = "active",
            OperationProfile = NormalizeOperationProfile(operationProfile),
            Health = "on_track",
            PlannedStart = plannedStart?.Date,
            PlannedEnd = plannedEnd?.Date,
            BudgetAmount = budgetAmount.HasValue ? Math.Max(0, budgetAmount.Value) : null,
            CreatedAt = DateTime.UtcNow,
            Settings = new()
            {
                new() { Id = "backlog", Title = "Caixa de Entrada" },
                new() { Id = "todo", Title = "A Fazer" },
                new() { Id = "in-progress", Title = "Em Execução" },
                new() { Id = "homologation", Title = "Homologação" },
                new() { Id = "done", Title = "Concluído" }
            }
        };

        try
        {
            var response = await client.From<Board>().Insert(board);
            return response.Models.FirstOrDefault();
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(PostgrestMessage(exception,
                "Não foi possível criar o projeto. Confirme sua sessão e tente novamente."), exception);
        }
    }

    public async Task<PulseTask?> CreateSubtaskAsync(Guid parentTaskId, Guid creatorId, string title,
        Guid? assignedTo, DateTime? dueDate, int estimatedMinutes)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        var parent = await client.From<PulseTask>().Where(x => x.Id == parentTaskId).Single()
            ?? throw new InvalidOperationException("Tarefa principal não encontrada.");
        return await CreateTaskAsync(new PulseTask
        {
            BoardId = parent.BoardId, ParentTaskId = parentTaskId, Title = title.Trim(),
            Status = parent.Status == "done" ? "todo" : parent.Status, Priority = parent.Priority,
            AssignedTo = assignedTo, AccountableOwnerId = parent.AccountableOwnerId ?? creatorId,
            CreatedBy = creatorId, WorkflowState = assignedTo.HasValue ? "inbox" : "waiting_external",
            DueDate = dueDate, ClientId = parent.ClientId, TargetMonth = parent.TargetMonth,
            EstimatedMinutes = Math.Max(0, estimatedMinutes)
        });
    }

    public async Task<Board?> GetBoardByIdAsync(Guid boardId)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        return await client.From<Board>().Where(b => b.Id == boardId).Single();
    }

    public async Task<List<PulseTask>> GetTasksByBoardIdAsync(Guid boardId)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        var response = await client.From<PulseTask>().Where(t => t.BoardId == boardId).Get();
        return response.Models.Where(t => t.ArchivedAt == null)
            .OrderBy(t => t.PositionIndex)
            .ThenBy(t => t.CreatedAt)
            .ToList();
    }

    public async Task<BoardDetailsViewModel?> GetBoardDetailsAsync(Guid boardId)
    {
        var board = await GetBoardByIdAsync(boardId);
        if (board == null)
        {
            return null;
        }

        var client = await _clientFactory.CreateForCurrentUserAsync();
        var workspace = _clientFactory.SharedWorkspaceEnabled ? await _clientFactory.CreateForWorkspaceAsync() : client;
        var tasks = await workspace.From<PulseTask>().Where(t => t.BoardId == boardId).Get();
        // postgrest-csharp only accepts binary comparisons in expression trees.
        // A bare boolean member (p => p.IsActive) cannot be translated to a REST filter.
        var profiles = await client.From<Profile>().Where(p => p.IsActive == true).Get();
        var clients = await client.From<ClientAccount>().Get();
        var teams = await client.From<Team>().Get();
        var activeTasks = tasks.Models.Where(t => t.ArchivedAt == null).ToList();
        var taskIds = activeTasks.Select(t => t.Id).ToHashSet();
        // PostgREST exige ao menos um elemento na operação IN; um UUID vazio
        // preserva a consulta vazia quando o Board ainda não possui tarefas ativas.
        var taskIdFilter = (taskIds.Count > 0 ? taskIds : new HashSet<Guid> { Guid.Empty }).Cast<object>().ToList();

        var collaborators = await client.From<TaskCollaborator>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var comments = await client.From<TaskComment>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var commentAttachments = new List<TaskCommentAttachment>();
        try
        {
            var attachmentResponse = await client.From<TaskCommentAttachment>()
                .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
            commentAttachments = attachmentResponse.Models;
        }
        catch (Postgrest.Exceptions.PostgrestException exception) when (IsMissingChatAttachmentTable(exception))
        {
            _logger.LogWarning("Tabela task_comment_attachments ainda não instalada; detalhes carregados sem anexos.");
        }
        var timeLogs = await client.From<TimeLog>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var checklists = await client.From<TaskChecklist>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var activity = await client.From<ActivityLog>().Where(a => a.BoardId == boardId).Get();
        var assignments = await client.From<TaskAssignment>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var dependencies = await client.From<TaskDependency>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var files = await client.From<TaskFile>()
            .Filter("task_id", Postgrest.Constants.Operator.In, taskIdFilter).Get();
        var templates = await client.From<TaskTemplate>().Where(x => x.IsActive == true).Get();
        var ownerTeamId = profiles.Models.FirstOrDefault(x => x.Id == board.OwnerId)?.TeamId;
        var boardDependencies = dependencies.Models.Where(x => taskIds.Contains(x.TaskId)).ToList();
        var externalDependencyIds = boardDependencies.Select(x => x.DependsOnTaskId)
            .Except(taskIds).Distinct().ToHashSet();
        var externalDependencyTasks = new List<PulseTask>();
        var externalDependencyBoards = new List<Board>();
        if (externalDependencyIds.Count > 0)
        {
            // A RLS filtra a consulta; somente pré-requisitos que o usuário pode
            // ler são exibidos no detalhe da tarefa.
            var visibleTasks = await client.From<PulseTask>().Get();
            externalDependencyTasks = visibleTasks.Models.Where(x => externalDependencyIds.Contains(x.Id)).ToList();
            var externalBoardIds = externalDependencyTasks.Select(x => x.BoardId).Distinct().ToHashSet();
            var visibleBoards = await client.From<Board>().Get();
            externalDependencyBoards = visibleBoards.Models.Where(x => externalBoardIds.Contains(x.Id)).ToList();
        }

        var settings = board.Settings?.Count > 0
            ? board.Settings
            : new List<BoardColumnSetting>
            {
                new() { Id = "todo", Title = "A Fazer" },
                new() { Id = "in-progress", Title = "Em Execução" },
                new() { Id = "done", Title = "Concluído" }
            };

        return new BoardDetailsViewModel
        {
            Board = board,
            SharedWorkspaceEnabled = _clientFactory.SharedWorkspaceEnabled,
            Tasks = activeTasks.OrderBy(t => t.PositionIndex).ThenBy(t => t.CreatedAt).ToList(),
            ArchivedTasks = tasks.Models.Where(t => t.ArchivedAt != null).OrderByDescending(t => t.ArchivedAt).ToList(),
            Columns = settings.Select(s => new Column { Id = s.Id, Title = s.Title }).ToList(),
            Profiles = profiles.Models.OrderBy(p => p.FullName ?? p.Email).ToList(),
            Teams = teams.Models.OrderBy(t => t.Name).ToList(),
            Clients = clients.Models.OrderBy(c => c.Name).ToList(),
            Collaborators = collaborators.Models.Where(x => taskIds.Contains(x.TaskId)).ToList(),
            Comments = comments.Models.Where(x => taskIds.Contains(x.TaskId)).OrderBy(x => x.CreatedAt).ToList(),
            CommentAttachments = commentAttachments.Where(x => taskIds.Contains(x.TaskId)).OrderBy(x => x.CreatedAt).ToList(),
            TimeLogs = timeLogs.Models.Where(x => taskIds.Contains(x.TaskId)).OrderByDescending(x => x.LogDate).ToList(),
            Checklists = checklists.Models.Where(x => taskIds.Contains(x.TaskId)).OrderBy(x => x.PositionIndex).ToList(),
            Activity = activity.Models.OrderByDescending(x => x.CreatedAt).Take(100).ToList()
            ,Assignments = assignments.Models.Where(x => taskIds.Contains(x.TaskId)).ToList()
            ,Dependencies = boardDependencies
            ,ExternalDependencyTasks = externalDependencyTasks
            ,ExternalDependencyBoards = externalDependencyBoards
            ,Files = files.Models.Where(x => taskIds.Contains(x.TaskId)).OrderByDescending(x => x.CreatedAt).ToList()
            ,TaskTemplates = templates.Models.Where(x =>
                (!x.BoardId.HasValue || x.BoardId == boardId) &&
                (!x.TeamId.HasValue || x.TeamId == ownerTeamId)).OrderBy(x => x.Name).ToList()
        };
    }

    public async Task<bool> UpdateBoardAsync(
        Guid boardId,
        string name,
        string? description,
        string status,
        string health = "on_track",
        string? operationProfile = null,
        DateTime? plannedStart = null,
        DateTime? plannedEnd = null,
        decimal? budgetAmount = null)
    {
        ValidateBoardInput(name, plannedStart, plannedEnd, budgetAmount);
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var response = await client.From<Board>()
            .Where(b => b.Id == boardId)
            .Set(b => b.Name, name.Trim())
            .Set(b => b.Description!, description?.Trim())
            .Set(b => b.Status, NormalizeBoardStatus(status))
            .Set(b => b.Health, NormalizeHealth(health))
            .Set(b => b.OperationProfile, NormalizeOperationProfile(operationProfile))
            .Set(b => b.PlannedStart, plannedStart)
            .Set(b => b.PlannedEnd, plannedEnd)
            .Set(b => b.BudgetAmount, budgetAmount.HasValue ? Math.Max(0, budgetAmount.Value) : null)
            .Update();
        return response.Models.Count > 0;
    }

    private static string NormalizeOperationProfile(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "service" => "service",
        "internal" => "internal",
        _ => "delivery"
    };

    public async Task<bool> DeleteBoardAsync(Guid boardId)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        var response = await client.From<Board>().Where(b => b.Id == boardId)
            .Set(b => b.Status, "archived").Update();
        return response.Models.Count > 0;
    }

    public async Task<bool> RestoreBoardAsync(Guid boardId)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        var response = await client.From<Board>().Where(b => b.Id == boardId)
            .Set(b => b.Status, "active").Update();
        return response.Models.Count > 0;
    }

    public async Task<bool> PermanentlyDeleteBoardAsync(Guid boardId, string? confirmationName, Guid actor, bool isAdmin)
    {
        if (boardId == Guid.Empty) throw new InvalidOperationException("Projeto inválido.");

        var client = await _clientFactory.CreateForWorkspaceAsync();
        var board = await client.From<Board>().Where(x => x.Id == boardId).Single();
        if (board == null) return false;
        if (!_clientFactory.SharedWorkspaceEnabled && !isAdmin && board.OwnerId != actor) return false;
        if (!string.Equals(confirmationName?.Trim(), board.Name, StringComparison.Ordinal))
            throw new InvalidOperationException("Digite exatamente o nome do projeto para confirmar a exclusão definitiva.");

        var tasks = await client.From<PulseTask>().Where(x => x.BoardId == boardId).Get();
        var taskIds = tasks.Models.Select(x => x.Id).ToHashSet();
        var storagePaths = new HashSet<string>(StringComparer.Ordinal);

        if (taskIds.Count > 0)
        {
            var files = await client.From<TaskFile>().Get();
            foreach (var file in files.Models.Where(x => taskIds.Contains(x.TaskId)))
                if (!string.IsNullOrWhiteSpace(file.StoragePath)) storagePaths.Add(file.StoragePath);

            try
            {
                var attachments = await client.From<TaskCommentAttachment>().Get();
                foreach (var attachment in attachments.Models.Where(x => taskIds.Contains(x.TaskId)))
                    if (!string.IsNullOrWhiteSpace(attachment.StoragePath)) storagePaths.Add(attachment.StoragePath);
            }
            catch (Postgrest.Exceptions.PostgrestException exception) when (IsMissingChatAttachmentTable(exception))
            {
                _logger.LogInformation("Tabela de anexos do chat indisponível ao excluir o quadro {BoardId}", boardId);
            }
        }

        if (_clientFactory.SharedWorkspaceEnabled)
        {
            var deleted = await client.Rpc<bool>("persist_workspace_board_deletion", new
            {
                p_actor = _clientFactory.RequireActiveWorkspaceActor(), p_board_id = boardId, p_expected_name = board.Name
            });
            if (!deleted) return false;
        }
        else
        {
            await client.From<Board>().Where(x => x.Id == boardId).Delete();
        }
        await RemoveStorageObjectsAfterDeletionAsync(storagePaths, "quadro", boardId);
        return true;
    }

    public async Task<PulseTask?> CreateTaskAsync(
        PulseTask task,
        IEnumerable<Guid>? collaboratorIds = null,
        bool anonymous = false, string? activityProject = null, bool projectSupplied = false)
    {
        if (anonymous) throw new InvalidOperationException("O cadastro público de tarefas está desativado por segurança.");
        var client = await _clientFactory.CreateForWorkspaceAsync();

        var actor = _clientFactory.RequireActiveWorkspaceActor();
        if (task.CreatedBy != actor) throw new UnauthorizedAccessException("Criador inválido.");

        task.Title = task.Title.Trim();
        task.Description = task.Description?.Trim();
        task.Priority = NormalizePriority(task.Priority);
        task.Status = string.IsNullOrWhiteSpace(task.Status) ? "todo" : task.Status;
        task.TargetMonth = string.IsNullOrWhiteSpace(task.TargetMonth) ? null : task.TargetMonth.Trim();
        task.BlockerReason = task.IsBlocked ? task.BlockerReason?.Trim() : null;
        task.CreatedAt = DateTime.UtcNow;
        task.UpdatedAt = DateTime.UtcNow;
        task.CompletedAt = task.Status == "done" ? DateTime.UtcNow : null;

        await EnsureBoardAndStatusAsync(client, task.BoardId, task.Status);
        task.Id = task.Id == Guid.Empty ? Guid.NewGuid() : task.Id;
        activityProject = projectSupplied && !string.IsNullOrEmpty(activityProject) ? activityProject : null;
        if (activityProject != null && !ActivityGrid.Projects.Contains(activityProject))
            throw new InvalidOperationException("Projeto inválido.");

        var parameters = new Dictionary<string, object?>
        {
            ["p_task_id"] = task.Id,
            ["p_board_id"] = task.BoardId,
            ["p_title"] = task.Title,
            ["p_description"] = task.Description,
            ["p_status"] = task.Status,
            ["p_priority"] = task.Priority,
            ["p_start_date"] = task.StartDate,
            ["p_due_date"] = task.DueDate,
            ["p_assigned_to"] = task.AssignedTo,
            ["p_accountable_owner_id"] = task.AccountableOwnerId,
            ["p_created_by"] = task.CreatedBy,
            ["p_workflow_state"] = task.WorkflowState,
            ["p_client_id"] = task.ClientId,
            ["p_target_month"] = task.TargetMonth,
            ["p_estimated_minutes"] = task.EstimatedMinutes,
            ["p_parent_task_id"] = task.ParentTaskId,
            ["p_collaborator_ids"] = (collaboratorIds ?? Array.Empty<Guid>()).Where(id => id != Guid.Empty).Distinct().ToArray()
        };
        var rpc = "create_task_atomic";
        if (_clientFactory.SharedWorkspaceEnabled)
        {
            parameters["p_actor"] = actor;
            parameters["p_activity_project"] = activityProject;
            rpc = "persist_workspace_task";
        }
        else if (activityProject != null)
        {
            parameters["p_activity_project"] = activityProject;
            rpc = "create_task_with_project";
        }
        await client.Rpc(rpc, parameters);
        return await client.From<PulseTask>().Where(existing => existing.Id == task.Id).Single();
    }

    public async Task<PulseTask?> UpdateTaskAsync(
        PulseTask task,
        IEnumerable<Guid>? collaboratorIds = null, string? activityProject = null, bool projectSupplied = false)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var existingResponse = await client.From<PulseTask>()
            .Where(existing => existing.Id == task.Id)
            .Get();
        var existingTask = existingResponse.Models.FirstOrDefault();
        if (existingTask == null || existingTask.BoardId != task.BoardId)
        {
            throw new InvalidOperationException("Tarefa não encontrada neste quadro.");
        }

        var originalProject = existingTask.CustomFields.GetValueOrDefault("activity_project")?.ToString();
        if (projectSupplied)
        {
            if (!string.IsNullOrEmpty(activityProject) && activityProject != originalProject && !ActivityGrid.Projects.Contains(activityProject))
                throw new InvalidOperationException("Projeto inválido.");
            existingTask.CustomFields["activity_project"] = string.IsNullOrEmpty(activityProject) ? null : activityProject;
        }

        // Conservar SLAs antigos e permitir configuração para atividades de suporte.
        var isSupport = SlaRules.IsSupport(existingTask.CustomFields.GetValueOrDefault("activity_project")?.ToString());
        if (!isSupport && existingTask.SlaMinutes == null)
            task.SlaMinutes = null;

        var slaDue = await SlaDeadlineService.CalculateAsync(client, existingTask, task.SlaMinutes);

        await EnsureBoardAndStatusAsync(client, task.BoardId, task.Status);
        try
        {
            await _clientFactory.RunTaskMutationAsync(client, "update_task_with_sla_plan", new
            {
                // The board may have reordered cards after the page was rendered. Use the version
                // read immediately before the RPC so position-only changes do not block form edits.
                p_task_id = task.Id, p_expected_version = task.RowVersion,
                p_title = task.Title.Trim(), p_description = task.Description?.Trim(),
                p_status = task.Status, p_priority = NormalizePriority(task.Priority), p_start_date = task.StartDate,
                p_due_date = task.DueDate, p_assigned_to = task.AssignedTo, p_client_id = task.ClientId,
                p_target_month = string.IsNullOrWhiteSpace(task.TargetMonth) ? null : task.TargetMonth.Trim(),
                p_estimated_minutes = Math.Max(0, task.EstimatedMinutes), p_sla_minutes = task.SlaMinutes,
                // Kept only for compatibility with existing records. Task-level planned value is no
                // longer editable because billing is contract/hour based.
                p_planned_value = existingTask.PlannedValue, p_custom_fields = existingTask.CustomFields,
                p_is_blocked = task.IsBlocked, p_blocker_reason = task.BlockerReason,
                p_collaborator_ids = (collaboratorIds ?? Array.Empty<Guid>()).Where(id => id != Guid.Empty).Distinct().ToArray(),
                p_sla_due_at = slaDue
            });
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(PostgrestMessage(exception,
                "Não foi possível salvar as alterações da tarefa."), exception);
        }
        return await client.From<PulseTask>().Where(existing => existing.Id == task.Id).Single();
    }

    public async Task<bool> MoveTaskAsync(Guid taskId, string newStatus, int positionIndex)
    {
        if (_clientFactory.SharedWorkspaceEnabled)
        {
            await MoveTaskAndReadVersionAsync(taskId, newStatus, positionIndex, null);
        }
        else
        {
            var client = await _clientFactory.CreateForCurrentUserAsync();
            await _clientFactory.RunTaskMutationAsync(client, "move_task_atomic", new
            {
                p_task_id = taskId, p_new_status = newStatus.Trim(), p_position = Math.Max(0, positionIndex)
            });
        }
        return true;
    }

    public async Task<long> MoveTaskAndReadVersionAsync(Guid taskId, string newStatus, int positionIndex, long? expectedVersion)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        var result = await _clientFactory.RunTaskMutationAsync(client, "move_task_atomic", new
        {
            p_actor = _clientFactory.RequireActiveWorkspaceActor(),
            p_task_id = taskId,
            p_new_status = newStatus.Trim(),
            p_position = Math.Max(0, positionIndex),
            p_expected_version = expectedVersion
        });
        return JsonSerializer.Deserialize<long>(result.Content!);
    }

    public async Task<bool> UpdateTaskScheduleAsync(Guid taskId, long expectedVersion, DateTime startDate, DateTime dueDate)
    {
        if (taskId == Guid.Empty) throw new InvalidOperationException("Tarefa inválida.");
        if (expectedVersion <= 0) throw new InvalidOperationException("A versão da tarefa é inválida. Recarregue a página.");
        startDate = startDate.Date;
        dueDate = dueDate.Date;
        if (dueDate < startDate)
            throw new InvalidOperationException("O prazo não pode ser anterior à data de início.");

        var client = await _clientFactory.CreateForCurrentUserAsync();
        try
        {
            await client.Rpc("update_task_schedule_atomic", new
            {
                p_task_id = taskId,
                p_expected_version = expectedVersion,
                p_start_date = startDate,
                p_due_date = dueDate
            });
            return true;
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(PostgrestMessage(exception,
                "Não foi possível atualizar o cronograma da tarefa."), exception);
        }
    }

    public async Task<bool> PermanentlyDeleteTaskAsync(Guid taskId)
    {
        if (taskId == Guid.Empty) throw new InvalidOperationException("Tarefa inválida.");

        var client = await _clientFactory.CreateForWorkspaceAsync();
        var task = await client.From<PulseTask>().Where(x => x.Id == taskId).Single();
        if (task == null) return false;
        if (!task.ArchivedAt.HasValue)
            throw new InvalidOperationException("Arquive a tarefa antes de excluí-la definitivamente.");

        var storagePaths = new HashSet<string>(StringComparer.Ordinal);
        // O cliente PostgREST não serializa Guid como critério de Filter. A expressão
        // tipada gera o filtro UUID corretamente antes da exclusão definitiva.
        var files = await client.From<TaskFile>().Where(file => file.TaskId == taskId).Get();
        foreach (var file in files.Models)
            if (!string.IsNullOrWhiteSpace(file.StoragePath)) storagePaths.Add(file.StoragePath);

        try
        {
            var attachments = await client.From<TaskCommentAttachment>()
                .Where(attachment => attachment.TaskId == taskId).Get();
            foreach (var attachment in attachments.Models)
                if (!string.IsNullOrWhiteSpace(attachment.StoragePath)) storagePaths.Add(attachment.StoragePath);
        }
        catch (Postgrest.Exceptions.PostgrestException exception) when (IsMissingChatAttachmentTable(exception))
        {
            _logger.LogInformation("Tabela de anexos do chat indisponível ao excluir a tarefa {TaskId}", taskId);
        }

        try
        {
            await client.Rpc("permanently_delete_archived_task", TaskRemovalParameters(taskId));
            await RemoveStorageObjectsAfterDeletionAsync(storagePaths, "tarefa", taskId);
            return true;
        }
        catch (Postgrest.Exceptions.PostgrestException exception)
        {
            throw new InvalidOperationException(TaskRemovalMessage(exception,
                "Não foi possível excluir a tarefa definitivamente."), exception);
        }
    }

    public async Task<TaskDeletionAttemptResult> ArchiveAndPermanentlyDeleteTaskAsync(Guid taskId)
    {
        // Uma exclusão solicitada a partir da tarefa sempre passa pelo arquivamento.
        // Se o banco detectar dados que exigem retenção (horas, subtarefas ou
        // dependências), a tarefa permanece arquivada e pode ser restaurada.
        await DeleteTaskAsync(taskId);
        try
        {
            var deleted = await PermanentlyDeleteTaskAsync(taskId);
            return deleted
                ? new(true, false, null)
                : new(false, true, "A tarefa foi arquivada, mas não pôde ser excluída definitivamente.");
        }
        catch (InvalidOperationException exception)
        {
            return new(false, true, exception.Message);
        }
    }

    public async Task<bool> DeleteTaskAsync(Guid taskId)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        await client.Rpc("archive_task", TaskRemovalParameters(taskId));
        return true;
    }

    private object TaskRemovalParameters(Guid taskId) => _clientFactory.SharedWorkspaceEnabled
        ? new { p_actor = _clientFactory.RequireActiveWorkspaceActor(), p_task_id = taskId }
        : new { p_task_id = taskId };

    public sealed record TaskDeletionAttemptResult(bool Deleted, bool Archived, string? Message);

    public async Task<bool> RestoreTaskAsync(Guid taskId)
    {
        var client = await _clientFactory.CreateForWorkspaceAsync();
        await client.Rpc("restore_task", TaskRemovalParameters(taskId));
        return true;
    }

    public async Task<TaskCommentSubmissionResult> AddCommentAsync(
        Guid taskId,
        Guid userId,
        string? content,
        IReadOnlyList<CommentImageUpload>? images = null,
        string messageType = "message",
        Guid? replyToId = null,
        IReadOnlyList<Guid>? mentionedUserIds = null)
    {
        images ??= Array.Empty<CommentImageUpload>();
        var normalizedContent = content?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedContent) && images.Count == 0)
            throw new InvalidOperationException("Escreva uma mensagem ou anexe uma imagem.");
        if (normalizedContent.Length > 5000)
            throw new InvalidOperationException("A mensagem deve ter no máximo 5.000 caracteres.");
        if (messageType is not ("message" or "question"))
            throw new InvalidOperationException("Tipo de mensagem inválido.");

        var client = await _clientFactory.CreateForCurrentUserAsync();
        var task = await client.From<PulseTask>().Where(t => t.Id == taskId).Single()
            ?? throw new InvalidOperationException("Tarefa não encontrada ou sem acesso.");
        if (replyToId.HasValue)
        {
            var replied = await client.From<TaskComment>().Where(c => c.Id == replyToId.Value).Single();
            if (replied == null || replied.TaskId != taskId || replied.DeletedAt.HasValue)
                throw new InvalidOperationException("A mensagem respondida não pertence a esta tarefa.");
        }
        var response = await client.From<TaskComment>().Insert(new TaskComment
        {
            TaskId = taskId,
            UserId = userId,
            Content = string.IsNullOrWhiteSpace(normalizedContent) ? "Imagem anexada" : normalizedContent,
            MessageType = messageType,
            ReplyToId = replyToId,
            CreatedAt = DateTime.UtcNow
        });
        var comment = response.Models.FirstOrDefault();
        if (comment == null) return new TaskCommentSubmissionResult(null);
        string? mentionWarning = null;
        foreach (var mentionedUserId in (mentionedUserIds ?? Array.Empty<Guid>()).Where(id => id != Guid.Empty && id != userId).Distinct())
        {
            try
            {
                await client.From<TaskMention>().Insert(new TaskMention
                {
                    TaskId = taskId, CommentId = comment.Id, MentionedUserId = mentionedUserId,
                    MentionedBy = userId, CreatedAt = DateTime.UtcNow
                });
            }
            catch (Exception mentionError)
            {
                _logger.LogWarning(mentionError,
                    "Mensagem {CommentId} salva, mas a menção ao usuário {MentionedUserId} falhou",
                    comment.Id, mentionedUserId);
                mentionWarning = "Mensagem enviada, mas não foi possível avisar uma ou mais pessoas mencionadas.";
            }
        }
        if (images.Count == 0) return new TaskCommentSubmissionResult(comment, mentionWarning);

        var storage = _clientFactory.CreateServiceClient().Storage.From(TaskChatBucket);
        var uploadedPaths = new List<string>();
        try
        {
            foreach (var image in images)
            {
                var extension = ImageExtension(image.ContentType);
                var storagePath = $"{task.BoardId:N}/{taskId:N}/{comment.Id:N}/{Guid.NewGuid():N}{extension}";
                await storage.Upload(image.Content, storagePath, new Supabase.Storage.FileOptions
                {
                    CacheControl = "3600",
                    ContentType = image.ContentType,
                    Upsert = false
                });
                uploadedPaths.Add(storagePath);
                await client.From<TaskCommentAttachment>().Insert(new TaskCommentAttachment
                {
                    CommentId = comment.Id,
                    TaskId = taskId,
                    UploadedBy = userId,
                    StoragePath = storagePath,
                    FileName = image.FileName,
                    ContentType = image.ContentType,
                    FileSize = image.Content.LongLength,
                    CreatedAt = DateTime.UtcNow
                });
            }
            return new TaskCommentSubmissionResult(comment, mentionWarning);
        }
        catch (Exception exception)
        {
            if (uploadedPaths.Count > 0)
            {
                try { await storage.Remove(uploadedPaths); }
                catch (Exception cleanupError) { _logger.LogWarning(cleanupError, "Falha ao limpar anexos do comentário {CommentId}", comment.Id); }
            }
            await client.From<TaskComment>().Where(c => c.Id == comment.Id && c.UserId == userId).Delete();
            if (exception is Postgrest.Exceptions.PostgrestException postgrestException && IsMissingChatAttachmentTable(postgrestException))
                throw new InvalidOperationException("O módulo de imagens do chat ainda não foi instalado no Supabase.", exception);
            throw;
        }
    }

    public async Task<bool> UpdateCommentAsync(Guid commentId, Guid userId, string content)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var response = await client.From<TaskComment>()
            .Where(c => c.Id == commentId && c.UserId == userId && c.DeletedAt == null)
            .Set(c => c.Content, content.Trim())
            .Set(c => c.UpdatedAt, DateTime.UtcNow)
            .Update();
        return response.Models.Count > 0;
    }

    public async Task<bool> DeleteCommentAsync(Guid commentId, Guid userId)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var comment = await client.From<TaskComment>()
            .Where(c => c.Id == commentId && c.UserId == userId)
            .Single();
        if (comment == null || comment.DeletedAt.HasValue) return false;

        var attachments = await client.From<TaskCommentAttachment>()
            .Where(a => a.CommentId == commentId)
            .Get();
        var response = await client.From<TaskComment>()
            .Where(c => c.Id == commentId && c.UserId == userId && c.DeletedAt == null)
            .Set(c => c.Content, "Mensagem excluída")
            .Set(c => c.DeletedAt, DateTime.UtcNow)
            .Set(c => c.UpdatedAt, DateTime.UtcNow)
            .Update();
        if (response.Models.Count == 0) return false;

        foreach (var attachment in attachments.Models)
            await client.From<TaskCommentAttachment>().Where(a => a.Id == attachment.Id).Delete();
        if (attachments.Models.Count > 0)
        {
            try
            {
                await _clientFactory.CreateServiceClient().Storage.From(TaskChatBucket)
                    .Remove(attachments.Models.Select(a => a.StoragePath).ToList());
            }
            catch (Exception cleanupError)
            {
                _logger.LogWarning(cleanupError, "Falha ao remover arquivos do comentário {CommentId}", commentId);
            }
        }
        return true;
    }

    public async Task<CommentAttachmentContent?> GetCommentAttachmentAsync(Guid attachmentId)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var attachment = await client.From<TaskCommentAttachment>()
            .Where(a => a.Id == attachmentId)
            .Single();
        if (attachment == null) return null;
        var bytes = await _clientFactory.CreateServiceClient().Storage.From(TaskChatBucket)
            .Download(attachment.StoragePath, (EventHandler<float>?)null);
        return new CommentAttachmentContent(attachment.FileName, attachment.ContentType, bytes);
    }

    public async Task<TaskFile?> AddTaskFileAsync(Guid taskId, Guid userId, string fileName, string contentType,
        byte[] content, string? description, Guid? previousVersionId = null)
    {
        if (content.Length == 0 || content.Length > 25 * 1024 * 1024)
            throw new InvalidOperationException("O arquivo deve ter no máximo 25 MB.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var task = await client.From<PulseTask>().Where(x => x.Id == taskId).Single()
            ?? throw new InvalidOperationException("Tarefa não encontrada.");
        var version = 1;
        if (previousVersionId.HasValue)
        {
            var previous = await client.From<TaskFile>().Where(x => x.Id == previousVersionId.Value).Single();
            if (previous == null || previous.TaskId != taskId) throw new InvalidOperationException("Versão anterior inválida.");
            version = previous.Version + 1;
        }
        var safeExtension = Path.GetExtension(fileName).ToLowerInvariant();
        if (safeExtension.Length > 10) safeExtension = string.Empty;
        var storagePath = $"attachments/{task.BoardId:N}/{taskId:N}/{Guid.NewGuid():N}{safeExtension}";
        await _clientFactory.CreateServiceClient().Storage.From(TaskFilesBucket).Upload(content, storagePath,
            new Supabase.Storage.FileOptions { CacheControl = "3600", ContentType = contentType, Upsert = false });
        try
        {
            var inserted = await client.From<TaskFile>().Insert(new TaskFile
            {
                TaskId = taskId, UploadedBy = userId, StoragePath = storagePath, FileName = Path.GetFileName(fileName),
                ContentType = contentType, FileSize = content.LongLength, Description = description?.Trim(),
                Version = version, PreviousVersionId = previousVersionId, CreatedAt = DateTime.UtcNow
            });
            return inserted.Models.FirstOrDefault();
        }
        catch
        {
            await _clientFactory.CreateServiceClient().Storage.From(TaskFilesBucket).Remove(new List<string> { storagePath });
            throw;
        }
    }

    public async Task<CommentAttachmentContent?> GetTaskFileAsync(Guid id)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var file = await client.From<TaskFile>().Where(x => x.Id == id).Single();
        if (file == null) return null;
        var bytes = await _clientFactory.CreateServiceClient().Storage.From(StorageBucketForPath(file.StoragePath))
            .Download(file.StoragePath, (EventHandler<float>?)null);
        return new CommentAttachmentContent(file.FileName, file.ContentType, bytes);
    }

    private static string ImageExtension(string contentType) => contentType.ToLowerInvariant() switch
    {
        "image/jpeg" => ".jpg",
        "image/png" => ".png",
        "image/webp" => ".webp",
        "image/gif" => ".gif",
        _ => throw new InvalidOperationException("Formato de imagem não permitido.")
    };

    private static string StorageBucketForPath(string path) =>
        path.StartsWith("attachments/", StringComparison.Ordinal) ? TaskFilesBucket : TaskChatBucket;

    // Storage não participa da transação PostgreSQL. Primeiro confirmamos a exclusão
    // no banco; caso o Storage fique indisponível, o objeto restante não tem mais
    // metadados nem rota de download e fica registrado para limpeza operacional.
    private async Task RemoveStorageObjectsAfterDeletionAsync(IEnumerable<string> storagePaths, string entityName, Guid entityId)
    {
        var paths = storagePaths.Distinct(StringComparer.Ordinal).ToList();
        if (paths.Count == 0) return;

        try
        {
            var client = _clientFactory.CreateServiceClient();
            foreach (var group in paths.GroupBy(StorageBucketForPath))
                foreach (var batch in group.Chunk(100))
                    await client.Storage.From(group.Key).Remove(batch.ToList());
        }
        catch (Exception exception)
        {
            _logger.LogError(exception,
                "A exclusão do banco da {EntityName} {EntityId} foi concluída, mas {StorageObjectCount} objeto(s) privados precisam de limpeza no Storage.",
                entityName, entityId, paths.Count);
        }
    }

    private static bool IsMissingChatAttachmentTable(Postgrest.Exceptions.PostgrestException exception) =>
        exception.Content?.Contains("\"code\":\"PGRST205\"", StringComparison.OrdinalIgnoreCase) == true &&
        exception.Content.Contains("task_comment_attachments", StringComparison.OrdinalIgnoreCase);

    internal static string TaskRemovalMessage(Postgrest.Exceptions.PostgrestException exception, string fallback)
    {
        var reason = PostgrestMessage(exception, string.Empty);
        return reason switch
        {
            _ when reason.Contains("apontamentos de horas", StringComparison.OrdinalIgnoreCase) =>
                "Não é possível excluir a tarefa porque ela tem apontamentos de horas.",
            _ when reason.Contains("pré-requisito", StringComparison.OrdinalIgnoreCase) =>
                "Não é possível remover a tarefa porque outra atividade ativa depende dela.",
            _ when reason.StartsWith("Exclua ou restaure as subtarefas", StringComparison.Ordinal) => reason,
            _ when reason.StartsWith("Arquive a tarefa", StringComparison.Ordinal) => reason,
            _ => fallback
        };
    }

    internal static string PostgrestMessage(Postgrest.Exceptions.PostgrestException exception, string fallback)
    {
        if (string.IsNullOrWhiteSpace(exception.Content)) return fallback;
        if (exception.Content.Contains("row-level security", StringComparison.OrdinalIgnoreCase))
            return "O banco recusou a criação do projeto por uma regra de acesso. Se o problema continuar, contate o administrador.";
        try
        {
            using var document = JsonDocument.Parse(exception.Content);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("message", out var message) &&
                   message.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(message.GetString())
                ? message.GetString()!
                : fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    public async Task<TimeLog?> AddTimeLogAsync(TimeLog log)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var taskResponse = await client.From<PulseTask>().Where(t => t.Id == log.TaskId).Get();
        var task = taskResponse.Models.FirstOrDefault()
            ?? throw new InvalidOperationException("Tarefa não encontrada.");
        log.Minutes = Math.Max(1, log.Minutes);
        log.LogDate = log.LogDate == default ? DateTime.UtcNow.Date : log.LogDate.Date;
        var rates = await client.From<UserRate>().Where(rate => rate.UserId == log.UserId).Get();
        var contracts = await client.From<ClientContract>().Get();
        var contract = contracts.Models.FirstOrDefault(item => item.IsActive &&
            task.ClientId.HasValue && item.ClientId == task.ClientId.Value &&
            (!item.BoardId.HasValue || item.BoardId == task.BoardId) &&
            item.StartsOn.Date <= log.LogDate.Date && (!item.EndsOn.HasValue || item.EndsOn.Value.Date >= log.LogDate.Date));
        log.CostRateSnapshot = rates.Models.FirstOrDefault()?.HourlyRate ?? 0;
        log.BillingRateSnapshot = log.IsBillable ? contract?.BillingRate ?? 0 : 0;
        log.ApprovalStatus = "pending";
        log.BillingStatus = "unbilled";
        log.CreatedAt = DateTime.UtcNow;
        var response = await client.From<TimeLog>().Insert(log);
        return response.Models.FirstOrDefault();
    }

    public async Task<TaskChecklist?> AddChecklistItemAsync(Guid taskId, string title, int position)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var response = await client.From<TaskChecklist>().Insert(new TaskChecklist
        {
            TaskId = taskId,
            Title = title.Trim(),
            PositionIndex = position,
            IsCompleted = false,
            CreatedAt = DateTime.UtcNow
        });
        return response.Models.FirstOrDefault();
    }

    public async Task<bool> ToggleChecklistItemAsync(Guid id, bool completed)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var response = await client.From<TaskChecklist>()
            .Where(i => i.Id == id)
            .Set(i => i.IsCompleted, completed)
            .Update();
        return response.Models.Count > 0;
    }

    public async Task<bool> DeleteChecklistItemAsync(Guid id)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.From<TaskChecklist>().Where(i => i.Id == id).Delete();
        return true;
    }

    private static async Task EnsureBoardAndStatusAsync(
        Supabase.Client client,
        Guid boardId,
        string status)
    {
        var response = await client.From<Board>()
            .Where(board => board.Id == boardId)
            .Get();
        var board = response.Models.FirstOrDefault();
        if (board == null)
        {
            throw new InvalidOperationException("Quadro não encontrado ou sem permissão de acesso.");
        }

        var validStatuses = board.Settings?.Count > 0
            ? board.Settings.Select(column => column.Id)
            : new[] { "todo", "in-progress", "done" };
        if (!validStatuses.Contains(status, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("A etapa selecionada não existe neste quadro.");
        }
    }

    private static async Task ReplaceCollaboratorsAsync(
        Supabase.Client client,
        Guid taskId,
        IEnumerable<Guid> collaboratorIds)
    {
        await client.From<TaskCollaborator>()
            .Where(collaborator => collaborator.TaskId == taskId)
            .Delete();

        foreach (var userId in collaboratorIds.Where(id => id != Guid.Empty).Distinct())
        {
            await client.From<TaskCollaborator>().Insert(new TaskCollaborator
            {
                TaskId = taskId,
                UserId = userId,
                Role = "collaborator",
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    private static string NormalizePriority(string? priority)
    {
        return priority?.Trim().ToLowerInvariant() switch
        {
            "low" or "baixa" or "baixo" => "low",
            "high" or "alta" or "alto" => "high",
            "critical" or "crítica" or "critica" or "urgente" => "critical",
            _ => "medium"
        };
    }

    private static string NormalizeBoardStatus(string? status)
    {
        return status?.Trim().ToLowerInvariant() switch
        {
            "paused" => "paused",
            "archived" => "archived",
            _ => "active"
        };
    }

    private static string NormalizeHealth(string? health) => health switch
    {
        "at_risk" => "at_risk",
        "off_track" => "off_track",
        "on_hold" => "on_hold",
        _ => "on_track"
    };

    private static void ValidateBoardInput(string? name, DateTime? plannedStart, DateTime? plannedEnd, decimal? budgetAmount)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 120)
            throw new InvalidOperationException("O nome do quadro deve ter entre 1 e 120 caracteres.");
        if (plannedStart.HasValue && plannedEnd.HasValue && plannedEnd.Value.Date < plannedStart.Value.Date)
            throw new InvalidOperationException("O fim planejado não pode ser anterior ao início.");
        if (budgetAmount < 0) throw new InvalidOperationException("O orçamento não pode ser negativo.");
    }
}
#pragma warning restore CS8603
