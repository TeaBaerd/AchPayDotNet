using AchPay.Repository.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.HealthChecks;

internal sealed class SqlServerReadinessHealthCheck : IHealthCheck
{
    private readonly IOptions<PersistenceOptions> _options;
    private readonly IHostEnvironment _environment;
    private readonly IServiceScopeFactory _scopeFactory;

    public SqlServerReadinessHealthCheck(
        IOptions<PersistenceOptions> options,
        IHostEnvironment environment,
        IServiceScopeFactory scopeFactory)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Value.ConnectionString))
        {
            return _environment.IsProduction()
                ? HealthCheckResult.Unhealthy("SQL Server connection string is not configured.")
                : HealthCheckResult.Healthy("SQL Server connection string is not configured for this non-Production environment.");
        }

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            AchPayDbContext dbContext = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            bool canConnect = await dbContext.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false);
            return canConnect
                ? HealthCheckResult.Healthy("SQL Server database is reachable.")
                : HealthCheckResult.Unhealthy("SQL Server database is unreachable.");
        }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("SQL Server database is unreachable.");
        }
    }
}
