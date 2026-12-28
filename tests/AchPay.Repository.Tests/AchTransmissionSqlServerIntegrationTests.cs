using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Transmissions;
using AchPay.Logic.DependencyInjection;
using AchPay.Repository.DependencyInjection;
using AchPay.Repository.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed partial class AchTransmissionSqlServerIntegrationTests
{
    private readonly SqlServerTestFixture _fixture;

    public AchTransmissionSqlServerIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    private static ServiceProvider BuildFullServiceProvider(string connectionString, string? mockMode = "PendingAck")
    {
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Persistence:ConnectionString"] = connectionString,
                ["Persistence:EnableRetryOnFailure"] = "false",
                ["Encryption:ActiveKeyVersion"] = "v1",
                ["Encryption:Keys"] = $"v1:{keyV1}",
                ["FileStorage:Provider"] = "SqlServer",
                ["AchTransmission:Transport"] = "LocalMock",
                ["AchTransmission:LocalMock:Mode"] = mockMode ?? "PendingAck",
                ["AchTransmission:EnableBackgroundSchedulers"] = "false"
            })
            .Build();

        ServiceCollection services = new();
        services.AddLogging();
        services.AddAchPayRepository(configuration);
        services.AddAchPayLogic(configuration);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Migration0006AndIdempotentSqlScript_ApplyCleanlyTwice()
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
            "src", "AchPay.Repository", "Migrations", "Scripts", "0006_AddOdfiTransmissionArchivesAndDispatchRuns.sql");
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
              AND name IN (N'AchDispatchRun', N'AchFileTransmission', N'AchTransmittedFileArchive');
            """;
        Assert.Equal(3, Convert.ToInt32(await verifyCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task SqlServerDistributedLockStore_EnforcesSingleWinnerRenewExpiredReclaimAndRelease()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);

        Task<DistributedLockAcquireResult>[] race = Enumerable.Range(0, 8)
            .Select(async i =>
            {
                await using AsyncServiceScope scope = provider.CreateAsyncScope();
                IDistributedLockStore store = scope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
                return await store.TryAcquireAsync("race-lock", $"worker-{i}", TimeSpan.FromMinutes(2), "system:scheduler");
            })
            .ToArray();

        DistributedLockAcquireResult[] results = await Task.WhenAll(race);
        DistributedLockAcquireResult winner = Assert.Single(results, r => r.Acquired);
        Assert.NotNull(winner.LockId);

        // Non-owner renew fails; owner renew succeeds.
        await using (AsyncServiceScope renewScope = provider.CreateAsyncScope())
        {
            IDistributedLockStore store = renewScope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
            Assert.Null(await store.TryRenewAsync(winner.LockId!.Value, "race-lock", "wrong-owner", TimeSpan.FromMinutes(5), "system:scheduler"));
            DateTimeOffset? renewed = await store.TryRenewAsync(winner.LockId!.Value, "race-lock", winner.OwnerId, TimeSpan.FromMinutes(5), "system:scheduler");
            Assert.NotNull(renewed);
            Assert.True(renewed > winner.ExpiresAtUtc);
        }

        // Release allows re-acquire.
        await using (AsyncServiceScope releaseScope = provider.CreateAsyncScope())
        {
            IDistributedLockStore store = releaseScope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
            Assert.True(await store.TryReleaseAsync(winner.LockId!.Value, "race-lock", winner.OwnerId, "system:scheduler"));
        }

        // Expired lock reclaim succeeds.
        await using (AsyncServiceScope reclaimScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = reclaimScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            DateTimeOffset past = DateTimeOffset.UtcNow.AddMinutes(-10);
            db.DistributedLocks.Add(AchDistributedLockEntity.Create(Guid.NewGuid(), "expired-lock", "dead-worker", past, past.AddMinutes(1), "system:scheduler"));
            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope acquireExpiredScope = provider.CreateAsyncScope())
        {
            IDistributedLockStore store = acquireExpiredScope.ServiceProvider.GetRequiredService<IDistributedLockStore>();
            DistributedLockAcquireResult reclaimed = await store.TryAcquireAsync("expired-lock", "new-worker", TimeSpan.FromMinutes(2), "system:scheduler");
            Assert.True(reclaimed.Acquired);
        }
    }

    [Fact]
    public async Task ConcurrentClaimArchiveCascadePaginationAndStaleRecovery_WorkOnRealSqlServer()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = BuildFullServiceProvider(connectionString, mockMode: "PendingAck");

        const string clientId = "client-sql-tx";
        const string accountNumber = "998877665544";
        AchGeneratedFileRecord file1;
        AchPaymentRecord payment1;
        AchGeneratedFileRecord file2;
        AchPaymentRecord payment2;
        AchGeneratedFileRecord fileExhausted;
        AchPaymentRecord paymentExhausted;

        await using (AsyncServiceScope seedScope = provider.CreateAsyncScope())
        {
            (file1, payment1) = await SeedGeneratedFileWithPaymentAsync(seedScope.ServiceProvider, clientId, accountNumber);
            (file2, payment2) = await SeedGeneratedFileWithPaymentAsync(seedScope.ServiceProvider, clientId, accountNumber);
            (fileExhausted, paymentExhausted) = await SeedGeneratedFileWithPaymentAsync(seedScope.ServiceProvider, clientId, accountNumber);
        }

        // 1. Concurrent claim race on file1 -> exactly 1 winner.
        DateTimeOffset claimNow = DateTimeOffset.UtcNow;
        Task<bool>[] claims = Enumerable.Range(0, 4)
            .Select(async _ =>
            {
                await using AsyncServiceScope scope = provider.CreateAsyncScope();
                IAchTransmissionRepository repo = scope.ServiceProvider.GetRequiredService<IAchTransmissionRepository>();
                try
                {
                    await repo.ClaimFileForTransmissionAsync(file1.Id, null, "LocalMock", 3, false, clientId, clientId, claimNow);
                    return true;
                }
                catch (AchPay.Abstractions.Exceptions.DomainConflictException)
                {
                    return false;
                }
            })
            .ToArray();
        bool[] claimResults = await Task.WhenAll(claims);
        Assert.Equal(1, claimResults.Count(static x => x));

        // 2. Transmit file2 end-to-end via AchTransmissionService -> PENDING_ACK + encrypted archive + TRANSMITTED payment.
        AchFileTransmissionRecord tx2;
        await using (AsyncServiceScope txScope = provider.CreateAsyncScope())
        {
            IAchTransmissionService service = txScope.ServiceProvider.GetRequiredService<IAchTransmissionService>();
            tx2 = await service.TransmitFileAsync(file2.Id, clientId);
            Assert.Equal(AchTransmissionStatus.PendingAck, tx2.Status);

            PagedResult<AchTransmittedFileArchiveRecord> archives = await service.ListArchivesAsync(
                clientId, false, new AchTransmittedFileArchiveListFilter(file2.Id), new PageRequest(10));
            AchTransmittedFileArchiveRecord archive = Assert.Single(archives.Items);
            Assert.Equal(file2.Id, archive.AchGeneratedFileId);

            IAchFileContentStore contentStore = txScope.ServiceProvider.GetRequiredService<IAchFileContentStore>();
            byte[] decrypted = await contentStore.RetrieveArchivePlaintextBytesAsync(
                archive.Id, archive.StorageReference, archive.EncryptionKeyVersion, archive.ContentSha256);
            Assert.Contains(accountNumber, Encoding.ASCII.GetString(decrypted), StringComparison.Ordinal);

            // Reject tx2 -> cascades FAILED to file2, batch, and payment2.
            AchFileTransmissionRecord rejected = await service.AcknowledgeTransmissionAsync(
                tx2.Id, new AcknowledgeAchTransmissionInput(false, tx2.OdfiReferenceId, "R99", "Rejected by bank"), clientId, false);
            Assert.Equal(AchTransmissionStatus.Rejected, rejected.Status);
        }

        // Verify SQL state and zero PII in outbox.
        await using (AsyncServiceScope verifyScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = verifyScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            Assert.Equal("FAILED", (await db.GeneratedFiles.SingleAsync(f => f.Id == file2.Id)).Status);
            Assert.Equal("FAILED", (await db.Batches.SingleAsync(b => b.AchGeneratedFileId == file2.Id)).Status);
            Assert.Equal("FAILED", (await db.Payments.SingleAsync(p => p.Id == payment2.Id)).Status);

            string[] txOutbox = await db.OutboxEvents
                .Where(e => e.EventType == AchOutboxEventTypes.AchFileTransmitted
                    || e.EventType == AchOutboxEventTypes.AchFileTransmissionRejected
                    || e.EventType == AchOutboxEventTypes.PaymentTransmitted
                    || e.EventType == AchOutboxEventTypes.PaymentFailed)
                .Select(e => e.PayloadJson)
                .ToArrayAsync();
            Assert.NotEmpty(txOutbox);
            Assert.All(txOutbox, payload => Assert.DoesNotContain(accountNumber, payload, StringComparison.Ordinal));
        }

        // 3. Stale crash recovery sweep:
        //    - file1 has stale IN_PROGRESS attempt 1/3 -> RETRY_SCHEDULED + file back to GENERATED
        //    - fileExhausted has stale IN_PROGRESS attempt 1/1 -> FAILED cascade
        //    - stale IN_PROGRESS dispatch run -> FAILED
        Guid staleRunId = Guid.NewGuid();
        await using (AsyncServiceScope staleScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = staleScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            DateTimeOffset oldTime = DateTimeOffset.UtcNow.AddHours(-2);

            AchFileTransmissionEntity staleTx1 = await db.FileTransmissions.AsTracking()
                .SingleAsync(t => t.AchGeneratedFileId == file1.Id);
            db.Entry(staleTx1).Property(t => t.StartedAt).CurrentValue = oldTime;

            AchGeneratedFileEntity exFileEntity = await db.GeneratedFiles.AsTracking().SingleAsync(f => f.Id == fileExhausted.Id);
            exFileEntity.MarkTransmitting(oldTime, clientId);
            db.FileTransmissions.Add(AchFileTransmissionEntity.CreateInProgress(
                Guid.NewGuid(), fileExhausted.Id, null, attemptNumber: 1, maxAttempts: 1, "LocalMock", oldTime, clientId, clientId));

            db.DispatchRuns.Add(AchDispatchRunEntity.Create(new AchDispatchRunRecord(
                staleRunId, AchDispatchRunType.Manual, AchTransmissionConstants.ScopeClient, clientId, null,
                AchDispatchRunStatus.InProgress, "dead-worker", oldTime, null, 0, 0, 0, 0, 0, null, oldTime, clientId, oldTime, clientId)));

            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope recoverScope = provider.CreateAsyncScope())
        {
            IAchTransmissionRepository repo = recoverScope.ServiceProvider.GetRequiredService<IAchTransmissionRepository>();
            DateTimeOffset now = DateTimeOffset.UtcNow;
            AchStaleRecoveryResult recovery = await repo.RecoverStaleWorkAsync(
                now.AddMinutes(-5), now.AddMinutes(-10), now, AchTransmissionConstants.RecoveryActor);

            Assert.Equal(1, recovery.RecoveredFilesCount);
            Assert.Equal(2, recovery.RecoveredTransmissionsCount);
            Assert.Equal(1, recovery.RecoveredDispatchRunsCount);
            Assert.Equal(1, recovery.CascadedFailedFilesCount);
        }

        await using (AsyncServiceScope postRecoverScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = postRecoverScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            Assert.Equal("GENERATED", (await db.GeneratedFiles.SingleAsync(f => f.Id == file1.Id)).Status);
            Assert.Equal("RETRY_SCHEDULED", (await db.FileTransmissions.SingleAsync(t => t.AchGeneratedFileId == file1.Id)).Status);
            Assert.Equal("FAILED", (await db.GeneratedFiles.SingleAsync(f => f.Id == fileExhausted.Id)).Status);
            Assert.Equal("FAILED", (await db.Payments.SingleAsync(p => p.Id == paymentExhausted.Id)).Status);
            Assert.Equal("FAILED", (await db.DispatchRuns.SingleAsync(r => r.Id == staleRunId)).Status);
        }

        _ = payment1;
    }

    private static async Task<(AchGeneratedFileRecord File, AchPaymentRecord Payment)> SeedGeneratedFileWithPaymentAsync(
        IServiceProvider sp,
        string clientId,
        string accountNumber)
    {
        IAccountTokenService tokenService = sp.GetRequiredService<IAccountTokenService>();
        IAchFileHeaderTemplateService fileTplService = sp.GetRequiredService<IAchFileHeaderTemplateService>();
        IAchBatchHeaderTemplateService batchTplService = sp.GetRequiredService<IAchBatchHeaderTemplateService>();
        IAchPaymentService paymentService = sp.GetRequiredService<IAchPaymentService>();
        IAchFileGenerationService fileGenService = sp.GetRequiredService<IAchFileGenerationService>();
        IFederalReserveBankingCalendar calendar = sp.GetRequiredService<IFederalReserveBankingCalendar>();

        IReadOnlyList<Guid> tokenIds = await tokenService.CreateBulkAsync(
            [new CreateAccountTokenInput(accountNumber, "021000021", "CHECKING", "SQL TX USER")],
            clientId);
        AchFileHeaderTemplateRecord fileTpl = await fileTplService.CreateAsync(
            new CreateAchFileHeaderTemplateInput(" 021000021", "0123456789", "DEST BANK", "ORIG CORP", "TXSQL"),
            clientId);
        AchBatchHeaderTemplateRecord batchTpl = await batchTplService.CreateAsync(
            new CreateAchBatchHeaderTemplateInput(fileTpl.Id, "200", "ORIG CORP", null, "1234567890", "PPD", "PAYROLL", null, "00123456"),
            clientId);
        DateOnly effDate = calendar.GetSchedule().EarliestStandardEffectiveDate;
        CreateAchPaymentResult created = await paymentService.CreateAsync(
            new CreateAchPaymentInput($"sqltx-{Guid.NewGuid():N}", batchTpl.Id, tokenIds[0], "DEBIT", "LIVE", 2500L, false, effDate, null, "SQL TX USER", null, null),
            clientId);
        GenerateAchFilesResult gen = await fileGenService.GenerateAsync(new GenerateAchFilesInput(fileTpl.Id), clientId);
        AchGeneratedFileDetailRecord detail = Assert.Single(gen.GeneratedFiles);
        return (detail.File, created.Payment);
    }

    [GeneratedRegex(@"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoBatchSplitter();
}
