namespace AchPay.Abstractions.AccountTokens;

public sealed record AccountTokenEncryptedRecord(
    Guid Id,
    string AccountNumberEncrypted,
    string EncryptionKeyVersion,
    string AccountNumberLastFour,
    string RoutingNumber,
    AccountType AccountType,
    string AccountHolderName,
    DateTimeOffset CreatedAtUtc,
    string CreatedBy);
