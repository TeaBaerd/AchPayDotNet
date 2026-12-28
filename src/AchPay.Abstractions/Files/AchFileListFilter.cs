namespace AchPay.Abstractions.Files;

public sealed record AchFileListFilter(
    AchFileStatus? Status = null,
    Guid? AchFileHeaderTemplateId = null,
    DateOnly? FileCreationDateFrom = null,
    DateOnly? FileCreationDateTo = null);
