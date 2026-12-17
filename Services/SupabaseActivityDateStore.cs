using Postgrest;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;

namespace PulseBoardMigration.Services;

public interface IActivityDateStore
{
    Task<long?> SaveAsync(Guid taskId, long expectedVersion, ActivityDateField field, DateTimeOffset? date);
}

public sealed class SupabaseActivityDateStore : IActivityDateStore
{
    private readonly SupabaseClientFactory _clientFactory;

    public SupabaseActivityDateStore(SupabaseClientFactory clientFactory) =>
        _clientFactory = clientFactory;

    public async Task<long?> SaveAsync(Guid taskId, long expectedVersion, ActivityDateField field, DateTimeOffset? date)
    {
        var client = await _clientFactory.CreateForCurrentUserAsync();
        var task = client.From<PulseTask>()
            .Where(row => row.Id == taskId)
            .Where(row => row.RowVersion == expectedVersion)
            .Filter("archived_at", Constants.Operator.Is, "null")
            .Select("row_version");

        // PostgREST Set accepts nullable columns, despite its expression annotation.
#pragma warning disable CS8603
        switch (field)
        {
            case ActivityDateField.Start:
                task.Set(row => row.StartDate, date?.UtcDateTime);
                break;
            case ActivityDateField.End:
                task.Set(row => row.DueDate, date?.UtcDateTime);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field));
        }
#pragma warning restore CS8603

        var response = await task.Update(new QueryOptions { Returning = QueryOptions.ReturnType.Representation });
        return response.Models.SingleOrDefault()?.RowVersion;
    }
}
