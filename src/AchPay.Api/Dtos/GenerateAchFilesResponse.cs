namespace AchPay.Api.Dtos;

public sealed record GenerateAchFilesResponse(
    IReadOnlyList<AchGeneratedFileDetailResponse> GeneratedFiles,
    IReadOnlyList<SkippedAchPaymentResponse> SkippedPayments,
    IReadOnlyList<AchPaymentValidationWarningResponse> Warnings,
    int TotalPaymentsIncluded,
    int TotalSkippedPayments,
    DateTimeOffset GeneratedAtUtc);
