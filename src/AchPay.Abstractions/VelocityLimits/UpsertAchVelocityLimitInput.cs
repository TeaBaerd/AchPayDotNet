namespace AchPay.Abstractions.VelocityLimits;

public sealed record UpsertAchVelocityLimitInput(
    long MaxSingleDebitCents,
    long MaxBatchDebitCents,
    long MaxDailyDebitCents,
    long MaxSingleCreditCents,
    long MaxBatchCreditCents,
    long MaxDailyCreditCents,
    int MaxDailyPaymentCount,
    int DuplicateWindowHours,
    string DuplicateAction);
