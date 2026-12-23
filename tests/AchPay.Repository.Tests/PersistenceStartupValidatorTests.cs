using AchPay.Repository.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AchPay.Repository.Tests;

public sealed class PersistenceStartupValidatorTests
{
    [Fact]
    public async Task StartAsync_ProductionWithApplyMigrationsOnStartup_Throws()
    {
        PersistenceStartupValidator validator = CreateValidator(
            Environments.Production,
            new PersistenceOptions
            {
                ConnectionString = "Server=prod-sql;Database=AchPay;Encrypt=true;",
                ApplyMigrationsOnStartup = true
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_ProductionWithMissingConnectionString_Throws()
    {
        PersistenceStartupValidator validator = CreateValidator(
            Environments.Production,
            new PersistenceOptions
            {
                ConnectionString = "",
                ApplyMigrationsOnStartup = false
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("QA")]
    public async Task StartAsync_NonProductionWithoutConnectionStringAndAutoMigrateDisabled_Succeeds(string environmentName)
    {
        PersistenceStartupValidator validator = CreateValidator(
            environmentName,
            new PersistenceOptions
            {
                ConnectionString = "",
                ApplyMigrationsOnStartup = false
            });

        await validator.StartAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StartAsync_NonProductionAutoMigrateWithoutConnectionString_Throws()
    {
        PersistenceStartupValidator validator = CreateValidator(
            Environments.Development,
            new PersistenceOptions
            {
                ConnectionString = "",
                ApplyMigrationsOnStartup = true
            });

        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.StartAsync(CancellationToken.None));
    }

    private static PersistenceStartupValidator CreateValidator(string environmentName, PersistenceOptions options)
    {
        ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        IServiceScopeFactory scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

        return new PersistenceStartupValidator(
            Options.Create(options),
            new StubHostEnvironment(environmentName),
            scopeFactory,
            NullLogger<PersistenceStartupValidator>.Instance);
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "AchPay.Repository.Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
