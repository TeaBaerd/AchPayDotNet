using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AchPay.Repository;

internal sealed class AchPayDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AchPayDbContext>
{
    private const string ConnectionStringEnvVar = "ACHPAY_MIGRATIONS_CONNECTION_STRING";
    private const string OfflineDesignTimeConnectionString =
        "Server=localhost;Database=AchPayDesignTime;Integrated Security=true;TrustServerCertificate=true;";

    public AchPayDbContext CreateDbContext(string[] args)
    {
        string? configured = Environment.GetEnvironmentVariable(ConnectionStringEnvVar);
        string connectionString = string.IsNullOrWhiteSpace(configured)
            ? OfflineDesignTimeConnectionString
            : configured;

        DbContextOptionsBuilder<AchPayDbContext> builder = new();
        builder
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .UseSqlServer(connectionString, sql =>
            {
                sql.MigrationsHistoryTable(PersistenceConstants.MigrationsHistoryTable, PersistenceConstants.Schema);
            });

        return new AchPayDbContext(builder.Options);
    }
}
