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
        => (await RunDetailedAsync(now, cancellationToken)).Applied;

    public async Task<SlaRunResult> RunDetailedAsync(DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var applied = 0;
        var candidates = 0;
        var planned = 0;
        await foreach (var candidate in _store.ReadCandidatesAsync(cancellationToken).WithCancellation(cancellationToken))
        {
            candidates++;
            var plan = SlaAlertProcessor.Plan(candidate, now);
            if (plan != null)
            {
                planned++;
                if (await _store.ApplyAsync(plan, cancellationToken)) applied++;
            }
        }
        return new(candidates, planned, applied);
    }
}

public sealed record SlaRunResult(int Candidates, int Planned, int Applied);
