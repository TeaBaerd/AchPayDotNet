namespace AchPay.Api.Dtos;

public sealed record ConfirmAchSettlementsRequest(
    Guid? AchGeneratedFileId,
    Guid? AchBatchId,
    IReadOnlyList<Guid>? PaymentIds,
    IReadOnlyList<string>? TraceNumbers,
    DateOnly? SettlementDate,
    string? OdfiReferenceId);
