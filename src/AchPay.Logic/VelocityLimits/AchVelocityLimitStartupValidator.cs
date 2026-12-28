using AchPay.Abstractions.Payments;
using AchPay.Abstractions.VelocityLimits;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.VelocityLimits;

internal sealed class AchVelocityLimitStartupValidator : IHostedService
{
    private readonly IOptions<AchVelocityLimitOptions> _options;

    public AchVelocityLimitStartupValidator(IOptions<AchVelocityLimitOptions> options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Validate(_options.Value);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal static void Validate(AchVelocityLimitOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        ValidateHierarchy("debit default", options.DefaultMaxSingleDebitCents, options.DefaultMaxBatchDebitCents, options.DefaultMaxDailyDebitCents);
        ValidateHierarchy("credit default", options.DefaultMaxSingleCreditCents, options.DefaultMaxBatchCreditCents, options.DefaultMaxDailyCreditCents);
        ValidateHierarchy("debit ceiling", options.CeilingSingleDebitCents, options.CeilingBatchDebitCents, options.CeilingDailyDebitCents);
        ValidateHierarchy("credit ceiling", options.CeilingSingleCreditCents, options.CeilingBatchCreditCents, options.CeilingDailyCreditCents);

        if (options.CeilingSingleDebitCents > AchPaymentLimits.MaxLiveAmountCents
            || options.CeilingSingleCreditCents > AchPaymentLimits.MaxLiveAmountCents)
        {
            throw new InvalidOperationException("AchVelocityLimits single-entry ceilings cannot exceed NACHA max live entry amount.");
        }

        if (options.DefaultMaxSingleDebitCents > options.CeilingSingleDebitCents
            || options.DefaultMaxBatchDebitCents > options.CeilingBatchDebitCents
            || options.DefaultMaxDailyDebitCents > options.CeilingDailyDebitCents
            || options.DefaultMaxSingleCreditCents > options.CeilingSingleCreditCents
            || options.DefaultMaxBatchCreditCents > options.CeilingBatchCreditCents
            || options.DefaultMaxDailyCreditCents > options.CeilingDailyCreditCents)
        {
            throw new InvalidOperationException("AchVelocityLimits defaults cannot exceed configured system ceilings.");
        }

        if (options.DefaultMaxDailyPaymentCount <= 0
            || options.CeilingDailyPaymentCount <= 0
            || options.DefaultMaxDailyPaymentCount > options.CeilingDailyPaymentCount)
        {
            throw new InvalidOperationException("AchVelocityLimits daily payment count default and ceiling must be positive with default <= ceiling.");
        }

        if (options.DefaultDuplicateWindowHours < AchVelocityLimitConstants.MinDuplicateWindowHours
            || options.DefaultDuplicateWindowHours > AchVelocityLimitConstants.MaxDuplicateWindowHours)
        {
            throw new InvalidOperationException(
                $"AchVelocityLimits:DefaultDuplicateWindowHours must be between {AchVelocityLimitConstants.MinDuplicateWindowHours} and {AchVelocityLimitConstants.MaxDuplicateWindowHours}.");
        }

        if (!TryParseDuplicateAction(options.DefaultDuplicateAction, out _))
        {
            throw new InvalidOperationException("AchVelocityLimits:DefaultDuplicateAction must be REJECT or FLAG.");
        }

        if (options.AdvisoryLockTimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("AchVelocityLimits:AdvisoryLockTimeoutSeconds must be positive.");
        }
    }

    internal static bool TryParseDuplicateAction(string? value, out DuplicatePaymentAction action)
    {
        string? trimmed = value?.Trim();
        if (string.Equals(trimmed, "REJECT", StringComparison.OrdinalIgnoreCase))
        {
            action = DuplicatePaymentAction.Reject;
            return true;
        }

        if (string.Equals(trimmed, "FLAG", StringComparison.OrdinalIgnoreCase))
        {
            action = DuplicatePaymentAction.Flag;
            return true;
        }

        action = default;
        return false;
    }

    private static void ValidateHierarchy(string label, long single, long batch, long daily)
    {
        if (single <= 0 || batch <= 0 || daily <= 0 || single > batch || batch > daily)
        {
            throw new InvalidOperationException($"AchVelocityLimits {label} limits must be positive and satisfy single <= batch <= daily.");
        }
    }
}
