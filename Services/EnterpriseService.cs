using PulseBoardMigration.Models;
using PulseBoardMigration.Domain;

namespace PulseBoardMigration.Services;

public class EnterpriseService
{
    private readonly SupabaseClientFactory _clientFactory;

    public EnterpriseService(SupabaseClientFactory clientFactory) => _clientFactory = clientFactory;

    public async Task<EnterprisePlanningViewModel> GetPlanningAsync(Guid currentUserId, bool isAdmin,
        Guid? teamId = null, Guid? boardId = null, DateTime? from = null, DateTime? to = null)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var periodStart = (from ?? DateTime.UtcNow.Date).Date;
        var periodEnd = (to ?? periodStart.AddDays(30)).Date;
        if (periodEnd < periodStart) periodEnd = periodStart.AddDays(30);
        if ((periodEnd - periodStart).TotalDays > 366) periodEnd = periodStart.AddDays(366);
        var boards = await client.From<Board>().Get();
        var profiles = await client.From<Profile>().Get();
        var teams = await client.From<Team>().Get();
        var tasks = await client.From<PulseTask>().Get();
        var schedules = await client.From<WorkSchedule>().Get();
        var holidays = await client.From<CompanyHoliday>().Get();
        var absences = await client.From<UserAbsence>().Get();
        var baselines = await client.From<ProjectBaseline>().Get();
        var dependencies = await client.From<PortfolioDependency>().Get();
        var templates = await client.From<TaskTemplate>().Get();
        var recurring = await client.From<RecurringTaskRule>().Get();
        var currentProfile = profiles.Models.FirstOrDefault(x => x.Id == currentUserId)
            ?? throw new InvalidOperationException("Perfil do usuário não encontrado.");
        var activeProfiles = profiles.Models.Where(x => x.IsActive && (isAdmin || x.TeamId == currentProfile.TeamId))
            .OrderBy(x => x.FullName ?? x.Email).ToList();
        var allowedOwnerIds = activeProfiles.Select(x => x.Id).ToHashSet();
        var activeBoards = boards.Models.Where(x => x.Status != "archived" && (isAdmin || allowedOwnerIds.Contains(x.OwnerId)))
            .OrderBy(x => x.Name).ToList();
        var boardOwners = activeProfiles.ToDictionary(x => x.Id);
        var scopedBoards = activeBoards.Where(board =>
            (!boardId.HasValue || board.Id == boardId.Value) &&
            (!teamId.HasValue || boardOwners.TryGetValue(board.OwnerId, out var owner) && owner.TeamId == teamId)).ToList();
        var scopedBoardIds = scopedBoards.Select(x => x.Id).ToHashSet();
        var scopedProfiles = activeProfiles.Where(x => !teamId.HasValue || x.TeamId == teamId).ToList();
        var scopedTasks = tasks.Models.Where(x => x.ArchivedAt == null && scopedBoardIds.Contains(x.BoardId)).ToList();
        var periodTasks = scopedTasks.Where(task => PlanningRules.OverlapsPeriod(task.StartDate, task.DueDate, periodStart, periodEnd)).ToList();
        var scopedEffortTasks = WorkRules.LeafTasksForEffort(scopedTasks);
        var capacityProfiles = boardId.HasValue && !teamId.HasValue
            ? scopedProfiles.Where(person => scopedTasks.Any(task => task.AssignedTo == person.Id) || scopedBoards.Any(board => board.OwnerId == person.Id)).ToList()
            : scopedProfiles;
        var today = DateTime.UtcNow.Date;
        var relevantHolidays = holidays.Models.Where(x => x.HolidayDate.Date >= periodStart && x.HolidayDate.Date <= periodEnd).ToList();
        var relevantAbsences = absences.Models.Where(x => x.Status == "approved" && x.StartsOn.Date <= periodEnd && x.EndsOn.Date >= periodStart).ToList();
        var capacityProfileIds = capacityProfiles.Select(x => x.Id).ToHashSet();
        var capacityByDay = Enumerable.Range(0, (periodEnd - periodStart).Days + 1)
            .Select(offset => periodStart.AddDays(offset)).ToDictionary(day => day, _ => 0);
        foreach (var person in capacityProfiles)
            foreach (var day in capacityByDay.Keys.ToList())
                capacityByDay[day] += CalculateDailyCapacity(person, schedules.Models, relevantHolidays, relevantAbsences, day);

