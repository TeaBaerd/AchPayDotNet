using Microsoft.Extensions.Options;

namespace AchPay.Api.Security;

public sealed class JwtAuthStartupValidator : IHostedService
{
    private readonly IOptions<JwtBearerSettings> _settings;
    private readonly IHostEnvironment _environment;

    public JwtAuthStartupValidator(
        IOptions<JwtBearerSettings> settings,
        IHostEnvironment environment)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_environment.IsProduction())
        {
            return Task.CompletedTask;
        }

        JwtBearerSettings value = _settings.Value;
        if (string.IsNullOrWhiteSpace(value.Authority)
            || !Uri.TryCreate(value.Authority, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Authentication:JwtBearer:Authority must be configured as an HTTPS URI in Production.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
