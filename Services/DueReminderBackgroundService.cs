namespace PulseBoardMigration.Services;

public sealed class DueReminderBackgroundService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DueReminderBackgroundService> _logger;

    public DueReminderBackgroundService(IServiceScopeFactory scopeFactory, ILogger<DueReminderBackgroundService> logger)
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
                var reminders = scope.ServiceProvider.GetRequiredService<DueReminderService>();
                var applied = await reminders.GenerateAsync(DateTimeOffset.UtcNow, null, stoppingToken);
                _logger.LogInformation("Lembretes de vencimento verificados. Gravados: {Applied}.", applied);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Postgrest.Exceptions.PostgrestException error)
            {
                _logger.LogError("Falha ao gravar lembretes de vencimento (HTTP {StatusCode}). Nova tentativa em {Interval}.",
                    error.StatusCode, Interval);
            }
            catch (Exception error)
            {
                _logger.LogError("Falha ao verificar lembretes de vencimento ({ErrorType}). Nova tentativa em {Interval}.",
                    error.GetType().Name, Interval);
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }
}
