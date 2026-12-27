namespace AchPay.Abstractions.Templates;

public sealed record AchBatchHeaderTemplateRecord(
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
