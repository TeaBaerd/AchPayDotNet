using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Cryptography;

public sealed partial class EnvironmentKeyRingProvider : IKeyRingProvider, IDisposable
{
    private const int RequiredKeyLengthBytes = 32;

    private readonly string _activeKeyVersion;
    private readonly Dictionary<string, byte[]> _keysByVersion;
    private bool _disposed;

    public EnvironmentKeyRingProvider(IOptions<AeadEncryptionOptions> options)
        : this(options?.Value ?? throw new ArgumentNullException(nameof(options)))
    {
    }

    public EnvironmentKeyRingProvider(AeadEncryptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _activeKeyVersion = ValidateKeyVersion(options.ActiveKeyVersion, "Active encryption key version is invalid or missing.");
        _keysByVersion = ParseKeys(options.Keys);

        if (!_keysByVersion.ContainsKey(_activeKeyVersion))
        {
            ZeroAllKeys(_keysByVersion);
            throw new AeadEncryptionException($"Active encryption key version '{_activeKeyVersion}' is not present in the configured keyring.");
        }
    }

    public ValueTask<KeyLease> GetActiveKeyAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        return ValueTask.FromResult(new KeyLease(_activeKeyVersion, _keysByVersion[_activeKeyVersion]));
    }

    public ValueTask<KeyLease> GetKeyAsync(string keyVersion, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (string.IsNullOrWhiteSpace(keyVersion) || !KeyVersionPattern().IsMatch(keyVersion))
        {
            throw new AeadEncryptionException("Requested encryption key version is invalid.");
        }

        if (!_keysByVersion.TryGetValue(keyVersion, out byte[]? keyBytes))
        {
            throw new AeadEncryptionException($"Unknown encryption key version: '{keyVersion}'.");
        }

        return ValueTask.FromResult(new KeyLease(keyVersion, keyBytes));
    }

    public ValueTask ValidateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_keysByVersion.Count == 0 || !_keysByVersion.TryGetValue(_activeKeyVersion, out byte[]? activeKey) || activeKey.Length != RequiredKeyLengthBytes)
        {
            throw new AeadEncryptionException("Encryption keyring configuration is invalid.");
        }

        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ZeroAllKeys(_keysByVersion);
        _disposed = true;
    }

    private static string ValidateKeyVersion(string? version, string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(version) || !KeyVersionPattern().IsMatch(version))
        {
            throw new AeadEncryptionException(errorMessage);
        }

        return version;
    }

    private static Dictionary<string, byte[]> ParseKeys(string? configuredKeys)
    {
        if (string.IsNullOrWhiteSpace(configuredKeys))
        {
            throw new AeadEncryptionException("Encryption keys configuration must not be blank.");
        }

        Dictionary<string, byte[]> parsed = new(StringComparer.Ordinal);
        string[] entries = configuredKeys.Split(',', StringSplitOptions.None);

        try
        {
            foreach (string rawEntry in entries)
            {
                string entry = rawEntry.Trim();
                if (entry.Length == 0)
                {
                    throw new AeadEncryptionException("Encryption keys configuration contains an empty entry.");
                }

                int separatorIndex = entry.IndexOf(':', StringComparison.Ordinal);
                if (separatorIndex <= 0 || separatorIndex == entry.Length - 1)
                {
                    throw new AeadEncryptionException("Encryption keys configuration entries must use '<version>:<base64Key>' format.");
                }

                string version = entry[..separatorIndex].Trim();
                string encodedKey = entry[(separatorIndex + 1)..].Trim();

                ValidateKeyVersion(version, "Encryption key version identifier is invalid.");

                if (parsed.ContainsKey(version))
                {
                    throw new AeadEncryptionException($"Duplicate encryption key version configured: '{version}'.");
                }

                if (encodedKey.Length == 0)
                {
                    throw new AeadEncryptionException($"Encryption key value must not be empty for key version: '{version}'.");
                }

                byte[] decoded;
                try
                {
                    decoded = Convert.FromBase64String(encodedKey);
                }
                catch (FormatException)
                {
                    throw new AeadEncryptionException($"Encryption key is not valid Base64 for key version: '{version}'.");
                }

                if (decoded.Length != RequiredKeyLengthBytes)
                {
                    CryptographicOperations.ZeroMemory(decoded);
                    throw new AeadEncryptionException($"Encryption key must be exactly 32 bytes for key version: '{version}'.");
                }

                parsed[version] = decoded;
            }
        }
        catch
        {
            ZeroAllKeys(parsed);
            throw;
        }

        if (parsed.Count == 0)
        {
            throw new AeadEncryptionException("At least one encryption key must be configured.");
        }

        return parsed;
    }

    private static void ZeroAllKeys(Dictionary<string, byte[]> keys)
    {
        foreach (byte[] keyBytes in keys.Values)
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }

        keys.Clear();
    }

    [GeneratedRegex("^[A-Za-z0-9._-]{1,50}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyVersionPattern();
}
