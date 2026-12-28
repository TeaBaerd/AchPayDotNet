namespace AchPay.Abstractions.AccountTokens;

public interface IAccountTokenRepository
{
    Task CreateBulkAsync(
        IReadOnlyList<NewAccountTokenRecord> tokens,
        CancellationToken cancellationToken = default);

    Task<AccountTokenSummary?> FindSummaryAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<bool> TrySoftDeleteBulkAsync(
        IReadOnlyList<Guid> accountTokenIds,
        string clientId,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(
        string activeKeyVersion,
        int batchSize,
        CancellationToken cancellationToken = default);

    Task<bool> TryUpdateEncryptedPayloadAsync(
        Guid accountTokenId,
        string expectedKeyVersion,
        string newAccountNumberEncrypted,
        string newEncryptionKeyVersion,
        string updatedBy,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default);
}
