using AchPay.Abstractions.Payments;

namespace AchPay.Abstractions.Validation;

public sealed record PreBatchValidationResult(
    IReadOnlyList<AchPaymentRecord> EligiblePayments,
    IReadOnlyList<SkippedAchPaymentRecord> SkippedPayments,
    IReadOnlyList<AchPaymentValidationWarningRecord> Warnings,
    long TotalDebitCents,
    long TotalCreditCents,
    int TotalEntryAndAddendaCount,
    DateTimeOffset EvaluatedAtUtc);
