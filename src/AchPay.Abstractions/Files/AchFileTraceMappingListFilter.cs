namespace AchPay.Abstractions.Files;

public sealed record AchFileTraceMappingListFilter(
    Guid? AchBatchId = null,
    int? BatchNumber = null,
    string? TraceNumber = null);
