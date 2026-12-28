namespace AchPay.Api.Dtos;

public sealed record AchVelocityLimitResponse(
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
    string DuplicateAction,
    DateTimeOffset? CreatedAtUtc,
    string? CreatedBy,
    DateTimeOffset? UpdatedAtUtc,
    string? UpdatedBy);
