using System.Runtime.CompilerServices;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Services;
using Xunit;

namespace PulseBoardMigration.Tests;

public class SlaAlertRunnerTests
{
    [Fact]
    public async Task RunnerOnlyAppliesDuePlansAndCountsAcceptedTransactions()
    {
        var now = DateTimeOffset.Parse("2026-12-18T15:30:00-03:00");
        var store = new FakeStore(now);
        Assert.Equal(1, await new SlaAlertRunner(store).RunAsync(now));
        Assert.Single(store.Plans);
        Assert.Equal("warning", store.Plans[0].Level);
        Assert.Equal(5, store.Plans[0].ExpectedVersion);
    }

    private sealed class FakeStore : ISlaAlertStore
    {
        private readonly DateTimeOffset _now;
        public List<SlaAlertPlan> Plans { get; } = new();
        public FakeStore(DateTimeOffset now) => _now = now;
        public async IAsyncEnumerable<SlaAlertCandidate> ReadCandidatesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            var candidate = new SlaAlertCandidate(Guid.NewGuid(), Guid.NewGuid(), "Teste", _now.AddMinutes(30),
                3, 5, Guid.NewGuid(), null, Guid.NewGuid(), new HashSet<DateOnly>());
            yield return candidate;
            yield return candidate with { TaskId = Guid.NewGuid(), DueAt = _now.AddHours(3) };
        }
        public Task<bool> ApplyAsync(SlaAlertPlan plan, CancellationToken cancellationToken)
        {
            Plans.Add(plan);
            return Task.FromResult(true);
        }
    }
}
