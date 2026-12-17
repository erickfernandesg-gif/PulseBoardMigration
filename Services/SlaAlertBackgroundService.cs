namespace PulseBoardMigration.Services;

public sealed class SlaAlertBackgroundService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SlaAlertBackgroundService> _logger;

    public SlaAlertBackgroundService(IServiceScopeFactory scopeFactory, ILogger<SlaAlertBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = _scopeFactory.CreateAsyncScope();
                var runner = scope.ServiceProvider.GetRequiredService<SlaAlertRunner>();
                var result = await runner.RunDetailedAsync(DateTimeOffset.UtcNow, stoppingToken);
                _logger.LogInformation("SLA verificado. Candidatas: {Candidates}. Alertas gravados: {Applied}.",
                    result.Candidates, result.Applied);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Postgrest.Exceptions.PostgrestException error)
            {
                _logger.LogError("Falha ao acessar o banco para verificar SLA (HTTP {StatusCode}). Nova tentativa em {Interval}.",
                    error.StatusCode, Interval);
            }
            catch (Exception error)
            {
                _logger.LogError("Falha ao verificar SLA ({ErrorType}). Nova tentativa em {Interval}.",
                    error.GetType().Name, Interval);
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
