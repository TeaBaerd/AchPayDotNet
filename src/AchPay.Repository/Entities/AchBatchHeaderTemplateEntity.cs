namespace AchPay.Repository.Entities;

internal sealed class AchBatchHeaderTemplateEntity : AuditableEntity
{
    private AchBatchHeaderTemplateEntity()
    {
    }

    public Guid AchFileHeaderTemplateId { get; private set; }

    public string ServiceClassCode { get; private set; } = string.Empty;

    public string CompanyName { get; private set; } = string.Empty;

    public string? CompanyDiscretionaryData { get; private set; }

    public string CompanyIdentification { get; private set; } = string.Empty;

    public string StandardEntryClassCode { get; private set; } = string.Empty;

    public string CompanyEntryDescription { get; private set; } = string.Empty;

    public string? CompanyDescriptiveDate { get; private set; }

    public string OriginatingDfiIdentification { get; private set; } = string.Empty;

    public static AchBatchHeaderTemplateEntity Create(
        Guid id,
        Guid achFileHeaderTemplateId,
        string serviceClassCode,
        string companyName,
        string? companyDiscretionaryData,
        string companyIdentification,
        string standardEntryClassCode,
        string companyEntryDescription,
        string? companyDescriptiveDate,
        string originatingDfiIdentification,
        DateTimeOffset utcNow,
        string createdBy)
    {
        if (achFileHeaderTemplateId == Guid.Empty)
        {
            throw new ArgumentException("File header template ID cannot be empty.", nameof(achFileHeaderTemplateId));
        }

        AchBatchHeaderTemplateEntity entity = new()
        {
            AchFileHeaderTemplateId = achFileHeaderTemplateId,
            // Preserve exact fixed-width NACHA codes and identifiers without trimming leading zeroes/spaces.
            ServiceClassCode = ValidateExactLength(
                serviceClassCode,
                PersistenceConstants.ServiceClassCodeLength,
                nameof(serviceClassCode)),
            CompanyName = ValidateRequiredPreservingSpaces(
                companyName,
                PersistenceConstants.MaxCompanyNameLength,
                nameof(companyName)),
            CompanyDiscretionaryData = ValidateOptionalPreservingSpaces(
                companyDiscretionaryData,
                PersistenceConstants.MaxCompanyDiscretionaryDataLength,
                nameof(companyDiscretionaryData)),
            CompanyIdentification = ValidateRequiredPreservingSpaces(
                companyIdentification,
                PersistenceConstants.MaxCompanyIdentificationLength,
                nameof(companyIdentification)),
            StandardEntryClassCode = ValidateExactLength(
                standardEntryClassCode,
                PersistenceConstants.StandardEntryClassCodeLength,
                nameof(standardEntryClassCode)),
            CompanyEntryDescription = ValidateRequiredPreservingSpaces(
                companyEntryDescription,
                PersistenceConstants.MaxCompanyEntryDescriptionLength,
                nameof(companyEntryDescription)),
            CompanyDescriptiveDate = ValidateOptionalPreservingSpaces(
                companyDescriptiveDate,
                PersistenceConstants.MaxCompanyDescriptiveDateLength,
                nameof(companyDescriptiveDate)),
            OriginatingDfiIdentification = ValidateExactLength(
                originatingDfiIdentification,
                PersistenceConstants.OriginatingDfiIdentificationLength,
                nameof(originatingDfiIdentification))
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    private static string ValidateExactLength(string value, int expectedLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, paramName);
        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }

        return value;
    }

    private static string ValidateRequiredPreservingSpaces(string value, int maxLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return value;
    }

    private static string? ValidateOptionalPreservingSpaces(string? value, int maxLength, string paramName)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return value;
    }
}
