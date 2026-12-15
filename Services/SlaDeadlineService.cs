using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;

namespace PulseBoardMigration.Services;

public static class SlaDeadlineService
{
    public static async Task<DateTimeOffset?> CalculateAsync(Supabase.Client client, PulseTask task, int? minutes)
    {
        if (minutes is < 0 or > 6000000) throw new InvalidOperationException("SLA inválido.");
        if (minutes == task.SlaMinutes) return task.SlaDueAt.HasValue
            ? new DateTimeOffset(task.SlaDueAt.Value.ToUniversalTime()) : null;
        if (!minutes.HasValue || minutes == 0) return null;
        var board = await client.From<Board>().Where(x => x.Id == task.BoardId).Single()
            ?? throw new InvalidOperationException("Quadro não encontrado.");
        var owner = await client.From<Profile>().Where(x => x.Id == board.OwnerId).Single();
        var holidayDates = new HashSet<DateOnly>();
        Guid? last = null;
        const int size = 250;
        while (true)
        {
            var query = client.From<CompanyHoliday>().Order("id", Postgrest.Constants.Ordering.Ascending).Limit(size);
            if (last.HasValue) query = query.Filter("id", Postgrest.Constants.Operator.GreaterThan, last.Value.ToString());
            var page = (await query.Get()).Models;
            foreach (var holiday in page.Where(x => x.TeamId == null || x.TeamId == owner?.TeamId))
                holidayDates.Add(DateOnly.FromDateTime(holiday.HolidayDate));
            if (page.Count < size) break;
            last = page[^1].Id;
        }
        return SlaRules.BusinessDue(DateTimeOffset.UtcNow, minutes.Value, holidayDates);
    }
}
