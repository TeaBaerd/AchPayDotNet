namespace AchPay.Abstractions.Cryptography;

public interface IEnvelopeKeyProtector
{
    Task<ReadOnlyMemory<byte>> WrapKeyAsync(
        ReadOnlyMemory<byte> dataEncryptionKey,
        string keyIdentifier,
        CancellationToken cancellationToken = default);

    Task<ReadOnlyMemory<byte>> UnwrapKeyAsync(
        ReadOnlyMemory<byte> wrappedKey,
        string keyIdentifier,
        CancellationToken cancellationToken = default);
}
