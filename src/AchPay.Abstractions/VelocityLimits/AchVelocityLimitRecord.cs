namespace AchPay.Abstractions.VelocityLimits;

public sealed record AchVelocityLimitRecord(
    Guid? Id,
    string ClientId,
    bool IsCustom,
    long MaxSingleDebitCents,
    long MaxBatchDebitCents,
    long MaxDailyDebitCents,
    long MaxSingleCreditCents,
    long MaxBatchCreditCents,
    long MaxDailyCreditCents,
    int MaxDailyPaymentCount,
    int DuplicateWindowHours,
    DuplicatePaymentAction DuplicateAction,
    DateTimeOffset? CreatedAtUtc,
    string? CreatedBy,
    DateTimeOffset? UpdatedAtUtc,
    string? UpdatedBy);
