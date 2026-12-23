using System.Security.Cryptography;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Logic.Cryptography;

namespace AchPay.Logic.Tests;

public sealed class AesGcmAeadEncryptionServiceTests
{
    private static EnvironmentKeyRingProvider CreateProvider(string activeVersion, params (string Version, byte[] Key)[] keys)
    {
        string serialized = string.Join(',', keys.Select(k => $"{k.Version}:{Convert.ToBase64String(k.Key)}"));
        return new EnvironmentKeyRingProvider(new AeadEncryptionOptions
        {
            ActiveKeyVersion = activeVersion,
            Keys = serialized
        });
    }

    [Fact]
    public async Task EncryptAndDecryptString_RoundTripsWithUniqueNonces()
    {
        using EnvironmentKeyRingProvider provider = CreateProvider("v1", ("v1", RandomNumberGenerator.GetBytes(32)));
        AesGcmAeadEncryptionService service = new(provider);
        AeadContext context = new(AeadDomains.AchAccountToken, Guid.NewGuid().ToString("D"));
        const string plaintext = "0123456789012345";

        EncryptedPayload first = await service.EncryptStringAsync(plaintext, context);
        EncryptedPayload second = await service.EncryptStringAsync(plaintext, context);

        Assert.Equal("v1", first.KeyVersion);
        Assert.NotEqual(first.Ciphertext, second.Ciphertext);
        Assert.Equal(plaintext, await service.DecryptStringAsync(first, context));
        Assert.Equal(plaintext, await service.DecryptStringAsync(second, context));
    }

    [Fact]
    public async Task EncryptAndDecryptBytes_RoundTripsEmptyAndBinaryData()
    {
        using EnvironmentKeyRingProvider provider = CreateProvider("v1", ("v1", RandomNumberGenerator.GetBytes(32)));
        AesGcmAeadEncryptionService service = new(provider);
        AeadContext context = new(AeadDomains.AchGeneratedFileContent, Guid.NewGuid().ToString("D"));
        byte[] data = RandomNumberGenerator.GetBytes(512);

        EncryptedPayload encryptedEmpty = await service.EncryptAsync(ReadOnlyMemory<byte>.Empty, context);
        byte[] decryptedEmpty = await service.DecryptAsync(encryptedEmpty, context);
        Assert.Empty(decryptedEmpty);

        EncryptedPayload encrypted = await service.EncryptAsync(data, context);
        byte[] decrypted = await service.DecryptAsync(encrypted, context);
        Assert.Equal(data, decrypted);
    }

    [Fact]
    public async Task KeyRotation_DecryptsOldVersionAndReEncryptsWithActiveKey()
    {
        byte[] keyV1 = RandomNumberGenerator.GetBytes(32);
        byte[] keyV2 = RandomNumberGenerator.GetBytes(32);
        AeadContext context = new(AeadDomains.AchWebhookSecret, "sub-123");
        const string secret = "whsec_test_rotation_secret";

        EncryptedPayload oldPayload;
        using (EnvironmentKeyRingProvider oldProvider = CreateProvider("v1", ("v1", keyV1)))
        {
            AesGcmAeadEncryptionService oldService = new(oldProvider);
            oldPayload = await oldService.EncryptStringAsync(secret, context);
            Assert.Equal("v1", oldPayload.KeyVersion);
        }

        using EnvironmentKeyRingProvider rotatedProvider = CreateProvider("v2", ("v1", keyV1), ("v2", keyV2));
        AesGcmAeadEncryptionService rotatedService = new(rotatedProvider);

        Assert.Equal("v2", await rotatedService.GetActiveKeyVersionAsync());
        Assert.Equal(secret, await rotatedService.DecryptStringAsync(oldPayload, context));

        EncryptedPayload newPayload = await rotatedService.ReEncryptAsync(oldPayload, context);
        Assert.Equal("v2", newPayload.KeyVersion);
        Assert.NotEqual(oldPayload.Ciphertext, newPayload.Ciphertext);
        Assert.Equal(secret, await rotatedService.DecryptStringAsync(newPayload, context));
    }

    [Fact]
    public async Task TamperedCiphertextNonceOrTag_ThrowsSanitizedException()
    {
        using EnvironmentKeyRingProvider provider = CreateProvider("v1", ("v1", RandomNumberGenerator.GetBytes(32)));
        AesGcmAeadEncryptionService service = new(provider);
        AeadContext context = new(AeadDomains.AchNocCorrectedData, "noc-1");
        const string secret = "SENSITIVE_NOC_VALUE";

        EncryptedPayload encrypted = await service.EncryptStringAsync(secret, context);
        byte[] raw = Convert.FromBase64String(encrypted.Ciphertext);

        // Flip nonce byte
        byte[] badNonce = raw.ToArray();
        badNonce[0] ^= 0xFF;
        AeadEncryptionException nonceEx = await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted with { Ciphertext = Convert.ToBase64String(badNonce) }, context));
        Assert.DoesNotContain(secret, nonceEx.Message, StringComparison.Ordinal);

        // Flip ciphertext byte
        byte[] badCipher = raw.ToArray();
        badCipher[AesGcmAeadEncryptionService.NonceSizeBytes] ^= 0xFF;
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted with { Ciphertext = Convert.ToBase64String(badCipher) }, context));

        // Flip tag byte
        byte[] badTag = raw.ToArray();
        badTag[^1] ^= 0xFF;
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted with { Ciphertext = Convert.ToBase64String(badTag) }, context));
    }

    [Fact]
    public async Task AadMismatch_DomainEntityIdSchemaVersionOrKeyVersion_FailsDecryption()
    {
        byte[] key = RandomNumberGenerator.GetBytes(32);
        using EnvironmentKeyRingProvider provider = CreateProvider("v1", ("v1", key), ("v2", key));
        AesGcmAeadEncryptionService service = new(provider);
        AeadContext context = new(AeadDomains.AchAccountToken, "token-1", "v1");

        EncryptedPayload encrypted = await service.EncryptStringAsync("1234567890", context);

        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted, context with { Domain = AeadDomains.AchWebhookSecret }));
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted, context with { EntityId = "token-2" }));
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted, context with { SchemaVersion = "v2" }));
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            service.DecryptStringAsync(encrypted with { KeyVersion = "v2" }, context));
    }

    [Theory]
    [InlineData("Domain:WithColon", "v1", "id-1")]
    [InlineData("AchAccountToken", "v1:bad", "id-1")]
    public async Task InvalidAadDelimiter_ThrowsArgumentException(string domain, string schemaVersion, string entityId)
    {
        using EnvironmentKeyRingProvider provider = CreateProvider("v1", ("v1", RandomNumberGenerator.GetBytes(32)));
        AesGcmAeadEncryptionService service = new(provider);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.EncryptStringAsync("payload", new AeadContext(domain, entityId, schemaVersion)));
    }
}
