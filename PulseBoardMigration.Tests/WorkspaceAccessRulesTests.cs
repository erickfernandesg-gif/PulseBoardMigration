using System.Security.Claims;
using PulseBoardMigration.Domain;
using PulseBoardMigration.Models;
using Xunit;

namespace PulseBoardMigration.Tests;

public class WorkspaceAccessRulesTests
{
    [Theory]
    [InlineData("user")]
    [InlineData("manager")]
    [InlineData("admin")]
    public void ActiveUsersCanOperateWithoutProjectOrTeamMembership(string role)
    {
        var actor = Guid.NewGuid();
        var profile = new Profile { Id = actor, IsActive = true, Role = role };

        Assert.Equal(actor, WorkspaceAccessRules.RequireActor(Principal(actor, true), profile));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void RejectsInvalidOrInactiveSessions(bool authenticated, bool active, bool sameActor)
    {
        var actor = Guid.NewGuid();
        var profile = new Profile { Id = sameActor ? actor : Guid.NewGuid(), IsActive = active };

        Assert.Throws<UnauthorizedAccessException>(() =>
            WorkspaceAccessRules.RequireActor(Principal(actor, authenticated), profile));
    }

    private static ClaimsPrincipal Principal(Guid actor, bool authenticated) => new(
        new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, actor.ToString()) },
            authenticated ? "Cookies" : null));
}
