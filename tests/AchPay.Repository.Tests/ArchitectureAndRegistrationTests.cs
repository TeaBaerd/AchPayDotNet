using System.Reflection;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Transmissions;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.DependencyInjection;
using AchPay.Repository.DependencyInjection;
using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

public sealed class ArchitectureAndRegistrationTests
{
    private static readonly string[] RequiredAuditColumns =
    [
        "CreatedAt",
        "CreatedBy",
        "UpdatedAt",
        "UpdatedBy",
        "RemovedAt",
        "RemovedBy"
    ];

    [Fact]
    public void AddAchPayRepository_RegistersPersistenceServices()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["ConnectionStrings:AchPay"] = "Server=localhost;Database=AchPayUnit;Integrated Security=true;TrustServerCertificate=true;",
                ["Encryption:ActiveKeyVersion"] = "v1",
                ["Encryption:Keys"] = $"v1:{Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))}"
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        IServiceCollection returned = services.AddAchPayRepository(configuration);

        Assert.Same(services, returned);

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<AchPayDbContext>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IKeysetCursorCodec>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITraceSequenceAllocator>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAdvisoryLockProvider>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDistributedLockStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAccountTokenRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchFileHeaderTemplateRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchBatchHeaderTemplateRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchVelocityLimitRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchFileEncryptedBlobStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchFileRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchTransmissionRepository>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchInboundRepository>());
    }

    [Fact]
    public void AddAchPayLogic_RegistersBusinessRuleCalendarAndVelocityServices()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["ConnectionStrings:AchPay"] = "Server=localhost;Database=AchPayUnit;Integrated Security=true;TrustServerCertificate=true;",
                ["Encryption:ActiveKeyVersion"] = "v1",
                ["Encryption:Keys"] = $"v1:{Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))}"
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAchPayRepository(configuration);
        services.AddAchPayLogic(configuration);

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IFederalReserveBankingCalendar>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INachaBusinessRulesValidator>());
        IAccountComplianceHoldChecker holdChecker = scope.ServiceProvider.GetRequiredService<IAccountComplianceHoldChecker>();
        Assert.NotNull(holdChecker);
        Assert.Equal("RepositoryAccountComplianceHoldChecker", holdChecker.GetType().Name);
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<INachaInboundFileParser>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchInboundService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchVelocityLimitService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPreBatchValidationService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchFileContentStore>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchFileGenerationService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IDistributedLockManager>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IOdfiTransport>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchTransmissionService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAchTransmissionSchedulerOrchestrator>());
    }

    [Fact]
    public void RepositoryTypes_RemainEncapsulated()
    {
        Assert.False(typeof(AchPayDbContext).IsPublic);

        Type[] entityTypes = typeof(AchPayDbContext).Assembly
            .GetTypes()
            .Where(static t => typeof(AuditableEntity).IsAssignableFrom(t) && !t.IsAbstract)
            .ToArray();

        Assert.NotEmpty(entityTypes);
        Assert.All(entityTypes, static type => Assert.False(type.IsPublic));
    }

    [Fact]
    public void DbContextModel_FollowsSchemaAuditSoftDeleteAndMigrationConventions()
    {
        DbContextOptions<AchPayDbContext> options = new DbContextOptionsBuilder<AchPayDbContext>()
            .UseSqlServer("Server=localhost;Database=AchPayModelCheck;Integrated Security=true;TrustServerCertificate=true;")
            .Options;

        using AchPayDbContext dbContext = new(options);

        Assert.False(dbContext.Database.HasPendingModelChanges());

        IEntityType[] entityTypes = dbContext.Model.GetEntityTypes().ToArray();
        Assert.NotEmpty(entityTypes);

        foreach (IEntityType entityType in entityTypes)
        {
            Assert.Equal("dbo", entityType.GetSchema());
            Assert.NotNull(entityType.GetDeclaredQueryFilters().FirstOrDefault());

            foreach (string columnName in RequiredAuditColumns)
            {
                IProperty? property = entityType.FindProperty(columnName);
                Assert.NotNull(property);

                if (columnName.EndsWith("At", StringComparison.Ordinal))
                {
                    Assert.Equal("datetimeoffset(7)", property.GetColumnType());
                }
                else
                {
                    Assert.Equal("nvarchar(50)", property.GetColumnType());
                }
            }

            IProperty? rowVersion = entityType.FindProperty("RowVersion");
            Assert.NotNull(rowVersion);
            Assert.True(rowVersion.IsConcurrencyToken);
        }

        ISequence? traceSequence = dbContext.Model.FindSequence(PersistenceConstants.TraceNumberSequenceName, PersistenceConstants.Schema);
        Assert.NotNull(traceSequence);
        Assert.Equal(1L, traceSequence.MinValue);
        Assert.Equal(PersistenceConstants.MaxTraceSequenceValue, traceSequence.MaxValue);
        Assert.False(traceSequence.IsCyclic);
    }

    [Fact]
    public void AbstractionsAssembly_HasNoAspNetCoreOrEfCoreDependencies()
    {
        Assembly abstractions = typeof(IAeadEncryptionService).Assembly;
        string[] referencedNames = abstractions.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain(referencedNames, static n => n.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n.StartsWith("AchPay.", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LogicAssembly_DoesNotReferenceRepositoryOrApi()
    {
        Assembly logic = typeof(LogicServiceCollectionExtensions).Assembly;
        string[] referencedNames = logic.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Repository", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Api", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RepositoryAssembly_DoesNotReferenceLogicOrApi()
    {
        Assembly repository = typeof(RepositoryServiceCollectionExtensions).Assembly;
        string[] referencedNames = repository.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Logic", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Api", StringComparison.OrdinalIgnoreCase));
    }
}
