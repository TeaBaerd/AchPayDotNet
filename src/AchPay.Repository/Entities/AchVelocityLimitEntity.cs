using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Repository.Entities;

internal sealed class AchVelocityLimitEntity : AuditableEntity
{
    private AchVelocityLimitEntity()
    {
    }

    public string ClientId { get; private set; } = string.Empty;

    public long MaxSingleDebitCents { get; private set; }

    public long MaxBatchDebitCents { get; private set; }

    public long MaxDailyDebitCents { get; private set; }

    public long MaxSingleCreditCents { get; private set; }

    public long MaxBatchCreditCents { get; private set; }

    public long MaxDailyCreditCents { get; private set; }

    public int MaxDailyPaymentCount { get; private set; }

    public int DuplicateWindowHours { get; private set; }

    public string DuplicateAction { get; private set; } = DuplicateActionValues.Reject;

    public static AchVelocityLimitEntity Create(
        Guid id,
        string clientId,
        long maxSingleDebitCents,
        long maxBatchDebitCents,
        long maxDailyDebitCents,
        long maxSingleCreditCents,
        long maxBatchCreditCents,
        long maxDailyCreditCents,
        int maxDailyPaymentCount,
        int duplicateWindowHours,
        string duplicateAction,
        DateTimeOffset utcNow,
        string createdBy)
    {
        string normalizedClientId = NormalizeRequiredText(clientId, PersistenceConstants.MaxClientIdLength, nameof(clientId));
        ValidateValues(
            maxSingleDebitCents,
            maxBatchDebitCents,
            maxDailyDebitCents,
            maxSingleCreditCents,
            maxBatchCreditCents,
            maxDailyCreditCents,
            maxDailyPaymentCount,
            duplicateWindowHours,
            duplicateAction);

        AchVelocityLimitEntity entity = new()
        {
            ClientId = normalizedClientId,
            MaxSingleDebitCents = maxSingleDebitCents,
            MaxBatchDebitCents = maxBatchDebitCents,
            MaxDailyDebitCents = maxDailyDebitCents,
            MaxSingleCreditCents = maxSingleCreditCents,
            MaxBatchCreditCents = maxBatchCreditCents,
            MaxDailyCreditCents = maxDailyCreditCents,
            MaxDailyPaymentCount = maxDailyPaymentCount,
            DuplicateWindowHours = duplicateWindowHours,
            DuplicateAction = duplicateAction
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public void Update(
        long maxSingleDebitCents,
        long maxBatchDebitCents,
        long maxDailyDebitCents,
        long maxSingleCreditCents,
        long maxBatchCreditCents,
        long maxDailyCreditCents,
        int maxDailyPaymentCount,
        int duplicateWindowHours,
        string duplicateAction,
        DateTimeOffset utcNow,
        string updatedBy)
    {
        EnsureNotRemoved();
        ValidateValues(
            maxSingleDebitCents,
            maxBatchDebitCents,
            maxDailyDebitCents,
            maxSingleCreditCents,
            maxBatchCreditCents,
            maxDailyCreditCents,
            maxDailyPaymentCount,
            duplicateWindowHours,
            duplicateAction);

        MaxSingleDebitCents = maxSingleDebitCents;
        MaxBatchDebitCents = maxBatchDebitCents;
        MaxDailyDebitCents = maxDailyDebitCents;
        MaxSingleCreditCents = maxSingleCreditCents;
        MaxBatchCreditCents = maxBatchCreditCents;
        MaxDailyCreditCents = maxDailyCreditCents;
        MaxDailyPaymentCount = maxDailyPaymentCount;
        DuplicateWindowHours = duplicateWindowHours;
        DuplicateAction = duplicateAction;

        MarkUpdated(updatedBy, utcNow);
    }

    private static void ValidateValues(
        long maxSingleDebitCents,
        long maxBatchDebitCents,
        long maxDailyDebitCents,
        long maxSingleCreditCents,
        long maxBatchCreditCents,
        long maxDailyCreditCents,
        int maxDailyPaymentCount,
        int duplicateWindowHours,
        string duplicateAction)
    {
        if (maxSingleDebitCents <= 0 || maxSingleDebitCents > maxBatchDebitCents || maxBatchDebitCents > maxDailyDebitCents)
        {
            throw new ArgumentException("Debit velocity limits must be positive and satisfy single <= batch <= daily.");
        }

        if (maxSingleCreditCents <= 0 || maxSingleCreditCents > maxBatchCreditCents || maxBatchCreditCents > maxDailyCreditCents)
        {
            throw new ArgumentException("Credit velocity limits must be positive and satisfy single <= batch <= daily.");
        }

        if (maxDailyPaymentCount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDailyPaymentCount), maxDailyPaymentCount, "Max daily payment count must be positive.");
        }

        if (duplicateWindowHours < AchVelocityLimitConstants.MinDuplicateWindowHours
            || duplicateWindowHours > AchVelocityLimitConstants.MaxDuplicateWindowHours)
        {
            throw new ArgumentOutOfRangeException(
                nameof(duplicateWindowHours),
                duplicateWindowHours,
                $"Duplicate window hours must be between {AchVelocityLimitConstants.MinDuplicateWindowHours} and {AchVelocityLimitConstants.MaxDuplicateWindowHours}.");
        }

        if (!string.Equals(duplicateAction, DuplicateActionValues.Reject, StringComparison.Ordinal)
            && !string.Equals(duplicateAction, DuplicateActionValues.Flag, StringComparison.Ordinal))
        {
            throw new ArgumentException("Duplicate action must be REJECT or FLAG.", nameof(duplicateAction));
        }
    }
}
