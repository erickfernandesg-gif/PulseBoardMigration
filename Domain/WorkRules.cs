using PulseBoardMigration.Models;

namespace PulseBoardMigration.Domain;

public static class WorkRules
{
    public static int EffectiveWeeklyCapacity(int weeklyMinutes, int unavailableWorkDays, int workDays = 5)
    {
        if (workDays <= 0) return 0;
        var capacity = Math.Clamp(weeklyMinutes, 0, 10080);
        var unavailable = Math.Clamp(unavailableWorkDays, 0, workDays);
        return Math.Max(0, capacity - unavailable * capacity / workDays);
    }

    public static decimal UtilizationPercent(int allocatedMinutes, int effectiveCapacityMinutes) =>
        effectiveCapacityMinutes <= 0 ? 0 : Math.Max(0, allocatedMinutes) * 100m / effectiveCapacityMinutes;

    public static decimal EstimateAccuracyPercent(int estimatedMinutes, int actualMinutes) =>
        estimatedMinutes <= 0 ? 0 : Math.Min(200m, Math.Max(0, actualMinutes) * 100m / estimatedMinutes);

    // Once a demand is broken into subtasks, its own estimate is a container total.
    // Planning must use the leaf tasks only, otherwise parent + child estimates are counted twice.
    public static IReadOnlyList<PulseTask> LeafTasksForEffort(IEnumerable<PulseTask> tasks)
    {
        var list = tasks.ToList();
        var parentIds = list.Where(task => task.ParentTaskId.HasValue)
            .Select(task => task.ParentTaskId!.Value)
            .ToHashSet();
        return list.Where(task => !parentIds.Contains(task.Id)).ToList();
    }

    public static decimal BillableAmount(int minutes, decimal hourlyRate) =>
        Math.Max(0, minutes) * Math.Max(0, hourlyRate) / 60m;

    public static bool CanMutateBilledTimeLog(string billingStatus) =>
        string.Equals(billingStatus, "unbilled", StringComparison.OrdinalIgnoreCase);
}

public static class BillingRules
{
    public static bool IsAutomaticBillingContract(string? contractType) =>
        string.Equals(contractType, "hourly", StringComparison.OrdinalIgnoreCase);

    public static bool CanTransitionInvoice(string? currentStatus, string? nextStatus) =>
        (currentStatus, nextStatus) switch
        {
            ("draft", "issued") or ("draft", "cancelled") or ("issued", "paid") => true,
            _ => false
        };

    public static bool CanReviewTimeLog(TimeLog log) =>
        log is { ApprovalStatus: "pending", BillingStatus: "unbilled" };

    public static bool IsBillableAndRated(TimeLog? log) =>
        log is { IsBillable: true, BillingStatus: "unbilled", BillingRateSnapshot: > 0 };
}

public static class PlanningRules
{
    private static readonly HashSet<string> Priorities = new(StringComparer.OrdinalIgnoreCase)
        { "low", "medium", "high", "critical" };
    private static readonly HashSet<string> Cadences = new(StringComparer.OrdinalIgnoreCase)
        { "daily", "weekly", "monthly" };
    private static readonly HashSet<string> DependencyTypes = new(StringComparer.OrdinalIgnoreCase)
        { "finish_to_start", "start_to_start", "finish_to_finish", "start_to_finish" };

    public static string NormalizePriority(string? value) =>
        value != null && Priorities.Contains(value) ? value.ToLowerInvariant() : "medium";

    public static string NormalizeCadence(string? value) =>
        value != null && Cadences.Contains(value) ? value.ToLowerInvariant() : "weekly";

    public static string NormalizeDependencyType(string? value) =>
        value != null && DependencyTypes.Contains(value) ? value.ToLowerInvariant() : "finish_to_start";

    public static bool WouldCreatePortfolioCycle(
        Guid predecessor,
        Guid successor,
        IEnumerable<(Guid Predecessor, Guid Successor)> dependencies)
    {
        if (predecessor == successor) return true;
        var outgoing = dependencies
            .GroupBy(x => x.Predecessor)
            .ToDictionary(group => group.Key, group => group.Select(x => x.Successor).Distinct().ToList());
        var pending = new Stack<Guid>();
        var visited = new HashSet<Guid>();
        pending.Push(successor);
        while (pending.TryPop(out var current))
        {
            if (current == predecessor) return true;
            if (!visited.Add(current) || !outgoing.TryGetValue(current, out var next)) continue;
            foreach (var candidate in next) pending.Push(candidate);
        }
        return false;
    }

