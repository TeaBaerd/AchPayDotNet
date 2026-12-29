using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Transmissions;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.AccountTokens;
using AchPay.Logic.Calendar;
using AchPay.Logic.Compliance;
using AchPay.Logic.Concurrency;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Files;
using AchPay.Logic.Inbound;
using AchPay.Logic.Payments;
using AchPay.Logic.Templates;
using AchPay.Logic.Transmissions;
using AchPay.Logic.Transmissions.Transports;
using AchPay.Logic.Validation;
using AchPay.Logic.VelocityLimits;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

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
        services.Configure<AchTransmissionOptions>(configuration.GetSection(AchTransmissionOptions.SectionName));
        services.Configure<AchInboundOptions>(configuration.GetSection(AchInboundOptions.SectionName));
        services.TryAddSingleton<IKeyRingProvider, EnvironmentKeyRingProvider>();
        services.TryAddSingleton<IAeadEncryptionService, AesGcmAeadEncryptionService>();
        services.TryAddSingleton<IFederalReserveBankingCalendar, FederalReserveBankingCalendar>();
        services.TryAddSingleton<INachaBusinessRulesValidator, NachaBusinessRulesValidator>();
        services.TryAddSingleton<IDistributedLockManager, DistributedLockManager>();
        services.TryAddSingleton<INachaInboundFileParser, NachaInboundFileParser>();
        services.TryAddScoped<IAccountComplianceHoldChecker, RepositoryAccountComplianceHoldChecker>();
        services.TryAddScoped<IAchInboundService, AchInboundService>();
        services.TryAddScoped<IAchVelocityLimitService, AchVelocityLimitService>();
        services.TryAddScoped<IAccountTokenService, AccountTokenService>();
        services.TryAddScoped<IAchFileHeaderTemplateService, AchFileHeaderTemplateService>();
        services.TryAddScoped<IAchBatchHeaderTemplateService, AchBatchHeaderTemplateService>();
        services.TryAddSingleton<IAchPaymentStateMachine, AchPaymentStateMachine>();
        services.TryAddScoped<IAchPaymentService, AchPaymentService>();
        services.TryAddScoped<IPreBatchValidationService, PreBatchValidationService>();
        services.TryAddScoped<IAchFileContentStore, EncryptedAchFileContentStore>();
        services.TryAddScoped<IAchFileGenerationService, AchFileGenerationService>();

        services.TryAddSingleton<LocalMockOdfiTransport>();
        services.TryAddSingleton<ISftpSessionFactory, SshNetSftpSessionFactory>();
        services.TryAddScoped<SftpOdfiTransport>();

        services.AddHttpClient<BankApiOdfiTransport>((serviceProvider, client) =>
            {
                BankApiOdfiOptions bankApi = serviceProvider.GetRequiredService<IOptions<AchTransmissionOptions>>().Value.BankApi
                    ?? new BankApiOdfiOptions();
                if (Uri.TryCreate(bankApi.BaseUri?.Trim(), UriKind.Absolute, out Uri? baseUri)
                    && AchTransmissionStartupValidator.IsAllowedBankApiUri(baseUri))
                {
                    client.BaseAddress = baseUri;
                }

                // Disable HttpClient's internal timeout so the resilience handler controls per-attempt & total timeouts.
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler()
            .Configure((resilienceOptions, serviceProvider) =>
            {
                BankApiOdfiOptions bankApi = serviceProvider.GetRequiredService<IOptions<AchTransmissionOptions>>().Value.BankApi
                    ?? new BankApiOdfiOptions();
                int timeoutSeconds = Math.Clamp(bankApi.TimeoutSeconds, 1, 300);
                int maxRetries = Math.Clamp(bankApi.MaxTransportRetries, 0, 5);

                TimeSpan attemptTimeout = TimeSpan.FromSeconds(timeoutSeconds);
                resilienceOptions.AttemptTimeout.Timeout = attemptTimeout;
                resilienceOptions.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(timeoutSeconds * Math.Max(2, maxRetries + 1));
                resilienceOptions.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(Math.Max(10, timeoutSeconds * 2));

                if (maxRetries == 0)
                {
                    resilienceOptions.Retry.MaxRetryAttempts = 1;
                    resilienceOptions.Retry.ShouldHandle = static _ => ValueTask.FromResult(false);
                }
                else
                {
                    resilienceOptions.Retry.MaxRetryAttempts = maxRetries;
                }
            });

        services.TryAddScoped<IOdfiTransport>(serviceProvider =>
        {
            AchTransmissionOptions txOptions = serviceProvider.GetRequiredService<IOptions<AchTransmissionOptions>>().Value;
            string transport = txOptions.Transport?.Trim() ?? string.Empty;
            if (string.Equals(transport, AchTransmissionConstants.TransportBankApi, StringComparison.OrdinalIgnoreCase))
            {
                return serviceProvider.GetRequiredService<BankApiOdfiTransport>();
            }

            if (string.Equals(transport, AchTransmissionConstants.TransportSftp, StringComparison.OrdinalIgnoreCase))
            {
                return serviceProvider.GetRequiredService<SftpOdfiTransport>();
            }

            return serviceProvider.GetRequiredService<LocalMockOdfiTransport>();
        });

        services.TryAddScoped<AchTransmissionService>();
        services.TryAddScoped<IAchTransmissionService>(static sp => sp.GetRequiredService<AchTransmissionService>());
        services.TryAddScoped<IAchTransmissionSchedulerOrchestrator>(static sp => sp.GetRequiredService<AchTransmissionService>());

        services.AddHostedService<EncryptionStartupValidator>();
        services.AddHostedService<AchCalendarStartupValidator>();
        services.AddHostedService<AchVelocityLimitStartupValidator>();
        services.AddHostedService<AchFileGenerationStartupValidator>();
        services.AddHostedService<AchTransmissionStartupValidator>();
        services.AddHostedService<AchInboundStartupValidator>();

        return services;
    }
}
