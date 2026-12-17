using System.Globalization;

namespace PulseBoardMigration.Domain;

public sealed record BudgetAlertInput(Guid BoardId, string Name, Guid OwnerId, decimal Budget,
    decimal Spent, int WarningPercent, bool OwnerActive, bool InApp, bool BudgetAlerts);

public sealed record BudgetAlertPlan(Guid BoardId, Guid RecipientId, string Message, string DeduplicationKey);

public static class BudgetAlertRules
{
    public static BudgetAlertPlan? Plan(BudgetAlertInput input)
    {
        if (!input.OwnerActive || !input.InApp || !input.BudgetAlerts || input.Budget <= 0
            || input.Spent < input.Budget * input.WarningPercent / 100m)
            return null;

        var ratio = input.Spent / input.Budget;
        var percent = decimal.Round(ratio * 100m, 0, MidpointRounding.AwayFromZero);
        var band = decimal.Floor(ratio * 10m);
        return new(input.BoardId, input.OwnerId,
            string.Create(CultureInfo.InvariantCulture, $"{input.Name} atingiu {percent:0}% do orçamento"),
            string.Create(CultureInfo.InvariantCulture, $"budget:{input.BoardId}:{band:0}"));
    }
}