        var allocatedByDay = capacityByDay.Keys.ToDictionary(day => day, _ => 0m);
        var unassignedMinutes = 0m;
        var unscheduledMinutes = 0m;
        foreach (var task in scopedEffortTasks.Where(task => task.Status != "done"))
        {
            var estimate = Math.Max(0, task.EstimatedMinutes);
            if (estimate == 0) continue;
            if (!PlanningRules.HasCompleteSchedule(task.StartDate, task.DueDate))
            {
                unscheduledMinutes += estimate;
                continue;
            }

            var taskStart = task.StartDate!.Value.Date;
            var taskEnd = task.DueDate!.Value.Date;
            if (taskEnd < taskStart) taskEnd = taskStart;
            var overlapStart = taskStart < periodStart ? periodStart : taskStart;
            var overlapEnd = taskEnd > periodEnd ? periodEnd : taskEnd;

            var taskDays = Math.Max(1, (taskEnd - taskStart).Days + 1);
            var overlapDays = overlapEnd >= overlapStart ? (overlapEnd - overlapStart).Days + 1 : 0;
            var effortInPeriod = estimate * (decimal)overlapDays / taskDays;
            if (!task.AssignedTo.HasValue)
            {
                unassignedMinutes += effortInPeriod;
                continue;
            }
            if (!capacityProfileIds.Contains(task.AssignedTo.Value))
            {
                unassignedMinutes += effortInPeriod;
                continue;
            }
            if (overlapDays == 0) continue;

            var dailyEffort = estimate / (decimal)taskDays;
            for (var day = overlapStart; day <= overlapEnd; day = day.AddDays(1))
                allocatedByDay[day] += dailyEffort;
        }

        var capacity = capacityByDay.Values.Sum();
        var allocated = (int)Math.Round(allocatedByDay.Values.Sum(), MidpointRounding.AwayFromZero);
        var overCapacityDays = capacityByDay.Count(item => allocatedByDay[item.Key] > item.Value);
        var peakCapacityUtilization = capacityByDay.Count == 0 ? 0 : capacityByDay.Max(item =>
            item.Value == 0 ? (allocatedByDay[item.Key] > 0 ? 200m : 0m) : allocatedByDay[item.Key] * 100m / item.Value);
        var dependencyList = dependencies.Models.Where(x => scopedBoardIds.Contains(x.PredecessorBoardId) || scopedBoardIds.Contains(x.SuccessorBoardId)).ToList();
        var conflicts = dependencyList.Where(dependency => IsDependencyConflict(dependency, activeBoards)).ToHashSet();
        var activeBaselines = baselines.Models.Where(x => x.IsActive)
            .GroupBy(x => x.BoardId).ToDictionary(x => x.Key, x => x.OrderByDescending(y => y.Version).First());
        var metrics = scopedBoards.Select(board =>
        {
            var boardTasks = periodTasks.Where(x => x.BoardId == board.Id).ToList();
            var allBoardTasks = scopedTasks.Where(x => x.BoardId == board.Id).ToList();
            var boardEffortTasks = WorkRules.LeafTasksForEffort(boardTasks);
            var allBoardEffortTasks = WorkRules.LeafTasksForEffort(allBoardTasks);
            var open = boardTasks.Where(x => x.Status != "done").ToList();
            var forecast = board.ForecastEnd ?? allBoardTasks.Where(x => x.Status != "done" && x.DueDate.HasValue).Select(x => x.DueDate).Max();
            var comparison = forecast ?? board.PlannedEnd;
            var baselineEstimate = activeBaselines.TryGetValue(board.Id, out var baseline)
                ? SnapshotInt(baseline.Snapshot, "estimatedMinutes") : null;
            // Baselines created before the audit stored parent and child estimates together.
            // Preserve their historical scope while new snapshots use leaf tasks.
            var baselineUsesLeafTasks = baseline != null && SnapshotString(baseline.Snapshot, "estimatedMinutesScope") == "leaf_tasks";
            var currentEstimate = (baselineUsesLeafTasks ? allBoardEffortTasks : allBoardTasks)
                .Sum(x => Math.Max(0, x.EstimatedMinutes));
            return new PlanningBoardMetric
            {
                BoardId = board.Id, Name = board.Name, Health = board.Health,
                OpenTasks = open.Count, OverdueTasks = open.Count(x => x.DueDate < today),
                BlockedTasks = open.Count(x => x.IsBlocked), EstimatedMinutes = boardEffortTasks.Where(x => x.Status != "done").Sum(x => Math.Max(0, x.EstimatedMinutes)),
                BaselineEstimatedMinutes = baselineEstimate,
                EffortVarianceMinutes = baselineEstimate.HasValue ? currentEstimate - baselineEstimate.Value : 0,
                PlannedEnd = board.PlannedEnd, BaselineEnd = board.BaselineEnd, ForecastEnd = forecast,
                ScheduleVarianceDays = board.BaselineEnd.HasValue && comparison.HasValue
                    ? (comparison.Value.Date - board.BaselineEnd.Value.Date).Days : 0,
                HasDependencyConflict = conflicts.Any(x => x.PredecessorBoardId == board.Id || x.SuccessorBoardId == board.Id)
            };
        }).OrderByDescending(x => x.OverdueTasks > 0 || x.BlockedTasks > 0 || x.HasDependencyConflict)
          .ThenByDescending(x => x.ScheduleVarianceDays).ThenBy(x => x.Name).ToList();

