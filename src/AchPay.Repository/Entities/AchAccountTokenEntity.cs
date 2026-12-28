namespace AchPay.Repository.Entities;

internal sealed class AchAccountTokenEntity : AuditableEntity
{
    private AchAccountTokenEntity()
    {
    }

    public string AccountNumberEncrypted { get; private set; } = string.Empty;

    public string EncryptionKeyVersion { get; private set; } = string.Empty;

    public string AccountNumberLastFour { get; private set; } = string.Empty;

    public string RoutingNumber { get; private set; } = string.Empty;

    public string AccountType { get; private set; } = AccountTypeValues.Checking;

    public string AccountHolderName { get; private set; } = string.Empty;

    public static AchAccountTokenEntity Create(
        Guid id,
        string accountNumberEncrypted,
        string encryptionKeyVersion,
        string accountNumberLastFour,
        string routingNumber,
        string accountType,
        string accountHolderName,
        DateTimeOffset utcNow,
        string createdBy)
    {
        AchAccountTokenEntity entity = new()
        {
            AccountNumberEncrypted = NormalizeRequiredText(
                accountNumberEncrypted,
                PersistenceConstants.MaxEncryptedAccountNumberLength,
                nameof(accountNumberEncrypted)),
            EncryptionKeyVersion = NormalizeRequiredText(
                encryptionKeyVersion,
                PersistenceConstants.MaxEncryptionKeyVersionLength,
                nameof(encryptionKeyVersion)),
            AccountNumberLastFour = ValidateFixedOrBounded(
                accountNumberLastFour,
                1,
                PersistenceConstants.MaxAccountNumberLastFourLength,
                nameof(accountNumberLastFour)),
            RoutingNumber = ValidateExactLength(
                routingNumber,
                PersistenceConstants.RoutingNumberLength,
                nameof(routingNumber)),
            AccountType = NormalizeRequiredText(
                accountType,
                PersistenceConstants.MaxAccountTypeLength,
                nameof(accountType)),
            AccountHolderName = NormalizeRequiredText(
                accountHolderName,
                PersistenceConstants.MaxAccountHolderNameLength,
                nameof(accountHolderName))
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public void RotateEncryption(
        string accountNumberEncrypted,
        string encryptionKeyVersion,
        DateTimeOffset utcNow,
        string updatedBy)
    {
        EnsureNotRemoved();
        AccountNumberEncrypted = NormalizeRequiredText(
            accountNumberEncrypted,
            PersistenceConstants.MaxEncryptedAccountNumberLength,
            nameof(accountNumberEncrypted));
        EncryptionKeyVersion = NormalizeRequiredText(
            encryptionKeyVersion,
            PersistenceConstants.MaxEncryptionKeyVersionLength,
            nameof(encryptionKeyVersion));
        MarkUpdated(updatedBy, utcNow);
    }

    public void ApplyNocCorrection(
        string? accountNumberEncrypted,
        string? encryptionKeyVersion,
        string? accountNumberLastFour,
        string? routingNumber,
        string? accountType,
        string? accountHolderName,
        DateTimeOffset utcNow,
        string updatedBy)
    {
        EnsureNotRemoved();

        bool hasEncrypted = accountNumberEncrypted is not null;
        bool hasKeyVersion = encryptionKeyVersion is not null;
        bool hasLastFour = accountNumberLastFour is not null;
        if (hasEncrypted || hasKeyVersion || hasLastFour)
        {
            if (!hasEncrypted || !hasKeyVersion || !hasLastFour)
            {
                throw new ArgumentException("Encrypted account number, key version, and last four digits must all be provided together.");
            }

            AccountNumberEncrypted = NormalizeRequiredText(
                accountNumberEncrypted!,
                PersistenceConstants.MaxEncryptedAccountNumberLength,
                nameof(accountNumberEncrypted));
            EncryptionKeyVersion = NormalizeRequiredText(
                encryptionKeyVersion!,
                PersistenceConstants.MaxEncryptionKeyVersionLength,
                nameof(encryptionKeyVersion));
            AccountNumberLastFour = ValidateFixedOrBounded(
                accountNumberLastFour!,
                1,
                PersistenceConstants.MaxAccountNumberLastFourLength,
                nameof(accountNumberLastFour));
        }

        if (routingNumber is not null)
        {
            RoutingNumber = ValidateExactLength(
                routingNumber,
                PersistenceConstants.RoutingNumberLength,
                nameof(routingNumber));
        }

        if (accountType is not null)
        {
            AccountType = NormalizeRequiredText(
                accountType,
                PersistenceConstants.MaxAccountTypeLength,
                nameof(accountType));
        }

        if (accountHolderName is not null)
        {
            AccountHolderName = NormalizeRequiredText(
                accountHolderName,
                PersistenceConstants.MaxAccountHolderNameLength,
                nameof(accountHolderName));
        }

        MarkUpdated(updatedBy, utcNow);
    }

    private static string ValidateFixedOrBounded(string value, int minLength, int maxLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length < minLength || value.Length > maxLength)
        {
            throw new ArgumentException($"Value length must be between {minLength} and {maxLength}.", paramName);
        }

        return value;
    }

    private static string ValidateExactLength(string value, int expectedLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }

        return value;
    }
}
