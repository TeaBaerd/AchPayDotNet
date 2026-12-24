namespace AchPay.Abstractions.Templates;

public sealed record CreateAchBatchHeaderTemplateInput(
    Guid AchFileHeaderTemplateId,
    string ServiceClassCode,
    string CompanyName,
    string? CompanyDiscretionaryData,
    string CompanyIdentification,
    string StandardEntryClassCode,
    string CompanyEntryDescription,
    string? CompanyDescriptiveDate,
    string OriginatingDfiIdentification);