        var scopeTeamIds = capacityProfiles.Select(x => x.TeamId).Where(x => x.HasValue).Select(x => x!.Value).ToHashSet();
        var scopedHolidays = relevantHolidays.Where(holiday => !holiday.TeamId.HasValue || scopeTeamIds.Contains(holiday.TeamId.Value)).ToList();
        var scopedAbsences = relevantAbsences.Where(absence => capacityProfileIds.Contains(absence.UserId)).ToList();
        var scopedBaselines = baselines.Models.Where(baseline => scopedBoardIds.Contains(baseline.BoardId)).ToList();
        var scopedTemplates = templates.Models.Where(template =>
            (!template.BoardId.HasValue || scopedBoardIds.Contains(template.BoardId.Value)) &&
            (!template.TeamId.HasValue || scopeTeamIds.Contains(template.TeamId.Value))).ToList();
        var scopedRecurring = recurring.Models.Where(rule => scopedBoardIds.Contains(rule.BoardId)).ToList();

        return new EnterprisePlanningViewModel
        {
            Boards = activeBoards,
            Profiles = activeProfiles,
            Teams = teams.Models.Where(x => isAdmin || x.Id == currentProfile.TeamId).OrderBy(x => x.Name).ToList(),
            Holidays = scopedHolidays.OrderBy(x => x.HolidayDate).ToList(),
            Absences = scopedAbsences.OrderByDescending(x => x.StartsOn).ToList(),
            Baselines = scopedBaselines.OrderByDescending(x => x.CreatedAt).ToList(),
            PortfolioDependencies = dependencyList.OrderByDescending(x => x.CreatedAt).ToList(),
            Templates = scopedTemplates.OrderBy(x => x.Name).ToList(),
            RecurringRules = scopedRecurring.OrderByDescending(x => x.IsActive).ThenBy(x => x.NextRunAt).ToList(),
            ProjectMetrics = metrics, SelectedTeamId = teamId, SelectedBoardId = boardId,
            CurrentUserTeamId = currentProfile.TeamId, IsAdmin = isAdmin,
            PeriodStart = periodStart, PeriodEnd = periodEnd, EffectiveCapacityMinutes = capacity,
            AllocatedMinutes = allocated, UnassignedMinutes = (int)Math.Round(unassignedMinutes, MidpointRounding.AwayFromZero),
            UnscheduledMinutes = (int)Math.Round(unscheduledMinutes, MidpointRounding.AwayFromZero),
            OverCapacityDays = overCapacityDays, PeakCapacityUtilizationPercent = peakCapacityUtilization,
            OpenTasks = periodTasks.Count(x => x.Status != "done"),
            OverdueTasks = periodTasks.Count(x => x.Status != "done" && x.DueDate < today),
            DependencyConflicts = conflicts.Count
        };
    }

    private static int? SnapshotInt(Dictionary<string, object?> snapshot, string key)
    {
        if (!snapshot.TryGetValue(key, out var value) || value is null) return null;
        return int.TryParse(value.ToString(), out var parsed) ? parsed : null;
    }

    private static string? SnapshotString(Dictionary<string, object?> snapshot, string key) =>
        snapshot.TryGetValue(key, out var value) ? value?.ToString() : null;

    public async Task AddHolidayAsync(DateTime date, string name, Guid? teamId, Guid actorId, bool isAdmin)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Informe o nome do feriado.");
        if (date == default) throw new InvalidOperationException("Informe a data do feriado.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        if (!isAdmin)
        {
            var actor = await client.From<Profile>().Where(x => x.Id == actorId).Single()
                ?? throw new InvalidOperationException("Perfil do usuário não encontrado.");
            if (!teamId.HasValue || teamId != actor.TeamId)
                throw new InvalidOperationException("Gestores podem registrar feriados apenas para a própria equipe.");
        }
        await client.From<CompanyHoliday>().Insert(new CompanyHoliday
        {
            HolidayDate = date.Date, Name = name.Trim(), TeamId = teamId, CreatedBy = actorId, CreatedAt = DateTime.UtcNow
        });
    }

    public async Task AddAbsenceAsync(Guid userId, string type, DateTime startsOn, DateTime endsOn, string? notes, Guid actorId, bool isAdmin)
    {
        if (userId == Guid.Empty) throw new InvalidOperationException("Selecione uma pessoa.");
        if (endsOn.Date < startsOn.Date) throw new InvalidOperationException("O fim da ausência deve ser posterior ao início.");
        if (type is not ("vacation" or "leave" or "training" or "day_off" or "other")) type = "other";
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var target = await client.From<Profile>().Where(x => x.Id == userId).Single()
            ?? throw new InvalidOperationException("Pessoa não encontrada.");
        if (!target.IsActive) throw new InvalidOperationException("Não é possível registrar ausência para uma pessoa inativa.");
        if (!isAdmin)
        {
            var actor = await client.From<Profile>().Where(x => x.Id == actorId).Single()
                ?? throw new InvalidOperationException("Perfil do usuário não encontrado.");
            if (target.TeamId != actor.TeamId)
                throw new InvalidOperationException("Gestores podem registrar ausências apenas para a própria equipe.");
        }
        await client.From<UserAbsence>().Insert(new UserAbsence
        {
            UserId = userId, AbsenceType = type, StartsOn = startsOn.Date, EndsOn = endsOn.Date,
            Notes = notes?.Trim(), Status = "approved", CreatedBy = actorId, CreatedAt = DateTime.UtcNow
        });
    }

    public async Task CaptureBaselineAsync(Guid boardId, string name, Guid actorId)
    {
        if (boardId == Guid.Empty) throw new InvalidOperationException("Selecione um projeto.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.Rpc<Guid>("capture_project_baseline", new
        {
            p_board_id = boardId,
            p_name = string.IsNullOrWhiteSpace(name) ? null : name.Trim()
        });
    }

    public async Task AddPortfolioDependencyAsync(Guid predecessor, Guid successor, string type, int lagDays, Guid actorId)
    {
        if (predecessor == successor) throw new InvalidOperationException("Um projeto não pode depender dele mesmo.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var edges = new List<(Guid Predecessor, Guid Successor)>();
        const int pageSize = 200;
        Guid? after = null;
        while (true)
        {
            var query = client.From<PortfolioDependency>()
                .Order("id", Postgrest.Constants.Ordering.Ascending)
                .Limit(pageSize);
            if (after.HasValue)
                query = query.Filter("id", Postgrest.Constants.Operator.GreaterThan, after.Value.ToString());
            var page = (await query.Get()).Models;
            edges.AddRange(page.Select(edge => (edge.PredecessorBoardId, edge.SuccessorBoardId)));
            if (page.Count < pageSize) break;
            after = page[^1].Id;
        }
        if (PlanningRules.WouldCreatePortfolioCycle(predecessor, successor, edges))
            throw new InvalidOperationException("Esta dependência cria um ciclo no portfólio.");

        await client.Rpc<Guid>("add_portfolio_dependency", new
        {
            p_predecessor_board_id = predecessor, p_successor_board_id = successor,
            p_dependency_type = PlanningRules.NormalizeDependencyType(type), p_lag_days = Math.Clamp(lagDays, -365, 365)
        });
    }

    public async Task SaveTemplateAsync(string name, string? description, Guid? boardId, Guid? teamId, int estimatedMinutes, string priority, Guid actorId)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Informe o nome do modelo.");
        if (name.Trim().Length > 120) throw new InvalidOperationException("O nome do modelo deve ter no máximo 120 caracteres.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        if (boardId.HasValue)
        {
            var board = await client.From<Board>().Where(x => x.Id == boardId.Value).Single()
                ?? throw new InvalidOperationException("Projeto não encontrado.");
            if (teamId.HasValue)
            {
                var owner = await client.From<Profile>().Where(x => x.Id == board.OwnerId).Single();
                if (owner?.TeamId != teamId) throw new InvalidOperationException("A equipe do modelo não corresponde à equipe proprietária do projeto.");
            }
        }
        await client.From<TaskTemplate>().Insert(new TaskTemplate
        {
            Name = name.Trim(), Description = description?.Trim(), BoardId = boardId, TeamId = teamId,
            Definition = new Dictionary<string, object?> { ["estimatedMinutes"] = Math.Clamp(estimatedMinutes, 0, 100000), ["priority"] = PlanningRules.NormalizePriority(priority) },
            IsActive = true, CreatedBy = actorId, CreatedAt = DateTime.UtcNow
        });
    }

    public async Task SaveRecurringRuleAsync(Guid boardId, string title, string? description, string cadence,
        int intervalCount, DateTime nextRunAt, string timeZone, string targetStatus, string priority,
        Guid? templateId, Guid? assignedTo, int estimatedMinutes, int dueAfterDays,
        DateTime? endsAt, int? maxOccurrences, Guid actorId)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new InvalidOperationException("Informe o título da recorrência.");
        if (boardId == Guid.Empty) throw new InvalidOperationException("Selecione um projeto.");
        if (string.IsNullOrWhiteSpace(targetStatus)) throw new InvalidOperationException("Selecione a etapa de destino.");
        timeZone = NormalizeTimeZone(timeZone);
        var utcNextRun = ToUtc(nextRunAt, timeZone);
        DateTime? utcEndsAt = endsAt.HasValue ? ToUtc(endsAt.Value, timeZone) : null;
        if (utcEndsAt.HasValue && utcEndsAt < utcNextRun)
            throw new InvalidOperationException("O término da recorrência não pode ser anterior à primeira execução.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var board = await client.From<Board>().Where(x => x.Id == boardId).Single()
            ?? throw new InvalidOperationException("Projeto não encontrado.");
        if (!board.Settings.Any(x => x.Id == targetStatus))
            throw new InvalidOperationException("A etapa selecionada não existe mais no projeto.");
        var owner = await client.From<Profile>().Where(x => x.Id == board.OwnerId).Single()
            ?? throw new InvalidOperationException("Equipe proprietária do projeto não encontrada.");
        if (templateId.HasValue)
        {
            var template = await client.From<TaskTemplate>().Where(x => x.Id == templateId.Value).Single()
                ?? throw new InvalidOperationException("Modelo não encontrado.");
            if (template.BoardId.HasValue && template.BoardId != boardId ||
                template.TeamId.HasValue && template.TeamId != owner.TeamId)
                throw new InvalidOperationException("O modelo selecionado não é aplicável a este projeto.");
        }
        if (assignedTo.HasValue)
        {
            var assignee = await client.From<Profile>().Where(x => x.Id == assignedTo.Value).Single()
                ?? throw new InvalidOperationException("Responsável não encontrado.");
            if (!assignee.IsActive || assignee.TeamId != owner.TeamId)
                throw new InvalidOperationException("O responsável deve ser uma pessoa ativa da equipe do projeto.");
        }
        await client.From<RecurringTaskRule>().Insert(new RecurringTaskRule
        {
            BoardId = boardId, TemplateId = templateId, Title = title.Trim(), Description = description?.Trim(),
            Cadence = PlanningRules.NormalizeCadence(cadence), IntervalCount = Math.Clamp(intervalCount, 1, 365),
            NextRunAt = utcNextRun, TimeZone = timeZone, TargetStatus = targetStatus,
            Priority = PlanningRules.NormalizePriority(priority), AssignedTo = assignedTo,
            EstimatedMinutes = Math.Clamp(estimatedMinutes, 0, 100000), DueAfterDays = Math.Clamp(dueAfterDays, 0, 365),
            EndsAt = utcEndsAt, MaxOccurrences = maxOccurrences.HasValue ? Math.Clamp(maxOccurrences.Value, 1, 10000) : null,
            IsActive = true, CreatedBy = actorId, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
    }

    public async Task DeleteHolidayAsync(Guid id) =>
        await (await _clientFactory.CreateForCurrentUserAsync()).From<CompanyHoliday>().Where(x => x.Id == id).Delete();

    public async Task CancelAbsenceAsync(Guid id)
    {
        if (id == Guid.Empty) throw new InvalidOperationException("Ausência inválida.");
        await (await _clientFactory.CreateForCurrentUserAsync()).From<UserAbsence>().Where(x => x.Id == id)
            .Set(x => x.Status, "cancelled").Update();
    }

    public async Task DeletePortfolioDependencyAsync(Guid id) =>
        await (await _clientFactory.CreateForCurrentUserAsync()).From<PortfolioDependency>().Where(x => x.Id == id).Delete();

    public async Task ToggleTemplateAsync(Guid id, bool active) =>
        await (await _clientFactory.CreateForCurrentUserAsync()).From<TaskTemplate>().Where(x => x.Id == id)
            .Set(x => x.IsActive, active).Update();

    public async Task ToggleRecurringAsync(Guid id, bool active)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var rule = await client.From<RecurringTaskRule>().Where(x => x.Id == id).Single()
            ?? throw new InvalidOperationException("Recorrência não encontrada.");
        if (active && ((rule.EndsAt.HasValue && rule.NextRunAt > rule.EndsAt) ||
            (rule.MaxOccurrences.HasValue && rule.OccurrencesCreated >= rule.MaxOccurrences)))
            throw new InvalidOperationException("A recorrência já atingiu seu limite. Edite o término antes de retomá-la.");
        await client.From<RecurringTaskRule>().Where(x => x.Id == id)
            .Set(x => x.IsActive, active).Set(x => x.UpdatedAt, DateTime.UtcNow).Update();
    }

    public async Task UpdateRecurringRuleAsync(Guid id, string title, string? description, string cadence,
        int intervalCount, DateTime nextRunAt, string timeZone, string targetStatus, string priority,
        Guid? assignedTo, int estimatedMinutes, int dueAfterDays, DateTime? endsAt, int? maxOccurrences)
    {
        if (id == Guid.Empty || string.IsNullOrWhiteSpace(title)) throw new InvalidOperationException("Informe os dados da recorrência.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var rule = await client.From<RecurringTaskRule>().Where(x => x.Id == id).Single()
            ?? throw new InvalidOperationException("Recorrência não encontrada.");
        var board = await client.From<Board>().Where(x => x.Id == rule.BoardId).Single()
            ?? throw new InvalidOperationException("Projeto não encontrado.");
        if (!board.Settings.Any(x => x.Id == targetStatus)) throw new InvalidOperationException("A etapa selecionada não existe no projeto.");
        timeZone = NormalizeTimeZone(timeZone);
        var utcNextRun = ToUtc(nextRunAt, timeZone);
        DateTime? utcEndsAt = endsAt.HasValue ? ToUtc(endsAt.Value, timeZone) : null;
        if (utcEndsAt.HasValue && utcEndsAt < utcNextRun) throw new InvalidOperationException("O término deve ser posterior à próxima execução.");
        if (maxOccurrences.HasValue && maxOccurrences <= rule.OccurrencesCreated)
            throw new InvalidOperationException($"O limite deve ser maior que as {rule.OccurrencesCreated} ocorrências já geradas.");
#pragma warning disable CS8603
        await client.From<RecurringTaskRule>().Where(x => x.Id == id)
            .Set(x => x.Title, title.Trim()).Set(x => x.Description!, description?.Trim())
            .Set(x => x.Cadence, PlanningRules.NormalizeCadence(cadence)).Set(x => x.IntervalCount, Math.Clamp(intervalCount, 1, 365))
            .Set(x => x.NextRunAt, utcNextRun).Set(x => x.TimeZone, timeZone).Set(x => x.TargetStatus, targetStatus)
            .Set(x => x.Priority, PlanningRules.NormalizePriority(priority)).Set(x => x.AssignedTo, assignedTo)
            .Set(x => x.EstimatedMinutes, Math.Clamp(estimatedMinutes, 0, 100000)).Set(x => x.DueAfterDays, Math.Clamp(dueAfterDays, 0, 365))
            .Set(x => x.EndsAt, utcEndsAt).Set(x => x.MaxOccurrences, maxOccurrences.HasValue ? Math.Clamp(maxOccurrences.Value, 1, 10000) : null)
            .Set(x => x.UpdatedAt, DateTime.UtcNow).Update();
#pragma warning restore CS8603
    }

    private static DateTime ToUtc(DateTime value, string timeZone)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(NormalizeTimeZone(timeZone));
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(value, DateTimeKind.Unspecified), zone);
    }

    private static string NormalizeTimeZone(string? value) => value is "America/Sao_Paulo" or "UTC" ? value : "America/Sao_Paulo";

    private static int CalculateDailyCapacity(Profile person, IReadOnlyCollection<WorkSchedule> schedules,
        IReadOnlyCollection<CompanyHoliday> holidays, IReadOnlyCollection<UserAbsence> absences, DateTime day)
    {
        var schedule = schedules.Where(x => x.UserId == person.Id && x.ValidFrom.Date <= day && (!x.ValidTo.HasValue || x.ValidTo.Value.Date >= day))
            .OrderByDescending(x => x.ValidFrom).FirstOrDefault()
            ?? schedules.Where(x => x.TeamId == person.TeamId && x.ValidFrom.Date <= day && (!x.ValidTo.HasValue || x.ValidTo.Value.Date >= day))
                .OrderByDescending(x => x.ValidFrom).FirstOrDefault();
        var workDays = (schedule?.WorkDays ?? "1,2,3,4,5").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(value => int.TryParse(value, out var day) ? day : 0).Where(day => day is >= 1 and <= 7).ToHashSet();
        if (workDays.Count == 0) workDays = new HashSet<int> { 1, 2, 3, 4, 5 };
        var dailyMinutes = (schedule?.WeeklyCapacityMinutes ?? 2400) / workDays.Count;
        var isoDay = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
        if (!workDays.Contains(isoDay)) return 0;
        if (holidays.Any(x => x.HolidayDate.Date == day && (!x.TeamId.HasValue || x.TeamId == person.TeamId))) return 0;
        if (absences.Any(x => x.UserId == person.Id && x.StartsOn.Date <= day && x.EndsOn.Date >= day)) return 0;
        return dailyMinutes;
    }

    private static bool IsDependencyConflict(PortfolioDependency dependency, IReadOnlyCollection<Board> boards)
    {
        var predecessor = boards.FirstOrDefault(x => x.Id == dependency.PredecessorBoardId);
        var successor = boards.FirstOrDefault(x => x.Id == dependency.SuccessorBoardId);
        if (predecessor == null || successor == null) return false;
        var required = PlanningRules.RequiredSuccessorDate(dependency.DependencyType,
            predecessor.PlannedStart, predecessor.PlannedEnd, dependency.LagDays);
        var successorDate = PlanningRules.NormalizeDependencyType(dependency.DependencyType) is "finish_to_finish" or "start_to_finish"
            ? successor.PlannedEnd : successor.PlannedStart;
        return required.HasValue && successorDate.HasValue && successorDate.Value.Date < required.Value.Date;
    }

    public async Task<List<WorkspaceSearchResult>> SearchAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2) return new List<WorkspaceSearchResult>();
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var response = await client.Rpc<List<WorkspaceSearchResult>>("search_workspace", new
        {
            search_query = query.Trim(), result_limit = 40
        });
        return response ?? new List<WorkspaceSearchResult>();
    }
}
