using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;
using static Postgrest.Constants;

namespace PulseBoardMigration.Services;

public partial class WorkManagementService
{
    private static async Task<MonthlyOccupation> MonthlyAsync(Supabase.Client client, DateTime month,
        List<Profile> people, List<PulseTask> tasks, List<WorkSchedule> schedules, List<CompanyHoliday> holidays,
        List<UserAbsence> absences, Guid? selectedId, int? week, Guid? boardId)
    {
        var last = month.AddMonths(1).AddDays(-1);
        var periods = new List<OccupationBucket>();
        for (var day = month; day <= last;)
        {
            var end = day.AddDays((7 - (int)day.DayOfWeek) % 7);
            if (end > last) end = last;
            periods.Add(new(day, end, 0, 0));
            day = end.AddDays(1);
        }
        var leaves = WorkRules.LeafTasksForEffort(tasks)
            .Where(t => PlanningRules.OverlapsPeriod(t.StartDate ?? t.DueDate, t.DueDate ?? t.StartDate, month, last))
            .ToLookup(t => t.AssignedTo);
        decimal Estimate(PulseTask task, DateTime start, DateTime end) =>
            PlanningRules.EstimatedMinutesInPeriod(task.EstimatedMinutes, task.StartDate, task.DueDate, start, end);
        OccupationBucket Bucket(Profile person, DateTime start, DateTime end) => new(start, end,
            leaves[person.Id].Sum(t => Estimate(t, start, end)),
            EffectiveCapacityForPeriod(person, schedules, holidays, absences, start, end));
        var rows = people.OrderBy(p => p.FullName).Select(p => new OccupationPerson(p,
            periods.Select(w => Bucket(p, w.Start, w.End)).ToList())).ToList();
        var selected = people.FirstOrDefault(p => p.Id == selectedId);
        List<OccupationBucket> chart = new();
        List<OccupationActivity> activities = new();
        if (selected == null) return new(month, periods, rows, null, null, chart, activities);
        var validWeek = week.HasValue && week.Value >= 0 && week.Value < periods.Count;
        var from = validWeek ? periods[week!.Value].Start : month;
        var to = validWeek ? periods[week!.Value].End : last;
        var logs = new List<TimeLog>();
        Guid? cursor = null;
        while (true)
        {
            var query = client.From<TimeLog>().Where(l => l.UserId == selected.Id)
                .Filter("log_date", Operator.GreaterThanOrEqual, from.ToString("yyyy-MM-dd"))
                .Filter("log_date", Operator.LessThanOrEqual, to.ToString("yyyy-MM-dd"))
                .Order("id", Ordering.Ascending).Limit(250);
            if (cursor.HasValue) query = query.Filter("id", Operator.GreaterThan, cursor.ToString()!);
            var page = (await query.Get()).Models;
            logs.AddRange(page);
            if (page.Count < 250) break;
            cursor = page[^1].Id;
        }
        // Include accessible archived activities with recorded time in the historical report.
        var byId = tasks.ToDictionary(t => t.Id);
        foreach (var ids in logs.Select(l => l.TaskId).Distinct().Where(id => !byId.ContainsKey(id)).ToArray().Chunk(100))
        {
            var query = client.From<PulseTask>().Filter("id", Operator.In, ids.Cast<object>().ToList());
            if (boardId.HasValue) query = query.Where(t => t.BoardId == boardId.Value);
            foreach (var t in (await query.Get()).Models) byId[t.Id] = t;
        }
        logs.RemoveAll(l => !byId.ContainsKey(l.TaskId));
        var intervals = validWeek ? Enumerable.Range(0, (to - from).Days + 1)
            .Select(i => Bucket(selected, from.AddDays(i), from.AddDays(i))) : rows.Single(r => r.Person.Id == selected.Id).Weeks;
        chart = intervals.Select(w => w with { Logged = logs.Where(l => l.LogDate.Date >= w.Start && l.LogDate.Date <= w.End).Sum(l => l.Minutes) }).ToList();
        var logged = logs.ToLookup(l => l.TaskId);
        var planned = leaves[selected.Id].Where(t => PlanningRules.OverlapsPeriod(t.StartDate ?? t.DueDate, t.DueDate ?? t.StartDate, from, to)).ToDictionary(t => t.Id);
        activities = planned.Keys.Union(logged.Select(g => g.Key)).Select(id => new OccupationActivity(byId[id],
            planned.ContainsKey(id) ? Estimate(byId[id], from, to) : 0, logged[id].Sum(l => l.Minutes))).OrderBy(a => a.Task.Title).ToList();
        return new(month, periods, rows, selected, validWeek ? week : null, chart, activities);
    }
}
