using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Files;

public sealed class AchFileGenerationStartupValidator : IHostedService
{
    private readonly IOptions<AchFileGenerationOptions> _options;

    public AchFileGenerationStartupValidator(IOptions<AchFileGenerationOptions> options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate(_options.Value);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    internal static void Validate(AchFileGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.AdvisoryLockTimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("AchFileGeneration:AdvisoryLockTimeoutSeconds must be greater than zero.");
        }
    }
}
