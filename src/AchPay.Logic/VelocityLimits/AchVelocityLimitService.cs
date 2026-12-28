using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.VelocityLimits;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.VelocityLimits;

internal sealed class AchVelocityLimitService : IAchVelocityLimitService
{
    private readonly IAchVelocityLimitRepository _repository;
    private readonly AchVelocityLimitOptions _options;
    private readonly TimeProvider _timeProvider;

    public AchVelocityLimitService(
        IAchVelocityLimitRepository repository,
        IOptions<AchVelocityLimitOptions> options,
        TimeProvider timeProvider)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        AchVelocityLimitStartupValidator.Validate(_options);
    }

    public async Task<AchVelocityLimitRecord> GetEffectiveAsync(
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchVelocityLimitRecord? custom = await _repository
            .FindByClientIdAsync(clientId, cancellationToken)
            .ConfigureAwait(false);

        return custom ?? BuildDefaultRecord(clientId, _options);
    }

    public async Task<AchVelocityLimitRecord> UpsertAsync(
        UpsertAchVelocityLimitInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        List<BusinessRuleViolation> violations = [];

        ValidatePositiveAndCeiling(
            "maxSingleDebitCents",
            input.MaxSingleDebitCents,
            _options.CeilingSingleDebitCents,
            violations);
        ValidatePositiveAndCeiling(
            "maxBatchDebitCents",
            input.MaxBatchDebitCents,
            _options.CeilingBatchDebitCents,
            violations);
        ValidatePositiveAndCeiling(
            "maxDailyDebitCents",
            input.MaxDailyDebitCents,
            _options.CeilingDailyDebitCents,
            violations);

        if (input.MaxSingleDebitCents > 0 && input.MaxBatchDebitCents > 0 && input.MaxSingleDebitCents > input.MaxBatchDebitCents)
        {
            violations.Add(new BusinessRuleViolation(
                "maxSingleDebitCents",
                "VELOCITY_HIERARCHY_VIOLATION",
                "maxSingleDebitCents must be less than or equal to maxBatchDebitCents."));
        }

        if (input.MaxBatchDebitCents > 0 && input.MaxDailyDebitCents > 0 && input.MaxBatchDebitCents > input.MaxDailyDebitCents)
        {
            violations.Add(new BusinessRuleViolation(
                "maxBatchDebitCents",
                "VELOCITY_HIERARCHY_VIOLATION",
                "maxBatchDebitCents must be less than or equal to maxDailyDebitCents."));
        }

        ValidatePositiveAndCeiling(
            "maxSingleCreditCents",
            input.MaxSingleCreditCents,
            _options.CeilingSingleCreditCents,
            violations);
        ValidatePositiveAndCeiling(
            "maxBatchCreditCents",
            input.MaxBatchCreditCents,
            _options.CeilingBatchCreditCents,
            violations);
        ValidatePositiveAndCeiling(
            "maxDailyCreditCents",
            input.MaxDailyCreditCents,
            _options.CeilingDailyCreditCents,
            violations);

        if (input.MaxSingleCreditCents > 0 && input.MaxBatchCreditCents > 0 && input.MaxSingleCreditCents > input.MaxBatchCreditCents)
        {
            violations.Add(new BusinessRuleViolation(
                "maxSingleCreditCents",
                "VELOCITY_HIERARCHY_VIOLATION",
                "maxSingleCreditCents must be less than or equal to maxBatchCreditCents."));
        }

        if (input.MaxBatchCreditCents > 0 && input.MaxDailyCreditCents > 0 && input.MaxBatchCreditCents > input.MaxDailyCreditCents)
        {
            violations.Add(new BusinessRuleViolation(
                "maxBatchCreditCents",
                "VELOCITY_HIERARCHY_VIOLATION",
                "maxBatchCreditCents must be less than or equal to maxDailyCreditCents."));
        }

        if (input.MaxDailyPaymentCount <= 0)
        {
            violations.Add(new BusinessRuleViolation(
                "maxDailyPaymentCount",
                "INVALID_VELOCITY_LIMIT",
                "maxDailyPaymentCount must be greater than 0."));
        }
        else if (input.MaxDailyPaymentCount > _options.CeilingDailyPaymentCount)
        {
            violations.Add(new BusinessRuleViolation(
                "maxDailyPaymentCount",
                "VELOCITY_CEILING_EXCEEDED",
                $"maxDailyPaymentCount cannot exceed the system ceiling of {_options.CeilingDailyPaymentCount}."));
        }

        if (input.DuplicateWindowHours < AchVelocityLimitConstants.MinDuplicateWindowHours
            || input.DuplicateWindowHours > AchVelocityLimitConstants.MaxDuplicateWindowHours)
        {
            violations.Add(new BusinessRuleViolation(
                "duplicateWindowHours",
                "INVALID_DUPLICATE_WINDOW_HOURS",
                $"duplicateWindowHours must be between {AchVelocityLimitConstants.MinDuplicateWindowHours} and {AchVelocityLimitConstants.MaxDuplicateWindowHours}."));
        }

        if (!AchVelocityLimitStartupValidator.TryParseDuplicateAction(input.DuplicateAction, out DuplicatePaymentAction duplicateAction))
        {
            violations.Add(new BusinessRuleViolation(
                "duplicateAction",
                "INVALID_DUPLICATE_ACTION",
                "duplicateAction must be REJECT or FLAG."));
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("One or more velocity limit rules were violated.", violations);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AchVelocityLimitRecord record = new(
            Id: null,
            clientId,
            IsCustom: true,
            input.MaxSingleDebitCents,
            input.MaxBatchDebitCents,
            input.MaxDailyDebitCents,
            input.MaxSingleCreditCents,
            input.MaxBatchCreditCents,
            input.MaxDailyCreditCents,
            input.MaxDailyPaymentCount,
            input.DuplicateWindowHours,
            duplicateAction,
            CreatedAtUtc: now,
            CreatedBy: clientId,
            UpdatedAtUtc: now,
            UpdatedBy: clientId);

        TimeSpan lockTimeout = TimeSpan.FromSeconds(_options.AdvisoryLockTimeoutSeconds);
        return await _repository.UpsertAsync(record, lockTimeout, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        TimeSpan lockTimeout = TimeSpan.FromSeconds(_options.AdvisoryLockTimeoutSeconds);
        bool deleted = await _repository
            .TrySoftDeleteAsync(clientId, _timeProvider.GetUtcNow(), lockTimeout, cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            throw new ResourceNotFoundException("No custom velocity limits were found for this client.");
        }
    }

    internal static AchVelocityLimitRecord BuildDefaultRecord(string clientId, AchVelocityLimitOptions options)
    {
        if (!AchVelocityLimitStartupValidator.TryParseDuplicateAction(options.DefaultDuplicateAction, out DuplicatePaymentAction defaultAction))
        {
            throw new InvalidOperationException("AchVelocityLimits:DefaultDuplicateAction must be REJECT or FLAG.");
        }

        return new AchVelocityLimitRecord(
            Id: null,
            clientId,
            IsCustom: false,
            options.DefaultMaxSingleDebitCents,
            options.DefaultMaxBatchDebitCents,
            options.DefaultMaxDailyDebitCents,
            options.DefaultMaxSingleCreditCents,
            options.DefaultMaxBatchCreditCents,
            options.DefaultMaxDailyCreditCents,
            options.DefaultMaxDailyPaymentCount,
            options.DefaultDuplicateWindowHours,
            defaultAction,
            CreatedAtUtc: null,
            CreatedBy: null,
            UpdatedAtUtc: null,
            UpdatedBy: null);
    }

    private static void ValidatePositiveAndCeiling(
        string field,
        long value,
        long ceiling,
        List<BusinessRuleViolation> violations)
    {
        if (value <= 0)
        {
            violations.Add(new BusinessRuleViolation(
                field,
                "INVALID_VELOCITY_LIMIT",
                $"{field} must be greater than 0."));
            return;
        }

        if (value > ceiling)
        {
            violations.Add(new BusinessRuleViolation(
                field,
                "VELOCITY_CEILING_EXCEEDED",
                $"{field} cannot exceed the system ceiling of {ceiling} cents."));
        }
    }
}
