using System.Text.RegularExpressions;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Logic.Cryptography;
using AchPay.Logic.DependencyInjection;
using AchPay.Repository.DependencyInjection;
using AchPay.Repository.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using System.Text;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed partial class AchFileGenerationSqlServerIntegrationTests
{
    private readonly SqlServerTestFixture _fixture;

    public AchFileGenerationSqlServerIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    private static ServiceProvider BuildFullServiceProvider(string connectionString, string? keyV1 = null)
    {
        string key = keyV1 ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Persistence:ConnectionString"] = connectionString,
                ["Persistence:EnableRetryOnFailure"] = "false",
                ["Encryption:ActiveKeyVersion"] = "v1",
                ["Encryption:Keys"] = $"v1:{key}",
                ["FileStorage:Provider"] = "SqlServer"
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAchPayRepository(configuration);
        services.AddAchPayLogic(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Migration0005AndIdempotentSqlScript_ApplyCleanlyTwice()
    {
        string migratedConnection = await _fixture.CreateMigratedDatabaseAsync();
        await using (ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(migratedConnection))
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            AchPayDbContext dbContext = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            IEnumerable<string> pending = await dbContext.Database.GetPendingMigrationsAsync();
            Assert.Empty(pending);
        }

        string scriptedConnection = await _fixture.CreateIsolatedDatabaseAsync();
        string scriptPath = Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "AchPay.Repository", "Migrations", "Scripts", "0005_AddAchFilesBatchesTraceMappingsAndContentStore.sql");
        string fullScript = await File.ReadAllTextAsync(Path.GetFullPath(scriptPath));
        string[] batches = GoBatchSplitter().Split(fullScript)
            .Where(static b => !string.IsNullOrWhiteSpace(b))
            .ToArray();

        await using SqlConnection connection = new(scriptedConnection);
        await connection.OpenAsync();
        for (int run = 0; run < 2; run++)
        {
            foreach (string batch in batches)
            {
                await using SqlCommand cmd = connection.CreateCommand();
#pragma warning disable CA2100
                cmd.CommandText = batch;
#pragma warning restore CA2100
                await cmd.ExecuteNonQueryAsync();
            }
        }

        await using SqlCommand verifyCmd = connection.CreateCommand();
        verifyCmd.CommandText = """
            SELECT COUNT(*) FROM sys.tables
            WHERE schema_id = SCHEMA_ID(N'dbo')
              AND name IN (N'AchGeneratedFile', N'AchBatch', N'AchFileTraceMapping', N'AchGeneratedFileContent');
            """;
        Assert.Equal(4, Convert.ToInt32(await verifyCmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SqlCheckConstraintsAndSoftDeletedModifierRetention_AreEnforced()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid fileTplId = Guid.NewGuid();
        Guid batchTplId = Guid.NewGuid();
        Guid tokenId = Guid.NewGuid();
        Guid fileAId = Guid.NewGuid();
        string sha = new('a', 64);

        await using ServiceProvider provider = BuildFullServiceProvider(connectionString);
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.AccountTokens.Add(AchAccountTokenEntity.Create(tokenId, "cipher", "v1", "1234", "021000021", "CHECKING", "Alice", now, "c1"));
            db.FileHeaderTemplates.Add(AchFileHeaderTemplateEntity.Create(fileTplId, " 021000021", "0123456789", "DEST", "ORIG", "R1", now, "c1"));
            db.BatchHeaderTemplates.Add(AchBatchHeaderTemplateEntity.Create(batchTplId, fileTplId, "225", "CORP", null, "0001234567", "PPD", "PAY", null, "00123456", now, "c1"));

            AchGeneratedFileEntity fileA = AchGeneratedFileEntity.Create(new AchGeneratedFileRecord(
                fileAId, fileTplId, "fA.ach", " 021000021", "0123456789", "DEST", "ORIG", "R1",
                new DateOnly(2026, 12, 28), "0900", "A", 1, 1, 1, "0002100002", 100, 0, 10,
                AchFileStatus.Generated, "SqlServer", $"sql://dbo.AchGeneratedFileContent/{fileAId:D}", "v1", sha, 949,
                now, now, "c1", now, "c1"));
            db.GeneratedFiles.Add(fileA);
            await db.SaveChangesAsync();

            // Soft-delete file A.
            AchGeneratedFileEntity tracked = await db.GeneratedFiles.AsTracking().SingleAsync(f => f.Id == fileAId);
            tracked.MarkRemoved("c1", now.AddMinutes(1));
            await db.SaveChangesAsync();
        }

        // Unfiltered unique index must still block reusing modifier 'A' on the same template/date.
        await using (AsyncServiceScope dupScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = dupScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            Guid dupId = Guid.NewGuid();
            db.GeneratedFiles.Add(AchGeneratedFileEntity.Create(new AchGeneratedFileRecord(
                dupId, fileTplId, "fDup.ach", " 021000021", "0123456789", "DEST", "ORIG", "R1",
                new DateOnly(2026, 12, 28), "0901", "A", 1, 1, 1, "0002100002", 100, 0, 10,
                AchFileStatus.Generated, "SqlServer", $"sql://dbo.AchGeneratedFileContent/{dupId:D}", "v1", sha, 949,
                now, now, "c1", now, "c1")));
            DbUpdateException ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            SqlException sqlEx = Assert.IsType<SqlException>(ex.InnerException);
            Assert.Equal(2601, sqlEx.Number);
        }

        // Lowercase 'a' modifier, non-multiple-of-10 TotalLineCount, non-UTC GeneratedAt, and bad batch-link consistency must fail CHECK constraints (547).
        await using SqlConnection sql = new(connectionString);
        await sql.OpenAsync();
        string[] badInserts =
        [
            $"INSERT INTO [dbo].[AchGeneratedFile] ([Id],[AchFileHeaderTemplateId],[FileName],[ImmediateDestination],[ImmediateOrigin],[ImmediateDestinationName],[ImmediateOriginName],[FileCreationDate],[FileCreationTime],[FileIdModifier],[BatchCount],[BlockCount],[EntryAddendaCount],[EntryHash],[TotalDebitCents],[TotalCreditCents],[TotalLineCount],[Status],[StorageProvider],[StorageReference],[EncryptionKeyVersion],[ContentSha256],[ContentByteLength],[GeneratedAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),'{fileTplId}',N'bad.ach',N' 021000021',N'0123456789',N'DEST',N'ORIG','2026-12-28',N'0900',N'd',1,1,1,N'0002100002',100,0,10,N'GENERATED',N'SqlServer',N'sql://x',N'v1',N'{sha}',949,'2026-12-28T09:00:00+00:00','2026-12-28T09:00:00+00:00',N'c1','2026-12-28T09:00:00+00:00',N'c1')",
            $"INSERT INTO [dbo].[AchGeneratedFile] ([Id],[AchFileHeaderTemplateId],[FileName],[ImmediateDestination],[ImmediateOrigin],[ImmediateDestinationName],[ImmediateOriginName],[FileCreationDate],[FileCreationTime],[FileIdModifier],[BatchCount],[BlockCount],[EntryAddendaCount],[EntryHash],[TotalDebitCents],[TotalCreditCents],[TotalLineCount],[Status],[StorageProvider],[StorageReference],[EncryptionKeyVersion],[ContentSha256],[ContentByteLength],[GeneratedAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),'{fileTplId}',N'bad2.ach',N' 021000021',N'0123456789',N'DEST',N'ORIG','2026-12-28',N'0900',N'B',1,1,1,N'0002100002',100,0,11,N'GENERATED',N'SqlServer',N'sql://x',N'v1',N'{sha}',949,'2026-12-28T09:00:00+00:00','2026-12-28T09:00:00+00:00',N'c1','2026-12-28T09:00:00+00:00',N'c1')",
            $"INSERT INTO [dbo].[AchGeneratedFile] ([Id],[AchFileHeaderTemplateId],[FileName],[ImmediateDestination],[ImmediateOrigin],[ImmediateDestinationName],[ImmediateOriginName],[FileCreationDate],[FileCreationTime],[FileIdModifier],[BatchCount],[BlockCount],[EntryAddendaCount],[EntryHash],[TotalDebitCents],[TotalCreditCents],[TotalLineCount],[Status],[StorageProvider],[StorageReference],[EncryptionKeyVersion],[ContentSha256],[ContentByteLength],[GeneratedAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),'{fileTplId}',N'bad3.ach',N' 021000021',N'0123456789',N'DEST',N'ORIG','2026-12-28',N'0900',N'C',1,1,1,N'0002100002',100,0,10,N'GENERATED',N'SqlServer',N'sql://x',N'v1',N'{sha}',949,'2026-12-28T09:00:00-05:00','2026-12-28T09:00:00+00:00',N'c1','2026-12-28T09:00:00+00:00',N'c1')",
            $"INSERT INTO [dbo].[AchPayment] ([Id],[IdempotencyKey],[RequestHash],[AchBatchHeaderTemplateId],[AccountTokenId],[Direction],[EntryType],[TransactionCode],[AmountCents],[SameDay],[EffectiveEntryDate],[IndividualName],[AddendaCount],[Status],[StateSequence],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'bad-pay',N'{sha}','{batchTplId}','{tokenId}',N'DEBIT',N'LIVE',N'27',100,0,'2026-12-29',N'Alice',0,N'FILE_GENERATED',3,'2026-12-28T09:00:00+00:00',N'c1','2026-12-28T09:00:00+00:00',N'c1')"
        ];

        foreach (string stmt in badInserts)
        {
            await using SqlCommand cmd = sql.CreateCommand();
#pragma warning disable CA2100
            cmd.CommandText = stmt;
#pragma warning restore CA2100
            SqlException ex = await Assert.ThrowsAsync<SqlException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(547, ex.Number);
        }
    }

    [Fact]
    public async Task ConcurrentFileGeneration_SameAndCrossClientSharedOdfi_UniqueTraceAndNoDoubleBatching()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = BuildFullServiceProvider(connectionString);

        DateOnly effDate;
        await using (AsyncServiceScope setupScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = setupScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            IAeadEncryptionService crypto = setupScope.ServiceProvider.GetRequiredService<IAeadEncryptionService>();
            IFederalReserveBankingCalendar calendar = setupScope.ServiceProvider.GetRequiredService<IFederalReserveBankingCalendar>();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            effDate = calendar.GetSchedule(now).EarliestStandardEffectiveDate;

            foreach (string clientId in new[] { "client-conc-1", "client-conc-2" })
            {
                Guid tokId = Guid.NewGuid();
                EncryptedPayload enc = await crypto.EncryptStringAsync("1122334455", new AeadContext(AeadDomains.AchAccountToken, tokId.ToString("D")));
                Guid fileTplId = Guid.NewGuid();
                Guid batchTplId = Guid.NewGuid();

                db.AccountTokens.Add(AchAccountTokenEntity.Create(tokId, enc.Ciphertext, enc.KeyVersion, "4455", "021000021", "CHECKING", "Alice", now, clientId));
                db.FileHeaderTemplates.Add(AchFileHeaderTemplateEntity.Create(fileTplId, " 021000021", "0123456789", "DEST", "ORIG", "CONC", now, clientId));
                // Both clients share the same ODFI prefix 00123456.
                db.BatchHeaderTemplates.Add(AchBatchHeaderTemplateEntity.Create(batchTplId, fileTplId, "225", "CORP", null, "0001234567", "PPD", "DEBIT", null, "00123456", now, clientId));

                for (int i = 0; i < 4; i++)
                {
                    db.Payments.Add(AchPaymentEntity.Create(
                        Guid.NewGuid(), $"{clientId}-k-{i}", new string((char)('a' + i), 64),
                        batchTplId, tokId, "DEBIT", "LIVE", "27", 500L + i, false, effDate,
                        null, "Alice", null, 0, now, clientId));
                }
            }

            await db.SaveChangesAsync();
        }

        // Launch 3 concurrent calls for client-conc-1 and 2 concurrent calls for client-conc-2.
        string[] callers = ["client-conc-1", "client-conc-1", "client-conc-1", "client-conc-2", "client-conc-2"];
        Task<GenerateAchFilesResult>[] tasks = callers.Select(async clientId =>
        {
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            IAchFileGenerationService svc = scope.ServiceProvider.GetRequiredService<IAchFileGenerationService>();
            return await svc.GenerateAsync(new GenerateAchFilesInput(), clientId);
        }).ToArray();

        GenerateAchFilesResult[] results = await Task.WhenAll(tasks);

        Assert.Equal(4, results.Where((_, i) => callers[i] == "client-conc-1").Sum(r => r.TotalPaymentsIncluded));
        Assert.Equal(4, results.Where((_, i) => callers[i] == "client-conc-2").Sum(r => r.TotalPaymentsIncluded));

        await using AsyncServiceScope verifyScope = provider.CreateAsyncScope();
        AchPayDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
        List<AchFileTraceMappingEntity> mappings = await verifyDb.FileTraceMappings.AsNoTracking().ToListAsync();
        Assert.Equal(8, mappings.Count);
        Assert.Equal(8, mappings.Select(m => m.TraceNumber).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(8, mappings.Select(m => m.AchPaymentId).Distinct().Count());
    }

    [Fact]
    public async Task SqlServerContentStore_RoundTripsAndRollsBackAtomically_AndKeysetPaginationHandlesEqualTimestamps()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = BuildFullServiceProvider(connectionString);
        Guid fileId = Guid.NewGuid();
        byte[] plaintext = Encoding.ASCII.GetBytes(new string('1', 94) + "\n" + new string('9', 94));

        // 1. Rollback leaves zero rows in dbo.AchGeneratedFileContent.
        await using (AsyncServiceScope txScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = txScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            IAchFileContentStore contentStore = txScope.ServiceProvider.GetRequiredService<IAchFileContentStore>();
            await using var tx = await db.Database.BeginTransactionAsync();
            await contentStore.StoreAsync(fileId, plaintext, "client-rb");
            await tx.RollbackAsync();
        }

        await using (AsyncServiceScope checkScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = checkScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            Assert.Empty(await db.GeneratedFileContents.ToListAsync());
        }

        // 2. Commit round-trips encrypted content and rejects plaintext leakage in DB.
        StoredAchFileContentMetadata meta;
        await using (AsyncServiceScope writeScope = provider.CreateAsyncScope())
        {
            IAchFileContentStore contentStore = writeScope.ServiceProvider.GetRequiredService<IAchFileContentStore>();
            meta = await contentStore.StoreAsync(fileId, plaintext, "client-ok");
        }

        await using (AsyncServiceScope readScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = readScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchGeneratedFileContentEntity row = await db.GeneratedFileContents.SingleAsync(c => c.FileId == fileId);
            Assert.DoesNotContain("1111111111", row.Ciphertext, StringComparison.Ordinal);

            IAchFileContentStore contentStore = readScope.ServiceProvider.GetRequiredService<IAchFileContentStore>();
            byte[] decrypted = await contentStore.RetrievePlaintextBytesAsync(
                fileId, meta.StorageReference, meta.EncryptionKeyVersion, meta.ContentSha256);
            Assert.Equal(plaintext, decrypted);
        }

        // 3. Keyset pagination visits all files with equal CreatedAt timestamps without duplicates or gaps.
        DateTimeOffset sameUtc = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
        Guid fileTplId = Guid.NewGuid();
        Guid batchTplId = Guid.NewGuid();
        Guid tokId = Guid.NewGuid();
        Guid[] fileIds = new Guid[5];

        await using (AsyncServiceScope seedScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = seedScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.AccountTokens.Add(AchAccountTokenEntity.Create(tokId, "cipher", "v1", "1234", "021000021", "CHECKING", "Alice", sameUtc, "client-pg"));
            db.FileHeaderTemplates.Add(AchFileHeaderTemplateEntity.Create(fileTplId, " 021000021", "0123456789", "DEST", "ORIG", null, sameUtc, "client-pg"));
            db.BatchHeaderTemplates.Add(AchBatchHeaderTemplateEntity.Create(batchTplId, fileTplId, "225", "CORP", null, "0001234567", "PPD", "DEBIT", null, "00123456", sameUtc, "client-pg"));

            for (int i = 0; i < fileIds.Length; i++)
            {
                fileIds[i] = Guid.NewGuid();
                string mod = AchFileGenerationConstants.FileIdModifiers[i].ToString();
                db.GeneratedFiles.Add(AchGeneratedFileEntity.Create(new AchGeneratedFileRecord(
                    fileIds[i], fileTplId, $"p-{i}.ach", " 021000021", "0123456789", "DEST", "ORIG", null,
                    new DateOnly(2026, 12, 28), "1200", mod, 1, 1, 1, "0002100002", 100, 0, 10,
                    AchFileStatus.Generated, "SqlServer", $"sql://{fileIds[i]:D}", "v1", new string('b', 64), 949,
                    sameUtc, sameUtc, "client-pg", sameUtc, "client-pg")));
            }

            await db.SaveChangesAsync();
        }

        await using AsyncServiceScope pageScope = provider.CreateAsyncScope();
        IAchFileRepository repo = pageScope.ServiceProvider.GetRequiredService<IAchFileRepository>();
        List<Guid> visited = [];
        string? cursor = null;
        while (true)
        {
            PagedResult<AchGeneratedFileRecord> page = await repo.ListFilesAsync(
                "client-pg",
                new AchFileListFilter(),
                new PageRequest(2, cursor, SortDirection.Descending));
            visited.AddRange(page.Items.Select(static f => f.Id));
            if (!page.HasMore)
            {
                break;
            }

            cursor = page.NextCursor;
        }

        Assert.Equal(fileIds.OrderBy(static id => id), visited.OrderBy(static id => id));
    }

    [GeneratedRegex(@"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoBatchSplitter();
}
