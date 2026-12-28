namespace AchPay.Abstractions.Files;

public sealed record GenerateAchFilesInput(
    Guid? AchFileHeaderTemplateId = null,
    DateOnly? EffectiveEntryDate = null,
    bool? SameDay = null);
