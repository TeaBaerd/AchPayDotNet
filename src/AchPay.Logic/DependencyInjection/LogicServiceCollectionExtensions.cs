using AchPay.Abstractions.Cryptography;
using AchPay.Logic.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AchPay.Logic.DependencyInjection;

public static class LogicServiceCollectionExtensions
{
    public static IServiceCollection AddAchPayLogic(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.Configure<AeadEncryptionOptions>(configuration.GetSection(AeadEncryptionOptions.SectionName));
        services.TryAddSingleton<IKeyRingProvider, EnvironmentKeyRingProvider>();
        services.TryAddSingleton<IAeadEncryptionService, AesGcmAeadEncryptionService>();
        services.AddHostedService<EncryptionStartupValidator>();

        return services;
    }
}
