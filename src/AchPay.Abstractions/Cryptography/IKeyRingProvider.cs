namespace AchPay.Abstractions.Cryptography;

public interface IKeyRingProvider
{
    ValueTask<KeyLease> GetActiveKeyAsync(CancellationToken cancellationToken = default);

    ValueTask<KeyLease> GetKeyAsync(string keyVersion, CancellationToken cancellationToken = default);

    ValueTask ValidateAsync(CancellationToken cancellationToken = default);
}
