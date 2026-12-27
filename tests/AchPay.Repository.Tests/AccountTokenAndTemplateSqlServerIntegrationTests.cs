using System.Data.Common;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;
using AchPay.Repository.DependencyInjection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed class AccountTokenAndTemplateSqlServerIntegrationTests
{
    private readonly SqlServerTestFixture _fixture;

    public AccountTokenAndTemplateSqlServerIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task IdempotentSqlScript_AppliesTwiceCleanly_OnFreshDatabase()
    {
        string connectionString = await _fixture.CreateIsolatedDatabaseAsync();
        string scriptPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "AchPay.Repository", "Migrations", "Scripts",
            "0002_AddAccountTokensAndHeaderTemplates.sql"));

        Assert.True(File.Exists(scriptPath), $"Expected SQL script at {scriptPath}");
        string script = await File.ReadAllTextAsync(scriptPath);
        string[] batches = script.Split("\nGO", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        await using SqlConnection connection = new(connectionString);
        await connection.OpenAsync();

        // Execute twice to verify idempotency.
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (string batch in batches)
            {
                string trimmed = batch.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                await using SqlCommand command = connection.CreateCommand();
#pragma warning disable CA2100
                command.CommandText = trimmed;
#pragma warning restore CA2100
                await command.ExecuteNonQueryAsync();
            }
        }

        await using SqlCommand checkTables = connection.CreateCommand();
        checkTables.CommandText = """
            SELECT COUNT(*) FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'dbo'
              AND t.name IN (N'AchAccountToken', N'AchFileHeaderTemplate', N'AchBatchHeaderTemplate');
            """;
        object? count = await checkTables.ExecuteScalarAsync();
        Assert.Equal(3, Convert.ToInt32(count, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AccountTokenRepository_ProjectsSummaryWithoutCiphertext_SupportsRotationAndAtomicSoftDelete()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        SqlCaptureInterceptor sqlCapture = new();

        DbContextOptions<AchPayDbContext> options = new DbContextOptionsBuilder<AchPayDbContext>()
            .UseSqlServer(connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(sqlCapture)
            .Options;

        await using AchPayDbContext dbContext = new(options);
        Repositories.SqlServerAccountTokenRepository repo = new(dbContext);

        DateTimeOffset now = new(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
        Guid token1 = Guid.NewGuid();
        Guid token2 = Guid.NewGuid();

        await repo.CreateBulkAsync(
        [
            new NewAccountTokenRecord(token1, "enc-v1-a", "v1", "1234", "021000021", AccountType.Checking, "Alice Example", now, "client-a"),
            new NewAccountTokenRecord(token2, "enc-v1-b", "v1", "5678", "021000021", AccountType.Savings, "Bob Example", now, "client-b")
        ]);

        sqlCapture.Clear();
        AccountTokenSummary? summary = await repo.FindSummaryAsync(token1, "client-a");
        Assert.NotNull(summary);
        Assert.Equal("1234", summary.AccountNumberLastFour);
        Assert.Equal(AccountType.Checking, summary.AccountType);

        // Verify projected query SQL never requests encrypted columns.
        string executedSql = string.Join("\n", sqlCapture.Commands);
        Assert.DoesNotContain("AccountNumberEncrypted", executedSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EncryptionKeyVersion", executedSql, StringComparison.OrdinalIgnoreCase);

        // Cross-client summary and encrypted lookups return null.
        Assert.Null(await repo.FindSummaryAsync(token1, "client-b"));
        Assert.Null(await repo.FindEncryptedAsync(token1, "client-b"));

        // Key rotation updates v1 -> v2.
        IReadOnlyList<AccountTokenEncryptedRecord> stale = await repo.GetTokensNotEncryptedWithKeyVersionAsync("v2", 10);
        Assert.Equal(2, stale.Count);
        Assert.True(await repo.TryUpdateEncryptedPayloadAsync(token1, "v1", "enc-v2-a", "v2", "rotator", now.AddMinutes(1)));
        Assert.False(await repo.TryUpdateEncryptedPayloadAsync(token1, "v1", "enc-v2-stale", "v2", "rotator", now.AddMinutes(2)));

        AccountTokenEncryptedRecord? rotated = await repo.FindEncryptedAsync(token1, "client-a");
        Assert.NotNull(rotated);
        Assert.Equal("v2", rotated.EncryptionKeyVersion);
        Assert.Equal("enc-v2-a", rotated.AccountNumberEncrypted);

        // Atomic bulk soft delete fails when any ID is cross-client.
        Assert.False(await repo.TrySoftDeleteBulkAsync([token1, token2], "client-a", now.AddMinutes(5)));
        Assert.NotNull(await repo.FindSummaryAsync(token1, "client-a"));

        // Owned bulk soft delete succeeds and hides row from default active queries.
        Assert.True(await repo.TrySoftDeleteBulkAsync([token1], "client-a", now.AddMinutes(5)));
        Assert.Null(await repo.FindSummaryAsync(token1, "client-a"));
    }

    [Fact]
    public async Task HeaderTemplateRepositories_PreserveLeadingSpacesAndZeroes_AndEnforceConstraintsAndPagination()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        IAchFileHeaderTemplateRepository fileRepo = scope.ServiceProvider.GetRequiredService<IAchFileHeaderTemplateRepository>();
        IAchBatchHeaderTemplateRepository batchRepo = scope.ServiceProvider.GetRequiredService<IAchBatchHeaderTemplateRepository>();

        DateTimeOffset t0 = new(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);
        Guid file1 = Guid.NewGuid();
        Guid file2 = Guid.NewGuid();

        await fileRepo.CreateAsync(new AchFileHeaderTemplateRecord(
            file1, " 021000021", "0123456789", "BANK ONE", "COMPANY A", "REF01", t0, "client-a"));
        await fileRepo.CreateAsync(new AchFileHeaderTemplateRecord(
            file2, " 021000021", " 987654321", "BANK TWO", "COMPANY B", null, t0.AddSeconds(1), "client-a"));

        AchFileHeaderTemplateRecord? loadedFile1 = await fileRepo.FindByIdAsync(file1, "client-a");
        Assert.NotNull(loadedFile1);
        Assert.Equal(" 021000021", loadedFile1.ImmediateDestination);
        Assert.Equal("0123456789", loadedFile1.ImmediateOrigin);

        AchFileHeaderTemplateRecord? loadedFile2 = await fileRepo.FindByIdAsync(file2, "client-a");
        Assert.NotNull(loadedFile2);
        Assert.Equal(" 987654321", loadedFile2.ImmediateOrigin);

        // Keyset pagination works in both directions.
        PagedResult<AchFileHeaderTemplateRecord> page1 = await fileRepo.ListAsync("client-a", new PageRequest(1, null, SortDirection.Descending));
        Assert.True(page1.HasMore);
        Assert.Single(page1.Items);
        Assert.Equal(file2, page1.Items[0].Id);
        Assert.NotNull(page1.NextCursor);

        PagedResult<AchFileHeaderTemplateRecord> page2 = await fileRepo.ListAsync("client-a", new PageRequest(1, page1.NextCursor, SortDirection.Descending));
        Assert.False(page2.HasMore);
        Assert.Single(page2.Items);
        Assert.Equal(file1, page2.Items[0].Id);

        // Batch header template preserves leading zeroes and links via FK.
        Guid batch1 = Guid.NewGuid();
        await batchRepo.CreateAsync(new AchBatchHeaderTemplateRecord(
            batch1, file1, "200", "ACME CORP", "DISC", "0001234567", "PPD", "PAYROLL", "261224", "00123456", t0.AddSeconds(2), "client-a"));

        AchBatchHeaderTemplateRecord? loadedBatch = await batchRepo.FindByIdAsync(batch1, "client-a");
        Assert.NotNull(loadedBatch);
        Assert.Equal("0001234567", loadedBatch.CompanyIdentification);
        Assert.Equal("00123456", loadedBatch.OriginatingDfiIdentification);
        Assert.True(await batchRepo.HasActiveForFileHeaderTemplateAsync(file1, "client-a"));
        Assert.False(await batchRepo.HasActiveForFileHeaderTemplateAsync(file2, "client-a"));

        // DB CHECK constraint rejects IAT SEC code directly.
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();
        await using SqlCommand badSec = conn.CreateCommand();
        badSec.CommandText = """
            INSERT INTO [dbo].[AchBatchHeaderTemplate]
            ([Id],[AchFileHeaderTemplateId],[ServiceClassCode],[CompanyName],[CompanyIdentification],[StandardEntryClassCode],[CompanyEntryDescription],[OriginatingDfiIdentification],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy])
            VALUES
            (@id,@parent,N'200',N'ACME',N'1234567890',N'IAT',N'PAYROLL',N'02100002',@now,N'client-a',@now,N'client-a');
            """;
        badSec.Parameters.AddWithValue("@id", Guid.NewGuid());
        badSec.Parameters.AddWithValue("@parent", file1);
        badSec.Parameters.AddWithValue("@now", t0);
        await Assert.ThrowsAsync<SqlException>(() => badSec.ExecuteNonQueryAsync());
    }

    private sealed class SqlCaptureInterceptor : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public void Clear() => Commands.Clear();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
