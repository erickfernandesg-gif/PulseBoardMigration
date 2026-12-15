using PulseBoardMigration.Domain;

namespace PulseBoardMigration.Services;

/// <summary>Persistência deve validar e gravar cada plano em uma única transação.</summary>
public interface ISlaAlertStore
{
    IAsyncEnumerable<SlaAlertCandidate> ReadCandidatesAsync(CancellationToken cancellationToken);
    Task<bool> ApplyAsync(SlaAlertPlan plan, CancellationToken cancellationToken);
}

public sealed class SlaAlertRunner
{
    private readonly ISlaAlertStore _store;
    public SlaAlertRunner(ISlaAlertStore store) => _store = store;

    public async Task<int> RunAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var applied = 0;
        await foreach (var candidate in _store.ReadCandidatesAsync(cancellationToken).WithCancellation(cancellationToken))
        {
            var plan = SlaAlertProcessor.Plan(candidate, now);
            if (plan != null && await _store.ApplyAsync(plan, cancellationToken)) applied++;
        }
        return applied;
    }
}
