namespace AchPay.Api.Dtos;

public sealed record AchGeneratedFileDetailResponse(
    AchGeneratedFileResponse File,
    IReadOnlyList<AchBatchResponse> Batches);
