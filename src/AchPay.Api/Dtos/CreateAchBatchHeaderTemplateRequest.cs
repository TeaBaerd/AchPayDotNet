namespace AchPay.Api.Dtos;

public sealed record CreateAchBatchHeaderTemplateRequest(
    Guid AchFileHeaderTemplateId,
    string ServiceClassCode,
    string CompanyName,
    string? CompanyDiscretionaryData,
    string CompanyIdentification,
    string StandardEntryClassCode,
    string CompanyEntryDescription,
    string? CompanyDescriptiveDate,
    string OriginatingDfiIdentification);
