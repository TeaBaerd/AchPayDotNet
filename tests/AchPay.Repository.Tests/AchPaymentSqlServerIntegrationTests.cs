using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Repository.Concurrency;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using AchPay.Repository.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed class AchPaymentSqlServerIntegrationTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);
    private readonly SqlServerTestFixture _fixture;

    public AchPaymentSqlServerIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task IdempotentSqlScript_0003_AppliesTwiceCleanly_OnFreshDatabase()
    {
        string connectionString = await _fixture.CreateIsolatedDatabaseAsync();
        string scriptPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "AchPay.Repository", "Migrations", "Scripts",
            "0003_AddAchPaymentsAndStateHistory.sql"));

        Assert.True(File.Exists(scriptPath), $"Expected SQL script at {scriptPath}");
        string script = await File.ReadAllTextAsync(scriptPath);
        string[] batches = script.Split("\nGO", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        await using SqlConnection connection = new(connectionString);
        await connection.OpenAsync();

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
              AND t.name IN (N'AchPayment', N'AchPaymentAddenda', N'AchPaymentStateHistory');
            """;
        object? count = await checkTables.ExecuteScalarAsync();
        Assert.Equal(3, Convert.ToInt32(count, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task CreateAtomicWithOutbox_PersistsAllRowsAtomically_AndRollsBackEverythingOnOutboxFailure()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchTemplateId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-a");

        // 1. Outbox write failure rolls back payment, addenda, history, AND outbox.
        DbContextOptions<AchPayDbContext> failingOptions = new DbContextOptionsBuilder<AchPayDbContext>()
            .UseSqlServer(connectionString)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(new FailOutboxSaveInterceptor())
            .Options;

        await using (AchPayDbContext failingDb = new(failingOptions))
        {
            SqlServerAchPaymentRepository failingRepo = new(failingDb, new KeysetCursorCodec(), new SqlServerAdvisoryLockProvider(failingDb));
            NewAchPaymentCommand failingCmd = BuildCommand(
                "idem-rollback",
                new string('a', 64),
                batchTemplateId,
                tokenId,
                "client-a",
                BaseTime,
                addendaCount: 2);

            await Assert.ThrowsAsync<InvalidOperationException>(() => failingRepo.CreateAtomicWithOutboxAsync(failingCmd));
        }

        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchPayment"));
        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchPaymentAddenda"));
        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchPaymentStateHistory"));
        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchOutboxEvent"));

        // 2. Success path persists payment, ordered addenda, seq 1 history, and outbox atomically.
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAchPaymentRepository repo = scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>();

        NewAchPaymentCommand command = BuildCommand(
            "idem-atomic-ok",
            new string('b', 64),
            batchTemplateId,
            tokenId,
            "client-a",
            BaseTime,
            addendaCount: 2);

        AchPaymentCreationResult result = await repo.CreateAtomicWithOutboxAsync(command);
        Assert.Equal(AchPaymentCreationOutcome.Created, result.Outcome);

        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPayment"));
        Assert.Equal(2, await CountTableRowsAsync(connectionString, "AchPaymentAddenda"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPaymentStateHistory"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchOutboxEvent"));

        AchPaymentRecord? loaded = await repo.FindByIdAsync(command.Payment.Id, "client-a");
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Addenda.Count);
        Assert.Equal(1, loaded.Addenda[0].SequenceNumber);
        Assert.Equal(2, loaded.Addenda[1].SequenceNumber);
        Assert.Equal(TimeSpan.Zero, loaded.CreatedAtUtc.Offset);
        Assert.Null(await repo.FindByIdAsync(command.Payment.Id, "client-b"));

        IReadOnlyList<AchPaymentStateHistoryRecord>? history = await repo.GetHistoryAsync(command.Payment.Id, "client-a");
        Assert.NotNull(history);
        Assert.Single(history);
        Assert.Null(history[0].FromStatus);
        Assert.Equal(AchPaymentStatus.Pending, history[0].ToStatus);
        Assert.Equal(1, history[0].SequenceNumber);
    }

    [Fact]
    public async Task CreateAtomicWithOutbox_SqlServerOutboxConstraintFailure_RollsBackInsertedPaymentAndHistory()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchTemplateId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-sql-rb");

        NewAchPaymentCommand command = BuildCommand(
            "idem-outbox-conflict",
            new string('9', 64),
            batchTemplateId,
            tokenId,
            "client-sql-rb",
            BaseTime,
            addendaCount: 2);

        // Pre-insert an outbox event colliding on (ClientId, IdempotencyKey) so SQL Server fails the outbox INSERT
        // AFTER AchPayment, AchPaymentAddenda, and AchPaymentStateHistory INSERTs have executed in the transaction.
        await using (SqlConnection conn = new(connectionString))
        {
            await conn.OpenAsync();
            await using SqlCommand seedOutbox = conn.CreateCommand();
            seedOutbox.CommandText = """
                INSERT INTO [dbo].[AchOutboxEvent]
                ([Id],[ClientId],[EventType],[AggregateType],[AggregateId],[IdempotencyKey],[PayloadJson],[Status],[AttemptCount],[NextAttemptAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy])
                VALUES
                (@id,@clientId,N'PAYMENT_SUBMITTED',N'AchPayment',@aggregateId,@idempotencyKey,N'{"status":"PENDING"}',N'PENDING',0,@now,@now,@clientId,@now,@clientId);
                """;
            seedOutbox.Parameters.AddWithValue("@id", Guid.NewGuid());
            seedOutbox.Parameters.AddWithValue("@clientId", command.OutboxEvent.ClientId);
            seedOutbox.Parameters.AddWithValue("@aggregateId", command.OutboxEvent.AggregateId);
            seedOutbox.Parameters.AddWithValue("@idempotencyKey", command.OutboxEvent.IdempotencyKey);
            seedOutbox.Parameters.AddWithValue("@now", BaseTime);
            await seedOutbox.ExecuteNonQueryAsync();
        }

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAchPaymentRepository repo = scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>();

        await Assert.ThrowsAsync<DbUpdateException>(() => repo.CreateAtomicWithOutboxAsync(command));

        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchPayment"));
        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchPaymentAddenda"));
        Assert.Equal(0, await CountTableRowsAsync(connectionString, "AchPaymentStateHistory"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchOutboxEvent"));
    }

    [Fact]
    public async Task CreateAtomicWithOutbox_ConcurrentSamePayloadRace_UsesSavepointAndReturnsSinglePayment()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchTemplateId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-race");

        const int racers = 8;
        string sharedHash = new('c', 64);

        Task<AchPaymentCreationResult>[] tasks = Enumerable.Range(0, racers)
            .Select(async i =>
            {
                await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
                await using AsyncServiceScope scope = provider.CreateAsyncScope();
                IAchPaymentRepository repo = scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>();
                NewAchPaymentCommand cmd = BuildCommand(
                    "idem-race-same",
                    sharedHash,
                    batchTemplateId,
                    tokenId,
                    "client-race",
                    BaseTime.AddMilliseconds(i),
                    addendaCount: 1);
                return await repo.CreateAtomicWithOutboxAsync(cmd);
            })
            .ToArray();

        AchPaymentCreationResult[] results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r.Outcome == AchPaymentCreationOutcome.Created));
        Assert.Equal(racers - 1, results.Count(r => r.Outcome == AchPaymentCreationOutcome.IdempotentReplay));

        Guid winnerId = results.Single(r => r.Outcome == AchPaymentCreationOutcome.Created).Payment!.Id;
        Assert.All(results, r => Assert.Equal(winnerId, r.Payment!.Id));

        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPayment"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPaymentAddenda"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPaymentStateHistory"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchOutboxEvent"));
    }

    [Fact]
    public async Task CreateAtomicWithOutbox_DeterministicSavepointRaceWithMismatchedPayload_ReturnsConflict()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchTemplateId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-race2");

        // Force both transactions past the initial idempotency lookup before SaveChangesAsync executes.
        using Barrier barrier = new(2);
        BarrierBeforeSaveInterceptor interceptor = new(barrier);

        Task<AchPaymentCreationResult> RunRacerAsync(string requestHash, int offsetMs)
        {
            return Task.Run(async () =>
            {
                DbContextOptions<AchPayDbContext> options = new DbContextOptionsBuilder<AchPayDbContext>()
                    .UseSqlServer(connectionString)
                    .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
                    .AddInterceptors(interceptor)
                    .Options;

                await using AchPayDbContext db = new(options);
                SqlServerAchPaymentRepository repo = new(db, new KeysetCursorCodec(), new SqlServerAdvisoryLockProvider(db));
                NewAchPaymentCommand cmd = BuildCommand(
                    "idem-race-conflict",
                    requestHash,
                    batchTemplateId,
                    tokenId,
                    "client-race2",
                    BaseTime.AddMilliseconds(offsetMs),
                    addendaCount: 1);
                return await repo.CreateAtomicWithOutboxAsync(cmd);
            });
        }

        AchPaymentCreationResult[] results = await Task.WhenAll(
            RunRacerAsync(new string('d', 64), 0),
            RunRacerAsync(new string('e', 64), 1));

        Assert.Equal(1, results.Count(r => r.Outcome == AchPaymentCreationOutcome.Created));
        Assert.Equal(1, results.Count(r => r.Outcome == AchPaymentCreationOutcome.IdempotencyConflict));

        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPayment"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPaymentAddenda"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchPaymentStateHistory"));
        Assert.Equal(1, await CountTableRowsAsync(connectionString, "AchOutboxEvent"));
    }

    [Fact]
    public async Task TryTransitionStatusAsync_FullLifecycleAndConcurrentCancelRace()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchTemplateId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-life");

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAchPaymentRepository repo = scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>();

        NewAchPaymentCommand lifecycleCmd = BuildCommand(
            "idem-full-life",
            new string('f', 64),
            batchTemplateId,
            tokenId,
            "client-life",
            BaseTime,
            addendaCount: 0);
        await repo.CreateAtomicWithOutboxAsync(lifecycleCmd);

        Guid fileId = Guid.NewGuid();
        Guid batchId = Guid.NewGuid();
        using (AsyncServiceScope linkScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = linkScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchBatchHeaderTemplateEntity batchTpl = await db.BatchHeaderTemplates.SingleAsync(t => t.Id == batchTemplateId);
            db.GeneratedFiles.Add(AchGeneratedFileEntity.Create(new AchGeneratedFileRecord(
                fileId, batchTpl.AchFileHeaderTemplateId, "life.ach", " 021000021", "0123456789", "DEST", "ORIG", null,
                new DateOnly(2026, 12, 27), "1600", "A", 1, 1, 2, "0004200004", 200, 0, 10,
                AchFileStatus.Generated, "SqlServer", $"sql://{fileId:D}", "v1", new string('a', 64), 949,
                BaseTime, BaseTime, "client-life", BaseTime, "client-life")));
            db.Batches.Add(AchBatchEntity.Create(new AchBatchRecord(
                batchId, fileId, batchTemplateId, 1, "200", "ACME CORP", null, "0001234567", "PPD", "PAYROLL", null,
                new DateOnly(2026, 12, 29), "00123456", 2, 2, "0004200004", 200, 0,
                AchBatchStatus.FileGenerated, BaseTime, "client-life", BaseTime, "client-life")));

            AchPaymentEntity entity = await db.Payments.AsTracking().SingleAsync(p => p.Id == lifecycleCmd.Payment.Id);
            (int batchedSeq, int fileGenSeq) = entity.MarkBatchedAndFileGenerated(batchId, fileId, "001234560000001", BaseTime.AddMinutes(1), "system");
            db.PaymentStateHistory.Add(AchPaymentStateHistoryEntity.Create(
                Guid.NewGuid(), entity.Id, batchedSeq, AchPaymentStatusValues.Pending, AchPaymentStatusValues.Batched,
                "Step 1", BaseTime.AddMinutes(1), "system", "system"));
            db.PaymentStateHistory.Add(AchPaymentStateHistoryEntity.Create(
                Guid.NewGuid(), entity.Id, fileGenSeq, AchPaymentStatusValues.Batched, AchPaymentStatusValues.FileGenerated,
                "Step 2", BaseTime.AddMinutes(2), "system", "system"));
            await db.SaveChangesAsync();
        }

        AchPaymentStatus[] path =
        [
            AchPaymentStatus.Transmitted,
            AchPaymentStatus.Settled,
            AchPaymentStatus.Returned
        ];

        AchPaymentStatus current = AchPaymentStatus.FileGenerated;
        for (int i = 0; i < path.Length; i++)
        {
            AchPaymentTransitionResult tr = await repo.TryTransitionStatusAsync(
                new AchPaymentTransitionRequest(
                    lifecycleCmd.Payment.Id,
                    RequiredClientId: null,
                    current,
                    path[i],
                    "system",
                    BaseTime.AddMinutes(i + 3),
                    $"Step {i + 3}",
                    OutboxEvent: null));
            Assert.Equal(AchPaymentTransitionOutcome.Transitioned, tr.Outcome);
            current = path[i];
        }

        IReadOnlyList<AchPaymentStateHistoryRecord>? history = await repo.GetHistoryAsync(lifecycleCmd.Payment.Id, "client-life");
        Assert.NotNull(history);
        Assert.Equal(6, history.Count);
        Assert.Equal(Enumerable.Range(1, 6), history.Select(h => h.SequenceNumber));
        Assert.Equal(AchPaymentStatus.Returned, history[^1].ToStatus);

        // Concurrent cancel vs batch/file-generation race on a PENDING payment.
        NewAchPaymentCommand raceCmd = BuildCommand(
            "idem-cancel-race",
            new string('1', 64),
            batchTemplateId,
            tokenId,
            "client-life",
            BaseTime.AddMinutes(10),
            addendaCount: 0);
        await repo.CreateAtomicWithOutboxAsync(raceCmd);

        Task<AchPaymentTransitionResult> cancelTask = Task.Run(async () =>
        {
            await using ServiceProvider p = SqlServerTestFixture.BuildServiceProvider(connectionString);
            await using AsyncServiceScope s = p.CreateAsyncScope();
            IAchPaymentRepository r = s.ServiceProvider.GetRequiredService<IAchPaymentRepository>();
            return await r.TryTransitionStatusAsync(new AchPaymentTransitionRequest(
                raceCmd.Payment.Id,
                "client-life",
                AchPaymentStatus.Pending,
                AchPaymentStatus.Canceled,
                "client-life",
                BaseTime.AddMinutes(11),
                "User cancel",
                new AchOutboxEventDraft(
                    Guid.NewGuid(),
                    "client-life",
                    AchOutboxEventTypes.PaymentCanceled,
                    AchOutboxAggregateTypes.AchPayment,
                    raceCmd.Payment.Id,
                    $"payment:{raceCmd.Payment.Id:D}:canceled",
                    "{}",
                    BaseTime.AddMinutes(11),
                    "client-life")));
        });

        Task<AchPaymentTransitionResult> batchTask = Task.Run(async () =>
        {
            await using ServiceProvider p = SqlServerTestFixture.BuildServiceProvider(connectionString);
            await using AsyncServiceScope s = p.CreateAsyncScope();
            AchPayDbContext db = s.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchPaymentEntity entity = await db.Payments.AsTracking().SingleAsync(pay => pay.Id == raceCmd.Payment.Id);
            if (!string.Equals(entity.Status, AchPaymentStatusValues.Pending, StringComparison.Ordinal))
            {
                return new AchPaymentTransitionResult(AchPaymentTransitionOutcome.StatusMismatch, null, AchPaymentStatusValues.FromStorageValue(entity.Status));
            }

            (int bSeq, int fSeq) = entity.MarkBatchedAndFileGenerated(batchId, fileId, "001234560000002", BaseTime.AddMinutes(11), "batcher");
            db.PaymentStateHistory.Add(AchPaymentStateHistoryEntity.Create(
                Guid.NewGuid(), entity.Id, bSeq, AchPaymentStatusValues.Pending, AchPaymentStatusValues.Batched,
                "Batched", BaseTime.AddMinutes(11), "batcher", "batcher"));
            db.PaymentStateHistory.Add(AchPaymentStateHistoryEntity.Create(
                Guid.NewGuid(), entity.Id, fSeq, AchPaymentStatusValues.Batched, AchPaymentStatusValues.FileGenerated,
                "File generated", BaseTime.AddMinutes(11), "batcher", "batcher"));
            try
            {
                await db.SaveChangesAsync();
                return new AchPaymentTransitionResult(AchPaymentTransitionOutcome.Transitioned, null, AchPaymentStatus.FileGenerated);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new AchPaymentTransitionResult(AchPaymentTransitionOutcome.ConcurrencyConflict, null, null);
            }
        });

        AchPaymentTransitionResult[] raceResults = await Task.WhenAll(cancelTask, batchTask);
        Assert.Equal(1, raceResults.Count(r => r.Outcome == AchPaymentTransitionOutcome.Transitioned));
        Assert.Equal(1, raceResults.Count(r => r.Outcome is AchPaymentTransitionOutcome.StatusMismatch or AchPaymentTransitionOutcome.ConcurrencyConflict));

        IReadOnlyList<AchPaymentStateHistoryRecord>? raceHistory = await repo.GetHistoryAsync(raceCmd.Payment.Id, "client-life");
        Assert.NotNull(raceHistory);
        int expectedHistoryCount = raceResults[0].Outcome == AchPaymentTransitionOutcome.Transitioned ? 2 : 3;
        Assert.Equal(expectedHistoryCount, raceHistory.Count);
    }

    [Fact]
    public async Task ListAsync_SupportsFiltersKeysetPaginationAndClientIsolation()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid tplA, Guid tokA) = await SeedPrerequisitesAsync(connectionString, "client-a");
        (Guid tplB, Guid tokB) = await SeedPrerequisitesAsync(connectionString, "client-b");

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAchPaymentRepository repo = scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>();

        await repo.CreateAtomicWithOutboxAsync(BuildCommand("k1", new string('1', 64), tplA, tokA, "client-a", BaseTime, 0, AchPaymentDirection.Debit, AchEntryType.Live, 100, false, new DateOnly(2026, 12, 28)));
        await repo.CreateAtomicWithOutboxAsync(BuildCommand("k2", new string('2', 64), tplA, tokA, "client-a", BaseTime.AddSeconds(1), 0, AchPaymentDirection.Credit, AchEntryType.Live, 200, true, new DateOnly(2026, 12, 29)));
        await repo.CreateAtomicWithOutboxAsync(BuildCommand("k3", new string('3', 64), tplA, tokA, "client-a", BaseTime.AddSeconds(2), 0, AchPaymentDirection.Credit, AchEntryType.Prenote, 0, false, new DateOnly(2026, 12, 30)));
        await repo.CreateAtomicWithOutboxAsync(BuildCommand("kb", new string('4', 64), tplB, tokB, "client-b", BaseTime.AddSeconds(3), 0, AchPaymentDirection.Debit, AchEntryType.Live, 300, false, new DateOnly(2026, 12, 29)));

        PagedResult<AchPaymentSummaryRecord> page1 = await repo.ListAsync(
            "client-a",
            new AchPaymentListFilter(null, AchPaymentDirection.Credit, null, tplA, null, new DateOnly(2026, 12, 29), new DateOnly(2026, 12, 30)),
            new PageRequest(1, null, SortDirection.Descending));
        Assert.True(page1.HasMore);
        Assert.Single(page1.Items);
        Assert.Equal("k3", page1.Items[0].IdempotencyKey);

        PagedResult<AchPaymentSummaryRecord> page2 = await repo.ListAsync(
            "client-a",
            new AchPaymentListFilter(null, AchPaymentDirection.Credit, null, tplA, null, new DateOnly(2026, 12, 29), new DateOnly(2026, 12, 30)),
            new PageRequest(1, page1.NextCursor, SortDirection.Descending));
        Assert.False(page2.HasMore);
        Assert.Single(page2.Items);
        Assert.Equal("k2", page2.Items[0].IdempotencyKey);
    }

    [Fact]
    public async Task DatabaseCheckConstraints_RejectInvalidAmountStatusAndCanceledOffset()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid tplA, Guid tokA) = await SeedPrerequisitesAsync(connectionString, "client-chk");

        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();

        // PRENOTE with non-zero amount fails CHECK constraint.
        await using (SqlCommand badPrenote = conn.CreateCommand())
        {
            badPrenote.CommandText = """
                INSERT INTO [dbo].[AchPayment]
                ([Id],[IdempotencyKey],[RequestHash],[AchBatchHeaderTemplateId],[AccountTokenId],[Direction],[EntryType],[TransactionCode],[AmountCents],[SameDay],[EffectiveEntryDate],[IndividualName],[AddendaCount],[Status],[StateSequence],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy])
                VALUES
                (@id,N'bad1',REPLICATE(N'a',64),@tpl,@tok,N'DEBIT',N'PRENOTE',N'28',100,0,'2026-12-30',N'Alice',0,N'PENDING',1,@now,N'client-chk',@now,N'client-chk');
                """;
            badPrenote.Parameters.AddWithValue("@id", Guid.NewGuid());
            badPrenote.Parameters.AddWithValue("@tpl", tplA);
            badPrenote.Parameters.AddWithValue("@tok", tokA);
            badPrenote.Parameters.AddWithValue("@now", BaseTime);
            await Assert.ThrowsAsync<SqlException>(() => badPrenote.ExecuteNonQueryAsync());
        }

        // CANCELED with non-UTC CanceledAt fails CHECK constraint.
        await using (SqlCommand badCanceledOffset = conn.CreateCommand())
        {
            badCanceledOffset.CommandText = """
                INSERT INTO [dbo].[AchPayment]
                ([Id],[IdempotencyKey],[RequestHash],[AchBatchHeaderTemplateId],[AccountTokenId],[Direction],[EntryType],[TransactionCode],[AmountCents],[SameDay],[EffectiveEntryDate],[IndividualName],[AddendaCount],[Status],[StateSequence],[CanceledAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy])
                VALUES
                (@id,N'bad2',REPLICATE(N'a',64),@tpl,@tok,N'DEBIT',N'LIVE',N'27',100,0,'2026-12-30',N'Alice',0,N'CANCELED',2,@badCancel,@now,N'client-chk',@now,N'client-chk');
                """;
            badCanceledOffset.Parameters.AddWithValue("@id", Guid.NewGuid());
            badCanceledOffset.Parameters.AddWithValue("@tpl", tplA);
            badCanceledOffset.Parameters.AddWithValue("@tok", tokA);
            badCanceledOffset.Parameters.AddWithValue("@badCancel", new DateTimeOffset(2026, 12, 27, 11, 0, 0, TimeSpan.FromHours(-5)));
            badCanceledOffset.Parameters.AddWithValue("@now", BaseTime);
            await Assert.ThrowsAsync<SqlException>(() => badCanceledOffset.ExecuteNonQueryAsync());
        }
    }

    private static async Task<(Guid BatchTemplateId, Guid TokenId)> SeedPrerequisitesAsync(string connectionString, string clientId)
    {
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();

        IAchFileHeaderTemplateRepository fileRepo = scope.ServiceProvider.GetRequiredService<IAchFileHeaderTemplateRepository>();
        IAchBatchHeaderTemplateRepository batchRepo = scope.ServiceProvider.GetRequiredService<IAchBatchHeaderTemplateRepository>();
        IAccountTokenRepository tokenRepo = scope.ServiceProvider.GetRequiredService<IAccountTokenRepository>();

        Guid fileId = Guid.NewGuid();
        Guid batchId = Guid.NewGuid();
        Guid tokenId = Guid.NewGuid();

        await fileRepo.CreateAsync(new AchFileHeaderTemplateRecord(
            fileId, " 021000021", "0123456789", "DEST BANK", "ORIG CORP", "REF01", BaseTime, clientId));

        await batchRepo.CreateAsync(new AchBatchHeaderTemplateRecord(
            batchId, fileId, "200", "ACME CORP", null, "0001234567", "PPD", "PAYROLL", null, "00123456", BaseTime, clientId));

        await tokenRepo.CreateBulkAsync(
        [
            new NewAccountTokenRecord(tokenId, "enc-v1-test", "v1", "1234", "021000021", AccountType.Checking, "Alice Example", BaseTime, clientId)
        ]);

        return (batchId, tokenId);
    }

    private static NewAchPaymentCommand BuildCommand(
        string idempotencyKey,
        string requestHash,
        Guid batchTemplateId,
        Guid tokenId,
        string clientId,
        DateTimeOffset createdAtUtc,
        int addendaCount,
        AchPaymentDirection direction = AchPaymentDirection.Debit,
        AchEntryType entryType = AchEntryType.Live,
        long amountCents = 1500L,
        bool sameDay = false,
        DateOnly? effectiveDate = null)
    {
        Guid paymentId = Guid.NewGuid();
        AchPaymentAddendaRecord[] addenda = Enumerable.Range(1, addendaCount)
            .Select(i => new AchPaymentAddendaRecord(Guid.NewGuid(), i, "05", $"Invoice {i}"))
            .ToArray();

        string txCode = (direction, entryType) switch
        {
            (AchPaymentDirection.Credit, AchEntryType.Live) => "22",
            (AchPaymentDirection.Credit, AchEntryType.Prenote) => "23",
            (AchPaymentDirection.Debit, AchEntryType.Live) => "27",
            _ => "28"
        };

        AchPaymentRecord payment = new(
            paymentId,
            idempotencyKey,
            requestHash,
            batchTemplateId,
            tokenId,
            direction,
            entryType,
            txCode,
            amountCents,
            sameDay,
            effectiveDate ?? new DateOnly(2026, 12, 30),
            "REF1",
            "Alice Example",
            null,
            addendaCount,
            AchPaymentStatus.Pending,
            StateSequence: 1,
            CanceledAtUtc: null,
            CancellationReason: null,
            CreatedAtUtc: createdAtUtc,
            CreatedBy: clientId,
            UpdatedAtUtc: createdAtUtc,
            UpdatedBy: clientId,
            Addenda: addenda);

        AchPaymentStateHistoryRecord history = new(
            Guid.NewGuid(),
            paymentId,
            SequenceNumber: 1,
            FromStatus: null,
            ToStatus: AchPaymentStatus.Pending,
            Reason: "Payment originated.",
            OccurredAtUtc: createdAtUtc,
            Actor: clientId);

        AchOutboxEventDraft outbox = new(
            Guid.NewGuid(),
            clientId,
            AchOutboxEventTypes.PaymentSubmitted,
            AchOutboxAggregateTypes.AchPayment,
            paymentId,
            $"payment:{paymentId:D}:submitted",
            """{"status":"PENDING"}""",
            createdAtUtc,
            clientId);

        return new NewAchPaymentCommand(payment, history, outbox);
    }

    private static async Task<int> CountTableRowsAsync(string connectionString, string tableName)
    {
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();
        await using SqlCommand cmd = conn.CreateCommand();
#pragma warning disable CA2100
        cmd.CommandText = $"SELECT COUNT(*) FROM [dbo].[{tableName}];";
#pragma warning restore CA2100
        object? result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt32(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed class FailOutboxSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is not null
                && eventData.Context.ChangeTracker.Entries<AchOutboxEventEntity>().Any(e => e.State == EntityState.Added))
            {
                throw new InvalidOperationException("Simulated outbox persistence failure.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class BarrierBeforeSaveInterceptor(Barrier barrier) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            barrier.SignalAndWait(TimeSpan.FromSeconds(15), cancellationToken);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
