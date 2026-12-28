using AchPay.Abstractions.Outbox;

namespace AchPay.Abstractions.Files;

public sealed record NewAchGeneratedFilePackage(
    AchGeneratedFileRecord File,
    IReadOnlyList<AchBatchRecord> Batches,
    IReadOnlyList<AchFileTraceMappingRecord> TraceMappings,
    IReadOnlyList<AchOutboxEventDraft> OutboxEvents);
