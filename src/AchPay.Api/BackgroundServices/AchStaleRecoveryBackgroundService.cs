using AchPay.Abstractions.Transmissions;
using AchPay.Logic.Transmissions;
using Microsoft.Extensions.Options;

namespace AchPay.Api.BackgroundServices;

public sealed partial class AchStaleRecoveryBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<AchTransmissionOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AchStaleRecoveryBackgroundService> _logger;

    public AchStaleRecoveryBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<AchTransmissionOptions> options,
        TimeProvider timeProvider,
        ILogger<AchStaleRecoveryBackgroundService> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Value.EnableBackgroundSchedulers)
        {
            return;
        }

        TimeSpan interval = TimeSpan.FromSeconds(Math.Max(1, _options.Value.RecoverySweeperIntervalSeconds));
        using PeriodicTimer timer = new(interval, _timeProvider);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await RunTickAsync(stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task RunTickAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IAchTransmissionSchedulerOrchestrator orchestrator = scope.ServiceProvider
                .GetRequiredService<IAchTransmissionSchedulerOrchestrator>();
            await orchestrator.RunStaleRecoverySweepAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogSchedulerError(_logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Error in stale transmission recovery sweep (exceptionType={ExceptionType}).")]
    private static partial void LogSchedulerError(ILogger logger, string exceptionType);
}
