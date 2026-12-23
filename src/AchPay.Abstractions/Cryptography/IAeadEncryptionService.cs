namespace AchPay.Abstractions.Cryptography;

public interface IAeadEncryptionService
{
    Task<EncryptedPayload> EncryptAsync(
        ReadOnlyMemory<byte> plaintext,
        AeadContext context,
        CancellationToken cancellationToken = default);

    Task<byte[]> DecryptAsync(
        EncryptedPayload payload,
        AeadContext context,
        CancellationToken cancellationToken = default);

    Task<EncryptedPayload> EncryptStringAsync(
        string plaintext,
        AeadContext context,
        CancellationToken cancellationToken = default);

    Task<string> DecryptStringAsync(
        EncryptedPayload payload,
        AeadContext context,
        CancellationToken cancellationToken = default);

    Task<EncryptedPayload> ReEncryptAsync(
        EncryptedPayload payload,
        AeadContext context,
        CancellationToken cancellationToken = default);

    ValueTask<string> GetActiveKeyVersionAsync(CancellationToken cancellationToken = default);
}
