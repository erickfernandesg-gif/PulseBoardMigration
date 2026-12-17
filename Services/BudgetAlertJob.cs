using System.Globalization;
using System.Text.Json;
using PulseBoardMigration.Domain;

namespace PulseBoardMigration.Services;

public sealed class BudgetAlertJob : IScheduledOperation
{
    private const int PageSize = 200;
    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web);
    private readonly SupabaseClientFactory _factory;

    public BudgetAlertJob(SupabaseClientFactory factory) => _factory = factory;
    public TimeSpan Interval => TimeSpan.FromMinutes(10);

    public async Task<int> RunAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var client = _factory.CreateServiceClient();
        Guid? after = null;
        var applied = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var response = await client.Rpc("read_budget_alert_candidates", new { p_after = after, p_limit = PageSize });
            var boards = JsonSerializer.Deserialize<BudgetAlertRow[]>(response.Content!, ResponseJson)!;
            var plans = new List<object>();
            foreach (var board in boards)
            {
                after = board.BoardId;
                var plan = BudgetAlertRules.Plan(new(board.BoardId, board.Name, board.OwnerId, board.Budget,
                    decimal.Parse(board.Spent, CultureInfo.InvariantCulture), board.WarningPercent,
                    board.OwnerActive, board.InApp, board.BudgetAlerts));
                if (plan is null) continue;

                plans.Add(new
                {
                    board_id = plan.BoardId, recipient_id = plan.RecipientId, expected_name = board.Name,
                    expected_budget = board.Budget, expected_spent = board.Spent,
                    expected_warning = board.WarningPercent, message = plan.Message, deduplication_key = plan.DeduplicationKey
                });
            }

            if (plans.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var written = await client.Rpc("apply_budget_alert_plans", new { p_plans = plans });
                applied += JsonSerializer.Deserialize<int>(written.Content!);
            }

            if (boards.Length < PageSize) return applied;
        }
    }

    private sealed record BudgetAlertRow(Guid BoardId, string Name, Guid OwnerId, decimal Budget,
        string Spent, int WarningPercent, bool OwnerActive, bool InApp, bool BudgetAlerts);
}
