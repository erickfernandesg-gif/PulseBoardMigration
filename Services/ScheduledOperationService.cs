namespace PulseBoardMigration.Services;

public interface IScheduledOperation
{
    TimeSpan Interval { get; }
    Task<int> RunAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed class ScheduledOperationService<TOperation> : BackgroundService where TOperation : IScheduledOperation
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ScheduledOperationService<TOperation>> _logger;

    public ScheduledOperationService(IServiceScopeFactory scopeFactory, ILogger<ScheduledOperationService<TOperation>> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan interval;
            await using (var scope = _scopeFactory.CreateAsyncScope())
            {
                var operation = scope.ServiceProvider.GetRequiredService<TOperation>();
                interval = operation.Interval;
                try
                {
                    var applied = await operation.RunAsync(DateTimeOffset.UtcNow, stoppingToken);
                    _logger.LogInformation("Verificação concluída. Operações gravadas: {Applied}.", applied);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Postgrest.Exceptions.PostgrestException error)
                {
                    _logger.LogError("Falha ao acessar o banco (HTTP {StatusCode}). Nova tentativa em {Interval}.", error.StatusCode, interval);
                }
                catch (Exception error)
                {
                    _logger.LogError("Falha na operação agendada ({ErrorType}). Nova tentativa em {Interval}.", error.GetType().Name, interval);
                }
            }

            await Task.Delay(interval, stoppingToken);
        }
    }
}
