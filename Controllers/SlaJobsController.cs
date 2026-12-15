using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PulseBoardMigration.Services;

namespace PulseBoardMigration.Controllers;

[AllowAnonymous]
[Route("internal/jobs/sla")]
public sealed class SlaJobsController : Controller
{
    private readonly IConfiguration _configuration;
    private readonly SlaAlertRunner _runner;
    public SlaJobsController(IConfiguration configuration, SlaAlertRunner runner)
    {
        _configuration = configuration;
        _runner = runner;
    }

    // Autenticação de máquina independente de cookies; não recebe dados da atividade.
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Run(CancellationToken cancellationToken)
    {
        var configured = _configuration["SlaJob:Token"];
        var supplied = Request.Headers["X-Sla-Job-Token"].ToString();
        if (string.IsNullOrEmpty(configured) || configured.Length < 32 || string.IsNullOrEmpty(supplied) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(configured), Encoding.UTF8.GetBytes(supplied)))
            return Unauthorized();
        var applied = await _runner.RunAsync(DateTimeOffset.UtcNow, cancellationToken);
        return Ok(new { applied });
    }
}
