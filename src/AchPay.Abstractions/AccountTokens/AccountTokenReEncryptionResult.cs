namespace AchPay.Abstractions.AccountTokens;

public sealed record AccountTokenReEncryptionResult(
    string TargetKeyVersion,
    int ProcessedCount,
    int ReEncryptedCount,
    int SkippedCount);
