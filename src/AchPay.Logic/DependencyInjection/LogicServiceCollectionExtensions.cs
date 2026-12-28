using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.AccountTokens;
using AchPay.Logic.Calendar;
using AchPay.Logic.Compliance;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Files;
using AchPay.Logic.Payments;
using AchPay.Logic.Templates;
using AchPay.Logic.Validation;
using AchPay.Logic.VelocityLimits;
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
        services.Configure<AchCalendarOptions>(options =>
        {
            IConfigurationSection section = configuration.GetSection(AchCalendarOptions.SectionName);
            section.Bind(options);
            // ConfigurationBinder appends to pre-populated collections; replace explicitly when configured.
            IConfigurationSection cutoffsSection = section.GetSection(nameof(AchCalendarOptions.SameDayCutoffs));
            if (cutoffsSection.Exists())
            {
                options.SameDayCutoffs = cutoffsSection.Get<List<string>>() ?? [];
            }

            IConfigurationSection extraHolidaysSection = section.GetSection(nameof(AchCalendarOptions.ExtraHolidays));
            if (extraHolidaysSection.Exists())
            {
                options.ExtraHolidays = extraHolidaysSection.Get<List<string>>() ?? [];
            }
        });
        services.Configure<AchVelocityLimitOptions>(configuration.GetSection(AchVelocityLimitOptions.SectionName));
        services.Configure<AchBusinessRulesOptions>(configuration.GetSection(AchBusinessRulesOptions.SectionName));
        services.Configure<AchFileGenerationOptions>(configuration.GetSection(AchFileGenerationOptions.SectionName));
        services.TryAddSingleton<IKeyRingProvider, EnvironmentKeyRingProvider>();
        services.TryAddSingleton<IAeadEncryptionService, AesGcmAeadEncryptionService>();
        services.TryAddSingleton<IFederalReserveBankingCalendar, FederalReserveBankingCalendar>();
        services.TryAddSingleton<INachaBusinessRulesValidator, NachaBusinessRulesValidator>();
        services.TryAddScoped<IAccountComplianceHoldChecker, NoOpAccountComplianceHoldChecker>();
        services.TryAddScoped<IAchVelocityLimitService, AchVelocityLimitService>();
        services.TryAddScoped<IAccountTokenService, AccountTokenService>();
        services.TryAddScoped<IAchFileHeaderTemplateService, AchFileHeaderTemplateService>();
        services.TryAddScoped<IAchBatchHeaderTemplateService, AchBatchHeaderTemplateService>();
        services.TryAddSingleton<IAchPaymentStateMachine, AchPaymentStateMachine>();
        services.TryAddScoped<IAchPaymentService, AchPaymentService>();
        services.TryAddScoped<IPreBatchValidationService, PreBatchValidationService>();
        services.TryAddScoped<IAchFileContentStore, EncryptedAchFileContentStore>();
        services.TryAddScoped<IAchFileGenerationService, AchFileGenerationService>();
        services.AddHostedService<EncryptionStartupValidator>();
        services.AddHostedService<AchCalendarStartupValidator>();
        services.AddHostedService<AchVelocityLimitStartupValidator>();
        services.AddHostedService<AchFileGenerationStartupValidator>();

        return services;
    }
}
