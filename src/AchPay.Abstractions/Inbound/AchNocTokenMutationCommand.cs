using AchPay.Abstractions.AccountTokens;

namespace AchPay.Abstractions.Inbound;

public sealed record AchNocTokenMutationCommand(
    Guid AccountTokenId,
    string? NewAccountNumberEncrypted,
    string? NewEncryptionKeyVersion,
    string? NewAccountNumberLastFour,
    string? NewRoutingNumber,
    AccountType? NewAccountType,
    string? NewAccountHolderName);
