namespace AchPay.Abstractions.Files;

public sealed record AchBatchListFilter(
    Guid? AchGeneratedFileId = null,
    Guid? AchBatchHeaderTemplateId = null,
    AchBatchStatus? Status = null,
    string? StandardEntryClassCode = null,
    DateOnly? EffectiveEntryDateFrom = null,
    DateOnly? EffectiveEntryDateTo = null);
