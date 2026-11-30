using PulseBoardMigration.Models;
using PulseBoardMigration.Domain;

#pragma warning disable CS8603 // Postgrest Set<T?> expression trees report nullable false positives.

namespace PulseBoardMigration.Services;

public class WorkManagementService
{
    private readonly SupabaseClientFactory _clientFactory;

    public WorkManagementService(SupabaseClientFactory clientFactory)
    {
        _clientFactory = clientFactory;
    }

    public async Task<MyWorkViewModel> GetMyWorkAsync(Guid userId)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var tasks = await client.From<PulseTask>().Get();
        var boards = await client.From<Board>().Get();
        var profiles = await client.From<Profile>().Get();
        var assignments = await client.From<TaskAssignment>().Get();
        var followers = await client.From<TaskFollower>().Where(x => x.UserId == userId).Get();

        return new MyWorkViewModel
        {
            CurrentUserId = userId,
            Tasks = tasks.Models.Where(x => x.ArchivedAt == null).OrderBy(x => x.DueDate ?? DateTime.MaxValue).ToList(),
            Boards = boards.Models.ToList(),
            Profiles = profiles.Models.ToList(),
            Assignments = assignments.Models.OrderByDescending(x => x.CreatedAt).ToList(),
            Followers = followers.Models.ToList()
        };
    }

    public async Task<List<UserNotification>> GetNotificationsAsync(Guid userId, int take = 40)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var preference = await GetNotificationPreferenceAsync(userId);
        if (!preference.InApp) return new List<UserNotification>();
        await client.Rpc("ensure_due_notifications", new { });
        var response = await client.From<UserNotification>()
            .Where(x => x.RecipientId == userId)
            .Get();
        return response.Models
            .Where(x => x.ArchivedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Take(Math.Clamp(take, 1, 100))
            .ToList();
    }

    public async Task MarkNotificationsReadAsync(Guid userId, Guid? notificationId = null)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var unread = await client.From<UserNotification>()
            .Where(x => x.RecipientId == userId)
            .Get();
        foreach (var item in unread.Models.Where(x => x.ReadAt == null && (!notificationId.HasValue || x.Id == notificationId)))
        {
            await client.From<UserNotification>()
                .Where(x => x.Id == item.Id)
                .Set(x => x.ReadAt, DateTime.UtcNow)
                .Update();
        }
    }

    public async Task<NotificationPreference> GetNotificationPreferenceAsync(Guid userId)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        return await client.From<NotificationPreference>().Where(x => x.UserId == userId).Single()
            ?? new NotificationPreference { UserId = userId, UpdatedAt = DateTime.UtcNow };
    }

    public async Task SaveNotificationPreferenceAsync(NotificationPreference preference)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var existing = await client.From<NotificationPreference>().Where(x => x.UserId == preference.UserId).Single();
        preference.DigestHour = (short)Math.Clamp((int)preference.DigestHour, 0, 23);
        preference.UpdatedAt = DateTime.UtcNow;
        if (existing == null) { await client.From<NotificationPreference>().Insert(preference); return; }
        await client.From<NotificationPreference>().Where(x => x.UserId == preference.UserId)
            .Set(x => x.InApp, preference.InApp).Set(x => x.EmailDigest, preference.EmailDigest)
            .Set(x => x.DueReminders, preference.DueReminders).Set(x => x.BudgetAlerts, preference.BudgetAlerts)
            .Set(x => x.MentionAlerts, preference.MentionAlerts).Set(x => x.DigestHour, preference.DigestHour)
            .Set(x => x.UpdatedAt, DateTime.UtcNow).Update();
    }

    public async Task HandoffAsync(
        Guid taskId,
        Guid toUserId,
        string stage,
        DateTime? dueDate,
        int estimatedMinutes,
        string? notes,
        string? acceptanceCriteria,
        bool requiresAcceptance,
        Guid? acceptanceBy)
    {
        if (taskId == Guid.Empty || toUserId == Guid.Empty || string.IsNullOrWhiteSpace(stage))
        {
            throw new InvalidOperationException("Informe a etapa e o novo executor.");
        }

        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.Rpc("handoff_task", new
        {
            p_task_id = taskId,
            p_to_user_id = toUserId,
            p_stage = stage.Trim(),
            p_due_date = dueDate,
            p_estimated_minutes = Math.Max(0, estimatedMinutes),
            p_notes = notes?.Trim(),
            p_acceptance_criteria = acceptanceCriteria?.Trim(),
            p_requires_acceptance = requiresAcceptance,
            p_acceptance_by = requiresAcceptance ? acceptanceBy : null
        });
    }

    public async Task RespondAssignmentAsync(Guid assignmentId, string action, string? note)
    {
        if (action is not ("accept" or "reject" or "complete"))
        {
            throw new InvalidOperationException("Ação inválida.");
        }
        if (action == "reject" && string.IsNullOrWhiteSpace(note))
        {
            throw new InvalidOperationException("Informe o motivo da recusa.");
        }

        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.Rpc("respond_task_assignment", new
        {
            p_assignment_id = assignmentId,
            p_action = action,
            p_note = note?.Trim()
        });
    }

    public async Task ReturnWithQuestionAsync(Guid taskId, Guid toUserId, string question)
    {
        if (taskId == Guid.Empty || toUserId == Guid.Empty || string.IsNullOrWhiteSpace(question))
            throw new InvalidOperationException("Informe a pessoa e descreva a dúvida.");
        if (question.Trim().Length > 5000)
            throw new InvalidOperationException("A dúvida deve ter no máximo 5.000 caracteres.");

        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.Rpc("return_task_with_question", new
        {
            p_task_id = taskId,
            p_to_user_id = toUserId,
            p_question = question.Trim()
        });
    }

    public async Task ReviewTaskAsync(Guid taskId, string action, string? note)
    {
        if (action is not ("approve" or "changes"))
        {
            throw new InvalidOperationException("Ação de revisão inválida.");
        }
        if (action == "changes" && string.IsNullOrWhiteSpace(note))
        {
            throw new InvalidOperationException("Descreva os ajustes solicitados.");
        }

        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.Rpc("review_task", new
        {
            p_task_id = taskId,
            p_action = action,
            p_note = note?.Trim()
        });
    }

    public async Task<ManagementViewModel?> GetManagementAsync(Guid userId, string? period,
        Guid? teamId, Guid? boardId, string? focus)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var current = await client.From<Profile>().Where(x => x.Id == userId).Single();
        if (current is not { IsActive: true, Role: "manager" or "admin" }) return null;

        var isAdmin = current.Role == "admin";
        var profiles = (await client.From<Profile>().Get()).Models;
        var teams = (await client.From<Team>().Get()).Models
            .Where(team => isAdmin || team.Id == current.TeamId)
            .OrderBy(team => team.Name).ToList();
        var boards = (await client.From<Board>().Get()).Models.OrderBy(board => board.Name).ToList();
        var schedules = (await client.From<WorkSchedule>().Get()).Models;
        var holidays = (await client.From<CompanyHoliday>().Get()).Models;
        var absences = (await client.From<UserAbsence>().Get()).Models;

        teamId = isAdmin && teams.Any(team => team.Id == teamId) ? teamId : null;
        boardId = boards.Any(board => board.Id == boardId) ? boardId : null;
        var people = profiles.Where(person => CanManageProfile(current, person) &&
            (!teamId.HasValue || person.TeamId == teamId)).ToList();
        var personIds = people.Select(person => person.Id).ToHashSet();
        var inactiveIds = profiles.Where(person => !person.IsActive &&
            (isAdmin ? !teamId.HasValue || person.TeamId == teamId :
                current.TeamId.HasValue && person.TeamId == current.TeamId))
            .Select(person => person.Id).ToHashSet();
        var projectTasks = await ReadManagementTasksAsync(client, boardId);
        var visibleTasks = projectTasks
            .Where(task => task.AssignedTo is Guid id
                ? personIds.Contains(id) || inactiveIds.Contains(id)
                : !teamId.HasValue).ToList();

        var today = DateTime.UtcNow.Date;
        period = period is "previous" or "next" ? period : "current";
        var offset = period == "previous" ? -7 : period == "next" ? 7 : 0;
        var from = today.AddDays(offset - ((int)today.DayOfWeek + 6) % 7);
        var to = from.AddDays(6);
        var open = visibleTasks.Where(task => task.Status != "done").ToList();
        var scheduled = open.Where(task => PlanningRules.OverlapsPeriod(
            task.StartDate ?? task.DueDate, task.DueDate ?? task.StartDate, from, to));
        var effort = WorkRules.LeafTasksForEffort(projectTasks).Where(task => task.Status != "done")
            .ToLookup(task => task.AssignedTo);
        var periodWork = scheduled;
        if (period == "current")
        {
            periodWork = periodWork.UnionBy(open.Where(task => task.IsBlocked || task.DueDate < today), task => task.Id);
        }
        var owned = periodWork.ToLookup(task => task.AssignedTo);
        var risks = owned.SelectMany(group => group).Where(task => task.IsBlocked || task.DueDate < today)
            .OrderBy(task => task.DueDate ?? DateTime.MaxValue).ThenBy(task => task.Title).ToList();
        var risksByPerson = risks.ToLookup(task => task.AssignedTo);
        var deliveriesWithDueDate = visibleTasks.Where(task => task.Status == "done" &&
            task.DueDate.HasValue && task.CompletedAt >= from && task.CompletedAt < to.AddDays(1)).ToList();
        var onTime = deliveriesWithDueDate.Where(task => task.CompletedAt!.Value.Date <= task.DueDate!.Value.Date)
            .OrderByDescending(task => task.CompletedAt).ToList();
        focus = focus is "overloaded" or "overdue" or "blocked" or "on-time" ? focus : null;

        return new ManagementViewModel
        {
            IsAdmin = isAdmin,
            Profiles = profiles,
            Teams = teams,
            Boards = boards,
            TeamId = teamId,
            BoardId = boardId,
            Period = period,
            Focus = focus,
            PeriodStart = from,
            PeriodEnd = to,
            Today = today,
            OverdueCount = risks.Count(task => task.DueDate < today),
            BlockedCount = risks.Count(task => task.IsBlocked),
            OnTimeCount = onTime.Count,
            DeliveriesWithDueDate = deliveriesWithDueDate.Count,
            AttentionTasks = focus switch
            {
                "overdue" => risks.Where(task => task.DueDate < today).ToList(),
                "blocked" => risks.Where(task => task.IsBlocked).ToList(),
                "on-time" => onTime,
                _ => risks.Take(8).ToList()
            },
            Workloads = people.Select(person => new ManagementPersonWorkload
            {
                UserId = person.Id,
                Name = string.IsNullOrWhiteSpace(person.FullName) ? person.Email : person.FullName,
                EffectiveCapacityMinutes = EffectiveCapacityForPeriod(person, schedules, holidays, absences, from, to),
                HasConfiguredCapacity = CurrentScheduleFor(person, schedules, from) != null,
                PlannedMinutes = (int)Math.Round(effort[person.Id].Sum(task => PlanningRules.EstimatedMinutesInPeriod(
                    task.EstimatedMinutes, task.StartDate, task.DueDate, from, to)), MidpointRounding.AwayFromZero),
                OpenTasks = owned[person.Id].Count(),
                OverdueTasks = risksByPerson[person.Id].Count(task => task.DueDate < today),
                BlockedTasks = risksByPerson[person.Id].Count(task => task.IsBlocked)
            }).OrderByDescending(person => person.IsOverloaded)
              .ThenByDescending(person => person.UtilizationPercent)
              .ThenBy(person => person.Name).ToList()
        };
    }

    public async Task<ManagementPersonViewModel?> GetManagementPersonAsync(Guid actorId, Guid personId)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var actor = (await client.From<Profile>().Where(profile => profile.Id == actorId).Get()).Models.FirstOrDefault();
        var person = (await client.From<Profile>().Where(profile => profile.Id == personId).Get()).Models.FirstOrDefault();
        if (actor == null || person == null || !CanManageProfile(actor, person)) return null;

        var today = DateTime.UtcNow.Date;
        var schedules = (await client.From<WorkSchedule>().Get()).Models;
        var schedule = CurrentScheduleFor(person, schedules, today);
        return new ManagementPersonViewModel
        {
            Person = person,
            Today = today,
            Boards = (await client.From<Board>().Get()).Models,
            Tasks = await ReadManagementTasksAsync(client, personId: personId),
            WeeklyCapacityMinutes = schedule?.WeeklyCapacityMinutes ?? 2400,
            HasPersonalCapacity = schedule?.UserId == personId
        };
    }

    private static bool CanManageProfile(Profile actor, Profile person) =>
        actor.IsActive && person.IsActive && (actor.Role == "admin" ||
            actor.Role == "manager" && actor.TeamId.HasValue && actor.TeamId == person.TeamId);

    private static async Task<List<PulseTask>> ReadManagementTasksAsync(
        Supabase.Client client, Guid? boardId = null, Guid? personId = null)
    {
        const int pageSize = 250;
        var tasks = new List<PulseTask>();
        Guid? lastId = null;
        while (true)
        {
            var query = client.From<PulseTask>()
                .Filter("archived_at", Postgrest.Constants.Operator.Is, "null")
                .Order("id", Postgrest.Constants.Ordering.Ascending)
                .Limit(pageSize);
            if (boardId.HasValue) query = query.Where(task => task.BoardId == boardId.Value);
            if (personId.HasValue) query = query.Where(task => task.AssignedTo == personId.Value);
            if (lastId.HasValue) query = query.Filter("id", Postgrest.Constants.Operator.GreaterThan, lastId.Value.ToString());
            var page = (await query.Get()).Models;
            if (page.Count == 0) return tasks;
            tasks.AddRange(page);
            if (page.Count < pageSize) return tasks;
            lastId = page[^1].Id;
        }
    }

    public async Task SaveWorkScheduleAsync(Guid actorId, Guid userId, int weeklyCapacityMinutes)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var profiles = await client.From<Profile>().Get();
        var actor = profiles.Models.FirstOrDefault(x => x.Id == actorId);
        var target = profiles.Models.FirstOrDefault(x => x.Id == userId);
        if (actor == null || target == null || !CanManageProfile(actor, target))
            throw new InvalidOperationException("Você só pode alterar a capacidade de pessoas ativas da sua equipe.");
        var today = DateTime.UtcNow.Date;
        var response = await client.From<WorkSchedule>()
            .Where(x => x.UserId == userId)
            .Get();
        var current = response.Models.Where(x => x.ValidFrom.Date <= today && (!x.ValidTo.HasValue || x.ValidTo.Value.Date >= today))
            .OrderByDescending(x => x.ValidFrom).FirstOrDefault();
        if (current == null)
        {
            var nextSchedule = response.Models.Where(x => x.ValidFrom.Date > today)
                .OrderBy(x => x.ValidFrom).FirstOrDefault();
            await client.From<WorkSchedule>().Insert(new WorkSchedule
            {
                UserId = userId,
                WeeklyCapacityMinutes = Math.Clamp(weeklyCapacityMinutes, 0, 10080),
                ValidFrom = today,
                ValidTo = nextSchedule?.ValidFrom.Date.AddDays(-1),
                CreatedAt = DateTime.UtcNow
            });
            return;
        }

        await client.From<WorkSchedule>()
            .Where(x => x.Id == current.Id)
            .Set(x => x.WeeklyCapacityMinutes, Math.Clamp(weeklyCapacityMinutes, 0, 10080))
            .Update();
    }

    private static WorkSchedule? CurrentScheduleFor(Profile person, IReadOnlyCollection<WorkSchedule> schedules, DateTime day) =>
        schedules.Where(x => x.UserId == person.Id && x.ValidFrom.Date <= day && (!x.ValidTo.HasValue || x.ValidTo.Value.Date >= day))
            .OrderByDescending(x => x.ValidFrom).FirstOrDefault()
        ?? schedules.Where(x => x.UserId == null && person.TeamId.HasValue && x.TeamId == person.TeamId &&
            x.ValidFrom.Date <= day && (!x.ValidTo.HasValue || x.ValidTo.Value.Date >= day))
            .OrderByDescending(x => x.ValidFrom).FirstOrDefault();

    private static int EffectiveCapacityForPeriod(Profile person, IReadOnlyCollection<WorkSchedule> schedules,
        IReadOnlyCollection<CompanyHoliday> holidays, IReadOnlyCollection<UserAbsence> absences, DateTime from, DateTime to)
    {
        var total = 0;
        for (var day = from; day <= to; day = day.AddDays(1))
        {
            var schedule = CurrentScheduleFor(person, schedules, day);
            var workDays = (schedule?.WorkDays ?? "1,2,3,4,5").Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => int.TryParse(value, out var parsed) ? parsed : 0)
                .Where(value => value is >= 1 and <= 7).ToHashSet();
            if (workDays.Count == 0) workDays = new HashSet<int> { 1, 2, 3, 4, 5 };
            var isoDay = day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;
            if (!workDays.Contains(isoDay) ||
                holidays.Any(x => x.HolidayDate.Date == day && (!x.TeamId.HasValue || x.TeamId == person.TeamId)) ||
                absences.Any(x => x.UserId == person.Id && x.Status == "approved" && x.StartsOn.Date <= day && x.EndsOn.Date >= day))
                continue;
            total += (schedule?.WeeklyCapacityMinutes ?? 2400) / workDays.Count;
        }
        return total;
    }

    public async Task<CompanyScheduleViewModel> GetCompanyScheduleAsync(DateTime? from, DateTime? to)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var rangeStart = (from ?? DateTime.UtcNow.Date.AddDays(-7)).Date;
        var rangeEnd = (to ?? rangeStart.AddDays(90)).Date;
        if (rangeEnd <= rangeStart) rangeEnd = rangeStart.AddDays(30);
        var tasks = await client.From<PulseTask>().Get();
        var boards = await client.From<Board>().Get();
        var profiles = await client.From<Profile>().Get();
        var portfolioDependencies = await client.From<PortfolioDependency>().Get();
        var dependencies = await client.From<TaskDependency>().Get();
        var criticalIds = boards.Models.SelectMany(board =>
        {
            var projectTasks = tasks.Models.Where(x => x.BoardId == board.Id && x.ArchivedAt == null).ToList();
            var projectIds = projectTasks.Select(x => x.Id).ToHashSet();
            return CriticalPathRules.Calculate(
                projectTasks.Select(x => (x.Id, x.EstimatedMinutes)),
                dependencies.Models.Where(x => projectIds.Contains(x.TaskId) && projectIds.Contains(x.DependsOnTaskId))
                    .Select(x => (x.TaskId, x.DependsOnTaskId)));
        }).ToHashSet();

        var rows = tasks.Models.Where(x => x.ArchivedAt == null)
            .Where(x => x.StartDate.HasValue || x.DueDate.HasValue)
            .Select(task =>
            {
                var start = (task.StartDate ?? task.DueDate ?? rangeStart).Date;
                var end = (task.DueDate ?? task.StartDate ?? start).Date;
                if (end < start) end = start;
                return new ScheduleRow
                {
                    TaskId = task.Id,
                    BoardId = task.BoardId,
                    AssignedToId = task.AssignedTo,
                    TaskTitle = task.Title,
                    BoardName = boards.Models.FirstOrDefault(x => x.Id == task.BoardId)?.Name ?? "Projeto",
                    PersonName = profiles.Models.FirstOrDefault(x => x.Id == task.AssignedTo)?.FullName,
                    Status = task.Status,
                    Start = start,
                    End = end,
                    IsOverdue = task.Status != "done" && end < DateTime.UtcNow.Date,
                    IsBlocked = task.IsBlocked,
                    IsCritical = criticalIds.Contains(task.Id)
                };
            })
            .Where(x => x.End >= rangeStart && x.Start <= rangeEnd)
            .OrderBy(x => x.Start)
            .ToList();

        return new CompanyScheduleViewModel
        {
            From = rangeStart,
            To = rangeEnd,
            Rows = rows,
            Boards = boards.Models.ToList(),
            PortfolioDependencies = portfolioDependencies.Models.ToList()
        };
    }

    public async Task AddDependencyAsync(Guid taskId, Guid dependsOnTaskId)
    {
        if (taskId == Guid.Empty || dependsOnTaskId == Guid.Empty || taskId == dependsOnTaskId)
            throw new InvalidOperationException("Dependência inválida.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var tasks = await client.From<PulseTask>().Get();
        var task = tasks.Models.FirstOrDefault(x => x.Id == taskId && x.ArchivedAt == null);
        var dependency = tasks.Models.FirstOrDefault(x => x.Id == dependsOnTaskId && x.ArchivedAt == null);
        if (task == null || dependency == null)
            throw new InvalidOperationException("As tarefas precisam existir e estar ativas.");
        if (task.BoardId != dependency.BoardId)
            throw new InvalidOperationException("Use Operações do projeto para criar dependências entre projetos diferentes.");
        await client.From<TaskDependency>().Insert(new TaskDependency
        {
            TaskId = taskId,
            DependsOnTaskId = dependsOnTaskId,
            DependencyType = "finish_to_start",
            CreatedAt = DateTime.UtcNow
        });
    }

    public async Task DeleteDependencyAsync(Guid dependencyId)
    {
        if (dependencyId == Guid.Empty) throw new InvalidOperationException("Dependência inválida.");
        var client = await _clientFactory.CreateForCurrentUserAsync();
        await client.From<TaskDependency>().Where(x => x.Id == dependencyId).Delete();
    }
}
#pragma warning restore CS8603
