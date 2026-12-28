namespace AchPay.Api.Dtos;

public sealed record GenerateAchFilesRequest(
    Guid? AchFileHeaderTemplateId = null,
    DateOnly? EffectiveEntryDate = null,
    bool? SameDay = null);
