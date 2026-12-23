using AchPay.Repository.DependencyInjection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;

namespace AchPay.Repository.Tests;

[CollectionDefinition("SqlServer")]
public sealed class SqlServerFixtureDefinition : ICollectionFixture<SqlServerTestFixture>
{
}

public sealed class SqlServerTestFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }

    public async Task<string> CreateIsolatedDatabaseAsync(CancellationToken cancellationToken = default)
    {
        string databaseName = $"AchPayTest_{Guid.NewGuid():N}";
        string masterConnectionString = _container.GetConnectionString();

        await using SqlConnection connection = new(masterConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using SqlCommand command = connection.CreateCommand();
#pragma warning disable CA2100
        command.CommandText = $"CREATE DATABASE [{databaseName}];";
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(cancellationToken);

        SqlConnectionStringBuilder builder = new(masterConnectionString)
        {
            InitialCatalog = databaseName
        };

        return builder.ConnectionString;
    }

    public static ServiceProvider BuildServiceProvider(string connectionString)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Persistence:ConnectionString"] = connectionString,
                ["Persistence:EnableRetryOnFailure"] = "false"
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAchPayRepository(configuration);
        return services.BuildServiceProvider();
    }

    public async Task<string> CreateMigratedDatabaseAsync(CancellationToken cancellationToken = default)
    {
        string connectionString = await CreateIsolatedDatabaseAsync(cancellationToken);
        await using ServiceProvider provider = BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        AchPayDbContext dbContext = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
        await dbContext.Database.MigrateAsync(cancellationToken);
        return connectionString;
    }
}
