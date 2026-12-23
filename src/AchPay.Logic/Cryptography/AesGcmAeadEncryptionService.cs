using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;

namespace AchPay.Logic.Cryptography;

public sealed class AesGcmAeadEncryptionService : IAeadEncryptionService
{
    public const int NonceSizeBytes = 12;
    public const int TagSizeBytes = 16;

    private readonly IKeyRingProvider _keyRingProvider;

    public AesGcmAeadEncryptionService(IKeyRingProvider keyRingProvider)
    {
        _keyRingProvider = keyRingProvider ?? throw new ArgumentNullException(nameof(keyRingProvider));
    }

    public async Task<EncryptedPayload> EncryptAsync(
        ReadOnlyMemory<byte> plaintext,
        AeadContext context,
        CancellationToken cancellationToken = default)
    {
        ValidateContext(context);

        using KeyLease keyLease = await _keyRingProvider.GetActiveKeyAsync(cancellationToken).ConfigureAwait(false);
        return EncryptWithKey(plaintext.Span, context, keyLease);
    }

    public async Task<byte[]> DecryptAsync(
        EncryptedPayload payload,
        AeadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.Ciphertext);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload.KeyVersion);
        ValidateContext(context);

        byte[] combined;
        try
        {
            combined = Convert.FromBase64String(payload.Ciphertext);
        }
        catch (FormatException)
        {
            throw new AeadEncryptionException("AEAD decryption failed.");
        }

        if (combined.Length < NonceSizeBytes + TagSizeBytes)
        {
            throw new AeadEncryptionException("AEAD decryption failed.");
        }

        using KeyLease keyLease = await _keyRingProvider.GetKeyAsync(payload.KeyVersion, cancellationToken).ConfigureAwait(false);

        int ciphertextLength = combined.Length - NonceSizeBytes - TagSizeBytes;
        ReadOnlySpan<byte> nonce = combined.AsSpan(0, NonceSizeBytes);
        ReadOnlySpan<byte> ciphertext = combined.AsSpan(NonceSizeBytes, ciphertextLength);
        ReadOnlySpan<byte> tag = combined.AsSpan(NonceSizeBytes + ciphertextLength, TagSizeBytes);
        byte[] plaintext = new byte[ciphertextLength];
        byte[] aad = BuildAad(context, payload.KeyVersion);

        try
        {
            using AesGcm aesGcm = new(keyLease.KeyBytes, TagSizeBytes);
            aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, aad);
            return plaintext;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new AeadEncryptionException("AEAD decryption failed.");
        }
    }

    public async Task<EncryptedPayload> EncryptStringAsync(
        string plaintext,
        AeadContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintext);
        ValidateContext(context);

        byte[] plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            return await EncryptAsync(plaintextBytes, context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async Task<string> DecryptStringAsync(
        EncryptedPayload payload,
        AeadContext context,
        CancellationToken cancellationToken = default)
    {
        byte[] plaintextBytes = await DecryptAsync(payload, context, cancellationToken).ConfigureAwait(false);
        try
        {
            return Encoding.UTF8.GetString(plaintextBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async Task<EncryptedPayload> ReEncryptAsync(
        EncryptedPayload payload,
        AeadContext context,
        CancellationToken cancellationToken = default)
    {
        byte[] plaintextBytes = await DecryptAsync(payload, context, cancellationToken).ConfigureAwait(false);
        try
        {
            return await EncryptAsync(plaintextBytes, context, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintextBytes);
        }
    }

    public async ValueTask<string> GetActiveKeyVersionAsync(CancellationToken cancellationToken = default)
    {
        using KeyLease keyLease = await _keyRingProvider.GetActiveKeyAsync(cancellationToken).ConfigureAwait(false);
        return keyLease.Version;
    }

    private static EncryptedPayload EncryptWithKey(
        ReadOnlySpan<byte> plaintext,
        AeadContext context,
        KeyLease keyLease)
    {
        byte[] combined = new byte[NonceSizeBytes + plaintext.Length + TagSizeBytes];
        Span<byte> nonce = combined.AsSpan(0, NonceSizeBytes);
        Span<byte> ciphertext = combined.AsSpan(NonceSizeBytes, plaintext.Length);
        Span<byte> tag = combined.AsSpan(NonceSizeBytes + plaintext.Length, TagSizeBytes);

        RandomNumberGenerator.Fill(nonce);
        byte[] aad = BuildAad(context, keyLease.Version);

        try
        {
            using AesGcm aesGcm = new(keyLease.KeyBytes, TagSizeBytes);
            aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, aad);
            return new EncryptedPayload(Convert.ToBase64String(combined), keyLease.Version);
        }
        catch (CryptographicException)
        {
            throw new AeadEncryptionException("AEAD encryption failed.");
        }
    }

    private static void ValidateContext(AeadContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.Domain);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.SchemaVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(context.EntityId);

        if (context.Domain.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("AEAD domain must not contain ':'.", nameof(context));
        }

        if (context.SchemaVersion.Contains(':', StringComparison.Ordinal))
        {
            throw new ArgumentException("AEAD schema version must not contain ':'.", nameof(context));
        }
    }

    private static byte[] BuildAad(AeadContext context, string keyVersion)
    {
        return Encoding.UTF8.GetBytes($"{context.Domain}:{context.SchemaVersion}:{context.EntityId}:{keyVersion}");
    }
}
