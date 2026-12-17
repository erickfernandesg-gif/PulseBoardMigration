using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using PulseBoardMigration.Controllers;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Services;
using Xunit;

namespace PulseBoardMigration.Tests;

public class SlaJobsControllerTests
{
    [Fact]
    public async Task MissingOrWrongTokenCannotRunJob()
    {
        var store = new EmptyStore();
        var controller = CreateController(store, new string('a', 32));
        controller.Request.Headers["X-Sla-Job-Token"] = new string('b', 32);
        Assert.IsType<UnauthorizedResult>(await controller.Run(default));
        Assert.False(store.Read);
    }

    [Fact]
    public async Task CorrectTokenRunsJob()
    {
        var store = new EmptyStore();
        var controller = CreateController(store, new string('a', 32));
        controller.Request.Headers["X-Sla-Job-Token"] = new string('a', 32);
        Assert.IsType<OkObjectResult>(await controller.Run(default));
        Assert.True(store.Read);
    }

    private static SlaJobsController CreateController(EmptyStore store, string token)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["SlaJob:Token"] = token }).Build();
        return new SlaJobsController(config, new SlaAlertRunner(store))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
    }

    private sealed class EmptyStore : ISlaAlertStore
    {
        public bool Read { get; private set; }
        public async IAsyncEnumerable<SlaAlertCandidate> ReadCandidatesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Read = true;
            await Task.CompletedTask;
            yield break;
        }
        public Task<bool> ApplyAsync(SlaAlertPlan plan, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
