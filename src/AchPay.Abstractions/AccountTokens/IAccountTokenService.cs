namespace AchPay.Abstractions.AccountTokens;

public interface IAccountTokenService
{
    Task<IReadOnlyList<Guid>> CreateBulkAsync(
        IReadOnlyList<CreateAccountTokenInput> inputs,
        string clientId,
        CancellationToken cancellationToken = default);

    Task SoftDeleteBulkAsync(
        IReadOnlyList<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AccountTokenSummary> SearchAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<DecryptedAccountToken> ResolveDecryptedAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default);

    Task<AccountTokenReEncryptionResult> ReEncryptStaleTokensAsync(
        int batchSize,
        string actor,
        CancellationToken cancellationToken = default);
}
