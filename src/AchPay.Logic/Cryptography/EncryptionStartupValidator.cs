using AchPay.Abstractions.Cryptography;
using Microsoft.Extensions.Hosting;

namespace AchPay.Logic.Cryptography;

public sealed class EncryptionStartupValidator : IHostedService
{
    private readonly IKeyRingProvider _keyRingProvider;

    public EncryptionStartupValidator(IKeyRingProvider keyRingProvider)
    {
        _keyRingProvider = keyRingProvider ?? throw new ArgumentNullException(nameof(keyRingProvider));
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _keyRingProvider.ValidateAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}
