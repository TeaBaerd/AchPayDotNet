namespace AchPay.Repository.Entities;

internal sealed class AchFileHeaderTemplateEntity : AuditableEntity
{
    private AchFileHeaderTemplateEntity()
    {
    }

    public string ImmediateDestination { get; private set; } = string.Empty;

    public string ImmediateOrigin { get; private set; } = string.Empty;

    public string ImmediateDestinationName { get; private set; } = string.Empty;

    public string ImmediateOriginName { get; private set; } = string.Empty;

    public string? ReferenceCode { get; private set; }

    public static AchFileHeaderTemplateEntity Create(
        Guid id,
        string immediateDestination,
        string immediateOrigin,
        string immediateDestinationName,
        string immediateOriginName,
        string? referenceCode,
        DateTimeOffset utcNow,
        string createdBy)
    {
        AchFileHeaderTemplateEntity entity = new()
        {
            // Preserve leading spaces/zeroes on fixed-width NACHA routing identifiers.
            ImmediateDestination = ValidateExactLength(
                immediateDestination,
                PersistenceConstants.ImmediateDestinationLength,
                nameof(immediateDestination)),
            ImmediateOrigin = ValidateExactLength(
                immediateOrigin,
                PersistenceConstants.ImmediateOriginLength,
                nameof(immediateOrigin)),
            ImmediateDestinationName = NormalizeRequiredText(
                immediateDestinationName,
                PersistenceConstants.MaxImmediateDestinationNameLength,
                nameof(immediateDestinationName)),
            ImmediateOriginName = NormalizeRequiredText(
                immediateOriginName,
                PersistenceConstants.MaxImmediateOriginNameLength,
                nameof(immediateOriginName)),
            ReferenceCode = ValidateOptional(
                referenceCode,
                PersistenceConstants.MaxReferenceCodeLength,
                nameof(referenceCode))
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

    private static string? ValidateOptional(string? value, int maxLength, string paramName)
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
