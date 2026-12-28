using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Logic.AccountTokens;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Payments;
using AchPay.Logic.Templates;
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
        services.TryAddScoped<IAccountTokenService, AccountTokenService>();
        services.TryAddScoped<IAchFileHeaderTemplateService, AchFileHeaderTemplateService>();
        services.TryAddScoped<IAchBatchHeaderTemplateService, AchBatchHeaderTemplateService>();
        services.TryAddSingleton<IAchPaymentStateMachine, AchPaymentStateMachine>();
        services.TryAddScoped<IAchPaymentService, AchPaymentService>();
        services.AddHostedService<EncryptionStartupValidator>();

        return services;
    }
}
