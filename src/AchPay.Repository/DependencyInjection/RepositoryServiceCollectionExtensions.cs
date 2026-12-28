using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Transmissions;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Repository.Concurrency;
using AchPay.Repository.Configuration;
using AchPay.Repository.HealthChecks;
using AchPay.Repository.Interceptors;
using AchPay.Repository.Pagination;
using AchPay.Repository.Repositories;
using AchPay.Repository.Sequences;
using AchPay.Repository.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.DependencyInjection;

public static class RepositoryServiceCollectionExtensions
{
    private const string DefaultConnectionStringName = "AchPay";

    public static IServiceCollection AddAchPayRepository(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<UtcAuditSaveChangesInterceptor>();
        services.TryAddSingleton<IKeysetCursorCodec, KeysetCursorCodec>();

        services.Configure<PersistenceOptions>(options =>
        {
            configuration.GetSection(PersistenceOptions.SectionName).Bind(options);
            if (string.IsNullOrWhiteSpace(options.ConnectionString))
            {
                options.ConnectionString = configuration.GetConnectionString(DefaultConnectionStringName) ?? string.Empty;
            }
        });

        services.AddDbContext<AchPayDbContext>((serviceProvider, dbOptions) =>
        {
            PersistenceOptions persistence = serviceProvider.GetRequiredService<IOptions<PersistenceOptions>>().Value;
            UtcAuditSaveChangesInterceptor utcInterceptor = serviceProvider.GetRequiredService<UtcAuditSaveChangesInterceptor>();

            dbOptions
                .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                .AddInterceptors(utcInterceptor);

            dbOptions.UseSqlServer(
                string.IsNullOrWhiteSpace(persistence.ConnectionString) ? null : persistence.ConnectionString,
                sql =>
                {
                    sql.CommandTimeout(Math.Max(1, persistence.CommandTimeoutSeconds));
                    sql.MigrationsHistoryTable(PersistenceConstants.MigrationsHistoryTable, PersistenceConstants.Schema);

                    if (persistence.EnableRetryOnFailure && persistence.MaxRetryCount > 0)
                    {
                        sql.EnableRetryOnFailure(
                            persistence.MaxRetryCount,
                            TimeSpan.FromSeconds(Math.Max(1, persistence.MaxRetryDelaySeconds)),
                            errorNumbersToAdd: null);
                    }
                });
        });

        services.Configure<FileStorageOptions>(configuration.GetSection(FileStorageOptions.SectionName));

        services.TryAddScoped<ITraceSequenceAllocator, SqlServerTraceSequenceAllocator>();
        services.TryAddScoped<IAdvisoryLockProvider, SqlServerAdvisoryLockProvider>();
        services.TryAddScoped<IDistributedLockStore, SqlServerDistributedLockStore>();
        services.TryAddScoped<IAccountTokenRepository, SqlServerAccountTokenRepository>();
        services.TryAddScoped<IAchFileHeaderTemplateRepository, SqlServerAchFileHeaderTemplateRepository>();
        services.TryAddScoped<IAchBatchHeaderTemplateRepository, SqlServerAchBatchHeaderTemplateRepository>();
        services.TryAddScoped<IAchPaymentRepository, SqlServerAchPaymentRepository>();
        services.TryAddScoped<IAchVelocityLimitRepository, SqlServerAchVelocityLimitRepository>();
        services.TryAddScoped<IAchFileRepository, SqlServerAchFileRepository>();
        services.TryAddScoped<IAchTransmissionRepository, SqlServerAchTransmissionRepository>();
        services.TryAddScoped<IAchInboundRepository, SqlServerAchInboundRepository>();
        services.TryAddSingleton<IAzureBlobObjectClient, AzureSdkBlobObjectClient>();
        services.TryAddScoped<IAchFileEncryptedBlobStore>(serviceProvider =>
        {
            FileStorageOptions storageOptions = serviceProvider.GetRequiredService<IOptions<FileStorageOptions>>().Value;
            string provider = storageOptions.Provider?.Trim() ?? string.Empty;
            if (string.Equals(provider, AchFileGenerationConstants.StorageProviderAzureBlob, StringComparison.OrdinalIgnoreCase))
            {
                return ActivatorUtilities.CreateInstance<AzureBlobAchFileEncryptedBlobStore>(serviceProvider);
            }

            return ActivatorUtilities.CreateInstance<SqlServerAchFileEncryptedBlobStore>(serviceProvider);
        });
        services.AddHostedService<PersistenceStartupValidator>();
        services.AddHostedService<FileStorageStartupValidator>();

        return services;
    }

    public static IHealthChecksBuilder AddAchPayRepositoryHealthChecks(this IHealthChecksBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.AddCheck<SqlServerReadinessHealthCheck>("sqlserver", tags: ["ready"]);
    }
}
