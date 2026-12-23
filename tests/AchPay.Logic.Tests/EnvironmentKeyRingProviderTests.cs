using System.Security.Cryptography;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Logic.Cryptography;

namespace AchPay.Logic.Tests;

public sealed class EnvironmentKeyRingProviderTests
{
    private static string GenerateBase64Key(int lengthBytes = 32) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(lengthBytes));

    [Fact]
    public async Task ValidKeyRing_ReturnsActiveAndHistoricalKeyLeases()
    {
        byte[] keyV1 = RandomNumberGenerator.GetBytes(32);
        byte[] keyV2 = RandomNumberGenerator.GetBytes(32);
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v2",
            Keys = $"v1:{Convert.ToBase64String(keyV1)},v2:{Convert.ToBase64String(keyV2)}"
        };

        using EnvironmentKeyRingProvider provider = new(options);
        await provider.ValidateAsync();

        using KeyLease active = await provider.GetActiveKeyAsync();
        Assert.Equal("v2", active.Version);
        Assert.True(active.KeyBytes.SequenceEqual(keyV2));

        using KeyLease historical = await provider.GetKeyAsync("v1");
        Assert.Equal("v1", historical.Version);
        Assert.True(historical.KeyBytes.SequenceEqual(keyV1));
    }

    [Fact]
    public async Task KeyLease_Dispose_ZerosKeyBytesAndThrowsOnAccess()
    {
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{GenerateBase64Key()}"
        };

        using EnvironmentKeyRingProvider provider = new(options);
        KeyLease lease = await provider.GetActiveKeyAsync();
        lease.Dispose();

        Assert.Throws<ObjectDisposedException>(() => _ = lease.KeyBytes.Length);
    }

    [Theory]
    [InlineData("", "v1:placeholder")]
    [InlineData("   ", "v1:placeholder")]
    [InlineData("bad version!", "v1:placeholder")]
    public void InvalidActiveKeyVersion_ThrowsAeadEncryptionException(string activeVersion, string keys)
    {
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = activeVersion,
            Keys = keys
        };

        Assert.Throws<AeadEncryptionException>(() => new EnvironmentKeyRingProvider(options));
    }

    [Fact]
    public void BlankKeys_ThrowsAeadEncryptionException()
    {
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v1",
            Keys = "   "
        };

        Assert.Throws<AeadEncryptionException>(() => new EnvironmentKeyRingProvider(options));
    }

    [Fact]
    public void WrongKeyLength_ThrowsSanitizedExceptionWithoutLeakingKey()
    {
        string shortBase64Key = GenerateBase64Key(16);
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{shortBase64Key}"
        };

        AeadEncryptionException ex = Assert.Throws<AeadEncryptionException>(() => new EnvironmentKeyRingProvider(options));
        Assert.DoesNotContain(shortBase64Key, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidBase64_ThrowsSanitizedExceptionWithoutLeakingValue()
    {
        const string badSecret = "not-valid-base64!!!@@@";
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{badSecret}"
        };

        AeadEncryptionException ex = Assert.Throws<AeadEncryptionException>(() => new EnvironmentKeyRingProvider(options));
        Assert.DoesNotContain(badSecret, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateKeyVersion_ThrowsAeadEncryptionException()
    {
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{GenerateBase64Key()},v1:{GenerateBase64Key()}"
        };

        Assert.Throws<AeadEncryptionException>(() => new EnvironmentKeyRingProvider(options));
    }

    [Fact]
    public void MissingActiveKeyVersionInKeyRing_ThrowsAeadEncryptionException()
    {
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v2",
            Keys = $"v1:{GenerateBase64Key()}"
        };

        Assert.Throws<AeadEncryptionException>(() => new EnvironmentKeyRingProvider(options));
    }

    [Fact]
    public async Task UnknownKeyVersionLookup_ThrowsAeadEncryptionException()
    {
        AeadEncryptionOptions options = new()
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{GenerateBase64Key()}"
        };

        using EnvironmentKeyRingProvider provider = new(options);
        await Assert.ThrowsAsync<AeadEncryptionException>(() => provider.GetKeyAsync("v99").AsTask());
    }
}
