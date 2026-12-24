namespace AchPay.Api.Dtos;

public sealed record AchBatchHeaderTemplateResponse(
    Guid Id,
    Guid AchFileHeaderTemplateId,
    string ServiceClassCode,
    string CompanyName,
    string? CompanyDiscretionaryData,
    string CompanyIdentification,
    string StandardEntryClassCode,
    string CompanyEntryDescription,
    string? CompanyDescriptiveDate,
    string OriginatingDfiIdentification,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
