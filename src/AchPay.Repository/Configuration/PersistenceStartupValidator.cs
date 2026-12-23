using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.Configuration;

public sealed partial class PersistenceStartupValidator : IHostedService
{
    private readonly IOptions<PersistenceOptions> _options;
    private readonly IHostEnvironment _environment;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PersistenceStartupValidator> _logger;

    public PersistenceStartupValidator(
        IOptions<PersistenceOptions> options,
        IHostEnvironment environment,
        IServiceScopeFactory scopeFactory,
        ILogger<PersistenceStartupValidator> logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        PersistenceOptions value = _options.Value;

        if (value.CommandTimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("Persistence:CommandTimeoutSeconds must be greater than zero.");
        }

        if (value.MaxRetryCount < 0)
        {
            throw new InvalidOperationException("Persistence:MaxRetryCount must be zero or greater.");
        }

        if (value.MaxRetryDelaySeconds <= 0)
        {
            throw new InvalidOperationException("Persistence:MaxRetryDelaySeconds must be greater than zero.");
        }

        if (_environment.IsProduction())
        {
            if (value.ApplyMigrationsOnStartup)
            {
                throw new InvalidOperationException(
                    "Persistence:ApplyMigrationsOnStartup cannot be enabled in Production; run versioned SQL Server migrations out-of-band.");
            }

            if (string.IsNullOrWhiteSpace(value.ConnectionString))
            {
                throw new InvalidOperationException(
                    "Persistence:ConnectionString (or ConnectionStrings:AchPay) must be configured in Production.");
            }

            return;
        }

        if (!value.ApplyMigrationsOnStartup)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value.ConnectionString))
        {
            throw new InvalidOperationException(
                "Persistence:ConnectionString (or ConnectionStrings:AchPay) must be configured when Persistence:ApplyMigrationsOnStartup is enabled.");
        }

        LogApplyingMigrations(_logger, _environment.EnvironmentName);

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        AchPayDbContext dbContext = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        LogMigrationsApplied(_logger, _environment.EnvironmentName);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying EF Core migrations on startup for environment {EnvironmentName}.")]
    private static partial void LogApplyingMigrations(ILogger logger, string environmentName);

    [LoggerMessage(Level = LogLevel.Information, Message = "EF Core migrations applied successfully for environment {EnvironmentName}.")]
    private static partial void LogMigrationsApplied(ILogger logger, string environmentName);
}
