namespace AchPay.Abstractions.AccountTokens;

public static class AccountTokenLimits
{
    public const int MinAccountNumberLength = 1;
    public const int MaxAccountNumberLength = 17;
    public const int RoutingNumberLength = 9;
    public const int MaxAccountHolderNameLength = 22;
    public const int MaxBulkCreateCount = 100;
    public const int MaxBulkDeleteCount = 100;
    public const int MaxReEncryptionBatchSize = 500;
}
