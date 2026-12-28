namespace AchPay.Api.Dtos;

public sealed record UpsertAchVelocityLimitRequest(
    long MaxSingleDebitCents,
    long MaxBatchDebitCents,
    long MaxDailyDebitCents,
    long MaxSingleCreditCents,
    long MaxBatchCreditCents,
    long MaxDailyCreditCents,
    int MaxDailyPaymentCount,
    int DuplicateWindowHours,
    string DuplicateAction);
