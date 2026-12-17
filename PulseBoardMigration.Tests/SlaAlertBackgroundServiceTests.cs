using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Services;
using Xunit;

namespace PulseBoardMigration.Tests;

public class SlaAlertBackgroundServiceTests
{
    [Fact]
    public async Task WorkerWritesAnAlertWithoutAnHttpRequest()
    {
        var saved = new TaskCompletionSource<SlaAlertPlan>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var provider = new ServiceCollection()
            .AddScoped<ISlaAlertStore>(_ => new OverdueTaskStore(saved))
            .AddScoped<SlaAlertRunner>()
            .BuildServiceProvider(validateScopes: true);
        using var worker = new SlaAlertBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<SlaAlertBackgroundService>.Instance);

        await worker.StartAsync(CancellationToken.None);
        try
        {
            var plan = await saved.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("escalated", plan.Level);
        }
        finally
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await worker.StopAsync(timeout.Token);
        }
    }

    private sealed class OverdueTaskStore : ISlaAlertStore
    {
        private readonly TaskCompletionSource<SlaAlertPlan> _saved;
        public OverdueTaskStore(TaskCompletionSource<SlaAlertPlan> saved) => _saved = saved;

        public async IAsyncEnumerable<SlaAlertCandidate> ReadCandidatesAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return new SlaAlertCandidate(Guid.NewGuid(), Guid.NewGuid(), "Teste",
                DateTimeOffset.UtcNow.AddDays(-7), 1, 1, null, null, Guid.NewGuid(), new HashSet<DateOnly>());
        }

        public Task<bool> ApplyAsync(SlaAlertPlan plan, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_saved.TrySetResult(plan));
        }
    }
}
