using System.Security.Cryptography;

namespace AchPay.Abstractions.Cryptography;

public sealed class KeyLease : IDisposable
{
    private readonly byte[] _keyBytes;
    private bool _disposed;

    public KeyLease(string version, ReadOnlySpan<byte> keyBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (keyBytes.IsEmpty)
        {
            throw new ArgumentException("Key bytes must not be empty.", nameof(keyBytes));
        }

        Version = version;
        _keyBytes = keyBytes.ToArray();
    }

    public string Version { get; }

    public ReadOnlySpan<byte> KeyBytes
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _keyBytes;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(_keyBytes);
        _disposed = true;
    }
}