    public static DateTime? RequiredSuccessorDate(
        string dependencyType,
        DateTime? predecessorStart,
        DateTime? predecessorEnd,
        int lagDays)
    {
        var anchor = NormalizeDependencyType(dependencyType) switch
        {
            "start_to_start" or "start_to_finish" => predecessorStart,
            _ => predecessorEnd
        };
        return anchor?.Date.AddDays(Math.Clamp(lagDays, -365, 365));
    }

    public static bool HasCompleteSchedule(DateTime? start, DateTime? end) =>
        start.HasValue && end.HasValue;

    // Items without either date are planning gaps, not work proven to belong to
    // an arbitrary reporting period. They are tracked separately by capacity.
    public static bool OverlapsPeriod(DateTime? start, DateTime? end, DateTime periodStart, DateTime periodEnd)
    {
        if (!start.HasValue && !end.HasValue) return false;
        var effectiveStart = (start ?? DateTime.MinValue).Date;
        var effectiveEnd = (end ?? DateTime.MaxValue).Date;
        if (effectiveEnd < effectiveStart) effectiveEnd = effectiveStart;
        return effectiveStart <= periodEnd.Date && effectiveEnd >= periodStart.Date;
    }

    public static decimal EstimatedMinutesInPeriod(int estimatedMinutes, DateTime? start, DateTime? end,
        DateTime periodStart, DateTime periodEnd)
    {
        if (estimatedMinutes <= 0 || !start.HasValue && !end.HasValue) return 0;
        var taskStart = (start ?? end)!.Value.Date;
        var taskEnd = (end ?? start)!.Value.Date;
        if (taskEnd < taskStart) taskEnd = taskStart;
        var overlapStart = taskStart < periodStart.Date ? periodStart.Date : taskStart;
        var overlapEnd = taskEnd > periodEnd.Date ? periodEnd.Date : taskEnd;
        if (overlapEnd < overlapStart) return 0;
        var taskDays = (taskEnd - taskStart).Days + 1;
        var overlapDays = (overlapEnd - overlapStart).Days + 1;
        return estimatedMinutes * (decimal)overlapDays / taskDays;
    }
}

public static class CriticalPathRules
{
    public static HashSet<Guid> Calculate(
        IEnumerable<(Guid Id, int Duration)> tasks,
        IEnumerable<(Guid TaskId, Guid DependsOnId)> dependencies)
    {
        var durations = tasks.ToDictionary(x => x.Id, x => Math.Max(1, x.Duration));
        var predecessors = dependencies
            .Where(x => durations.ContainsKey(x.TaskId) && durations.ContainsKey(x.DependsOnId))
            .GroupBy(x => x.TaskId)
            .ToDictionary(x => x.Key, x => x.Select(y => y.DependsOnId).Distinct().ToList());
        var memo = new Dictionary<Guid, (long Total, Guid? Previous)>();
        var visiting = new HashSet<Guid>();

        (long Total, Guid? Previous) Visit(Guid id)
        {
            if (memo.TryGetValue(id, out var cached)) return cached;
            if (!visiting.Add(id)) return (durations[id], null);
            long best = 0;
            Guid? previous = null;
            if (predecessors.TryGetValue(id, out var list))
                foreach (var predecessor in list)
                {
                    var candidate = Visit(predecessor).Total;
                    if (candidate > best) { best = candidate; previous = predecessor; }
                }
            visiting.Remove(id);
            return memo[id] = (best + durations[id], previous);
        }

        foreach (var id in durations.Keys) Visit(id);
        var current = memo.OrderByDescending(x => x.Value.Total).Select(x => (Guid?)x.Key).FirstOrDefault();
        var result = new HashSet<Guid>();
        while (current.HasValue && result.Add(current.Value)) current = memo[current.Value].Previous;
        return result;
    }
}
