using AchPay.Abstractions.Validation;

namespace AchPay.Abstractions.Files;

public sealed record GenerateAchFilesResult(
    IReadOnlyList<AchGeneratedFileDetailRecord> GeneratedFiles,
    IReadOnlyList<SkippedAchPaymentRecord> SkippedPayments,
    IReadOnlyList<AchPaymentValidationWarningRecord> Warnings,
    int TotalPaymentsIncluded,
    int TotalSkippedPayments,
    DateTimeOffset GeneratedAtUtc);
