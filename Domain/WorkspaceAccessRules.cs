using System.Security.Claims;
using PulseBoardMigration.Models;

namespace PulseBoardMigration.Domain;

public static class WorkspaceAccessRules
{
    public static Guid RequireActor(ClaimsPrincipal? principal, Profile? validatedProfile)
    {
        if (principal?.Identity?.IsAuthenticated != true || validatedProfile is not { IsActive: true } ||
            !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ||
            actor == Guid.Empty || actor != validatedProfile.Id)
            throw new UnauthorizedAccessException("A operação exige uma sessão ativa.");

        return actor;
    }
}
