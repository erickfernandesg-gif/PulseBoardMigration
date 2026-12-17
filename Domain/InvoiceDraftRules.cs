namespace PulseBoardMigration.Domain;

public sealed record InvoiceDraftLog(Guid Id, bool IsBillable, string ApprovalStatus, string BillingStatus,
    int Minutes, decimal? Rate);

public sealed record InvoiceDraftItem(Guid Id, decimal? Amount);
public sealed record InvoiceDraftPlan(decimal Total, IReadOnlyList<InvoiceDraftItem> Items);

public static class InvoiceDraftRules
{
    public static InvoiceDraftPlan Calculate(IEnumerable<InvoiceDraftLog> logs)
    {
        var eligible = logs.Where(log =>
            log.IsBillable && log.ApprovalStatus == "approved" && log.BillingStatus == "unbilled").ToArray();
        var rawAmounts = eligible.Select(log => (log.Id, Amount: log.Rate * log.Minutes / 60m)).ToArray();
        var total = Round(rawAmounts.Sum(log => log.Amount ?? 0m));
        if (total <= 0)
            throw new InvalidOperationException("Não existem horas aprovadas, valorizadas e não faturadas neste período.");

        return new(total, rawAmounts.Select(log => new InvoiceDraftItem(log.Id,
            log.Amount.HasValue ? Round(log.Amount.Value) : null)).ToArray());
    }

    private static decimal Round(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);
}
