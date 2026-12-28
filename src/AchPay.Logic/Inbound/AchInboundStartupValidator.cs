using AchPay.Abstractions.Inbound;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Inbound;

public sealed class AchInboundStartupValidator : IHostedService
{
    private readonly AchInboundOptions _options;

    public AchInboundStartupValidator(IOptions<AchInboundOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate(_options);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    public static void Validate(AchInboundOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.AdvisoryLockTimeoutSeconds <= 0 || options.AdvisoryLockTimeoutSeconds > 300)
        {
            throw new InvalidOperationException("AchInbound:AdvisoryLockTimeoutSeconds must be between 1 and 300.");
        }

        if (options.NocComplianceBankingDays <= 0 || options.NocComplianceBankingDays > 60)
        {
            throw new InvalidOperationException("AchInbound:NocComplianceBankingDays must be between 1 and 60.");
        }

        if (options.ReturnRateWindowDays < AchInboundConstants.MinReturnRateWindowDays
            || options.ReturnRateWindowDays > AchInboundConstants.MaxReturnRateWindowDays)
        {
            throw new InvalidOperationException(
                $"AchInbound:ReturnRateWindowDays must be between {AchInboundConstants.MinReturnRateWindowDays} and {AchInboundConstants.MaxReturnRateWindowDays}.");
        }

        ValidateThreshold(options.UnauthorizedReturnRateThresholdPercent, "UnauthorizedReturnRateThresholdPercent");
        ValidateThreshold(options.AdministrativeReturnRateThresholdPercent, "AdministrativeReturnRateThresholdPercent");
        ValidateThreshold(options.OverallReturnRateThresholdPercent, "OverallReturnRateThresholdPercent");

        if (options.UnauthorizedReturnRateThresholdPercent > options.AdministrativeReturnRateThresholdPercent
            || options.AdministrativeReturnRateThresholdPercent > options.OverallReturnRateThresholdPercent)
        {
            throw new InvalidOperationException(
                "AchInbound return rate thresholds must satisfy unauthorized <= administrative <= overall.");
        }

        if (options.MaxRawFileBytes < 940 || options.MaxRawFileBytes > 50 * 1024 * 1024)
        {
            throw new InvalidOperationException("AchInbound:MaxRawFileBytes must be between 940 and 52428800.");
        }
    }

    private static void ValidateThreshold(decimal value, string name)
    {
        if (value <= 0m || value > 100m)
        {
            throw new InvalidOperationException($"AchInbound:{name} must be greater than 0 and at most 100.");
        }
    }
}
