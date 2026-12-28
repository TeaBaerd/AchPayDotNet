using AchPay.Abstractions.Validation;

namespace AchPay.Abstractions.Files;

public sealed record AchFileGenerationPlan(
    IReadOnlyList<NewAchGeneratedFilePackage> Files,
    IReadOnlyList<SkippedAchPaymentRecord> SkippedPayments,
    IReadOnlyList<AchPaymentValidationWarningRecord> Warnings,
    DateTimeOffset GeneratedAtUtc);
