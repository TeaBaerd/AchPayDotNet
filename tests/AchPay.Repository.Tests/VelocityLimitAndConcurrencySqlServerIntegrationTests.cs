using System.Globalization;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.VelocityLimits;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed class VelocityLimitAndConcurrencySqlServerIntegrationTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 27, 16, 0, 0, TimeSpan.Zero);
    private readonly SqlServerTestFixture _fixture;

    public VelocityLimitAndConcurrencySqlServerIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task IdempotentSqlScript_0004_AppliesTwiceCleanly_AndEnforcesConstraintsAndSoftDeleteReuse()
    {
        string connectionString = await _fixture.CreateIsolatedDatabaseAsync();
        string scriptPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..",
            "src", "AchPay.Repository", "Migrations", "Scripts",
            "0004_AddVelocityLimitsAndPaymentDuplicateFlags.sql"));

        Assert.True(File.Exists(scriptPath));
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

                await using SqlCommand cmd = connection.CreateCommand();
#pragma warning disable CA2100
                cmd.CommandText = trimmed;
#pragma warning restore CA2100
                await cmd.ExecuteNonQueryAsync();
            }
        }

        // Verify constraints on AchVelocityLimit.
        string[] badInserts =
        [
            "INSERT INTO [dbo].[AchVelocityLimit] ([Id],[ClientId],[MaxSingleDebitCents],[MaxBatchDebitCents],[MaxDailyDebitCents],[MaxSingleCreditCents],[MaxBatchCreditCents],[MaxDailyCreditCents],[MaxDailyPaymentCount],[DuplicateWindowHours],[DuplicateAction],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c1',500,400,1000,100,200,300,10,24,N'REJECT','2026-12-27T16:00:00+00:00',N'c1','2026-12-27T16:00:00+00:00',N'c1')",
            "INSERT INTO [dbo].[AchVelocityLimit] ([Id],[ClientId],[MaxSingleDebitCents],[MaxBatchDebitCents],[MaxDailyDebitCents],[MaxSingleCreditCents],[MaxBatchCreditCents],[MaxDailyCreditCents],[MaxDailyPaymentCount],[DuplicateWindowHours],[DuplicateAction],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c2',100,200,300,100,200,300,10,721,N'REJECT','2026-12-27T16:00:00+00:00',N'c2','2026-12-27T16:00:00+00:00',N'c2')",
            "INSERT INTO [dbo].[AchVelocityLimit] ([Id],[ClientId],[MaxSingleDebitCents],[MaxBatchDebitCents],[MaxDailyDebitCents],[MaxSingleCreditCents],[MaxBatchCreditCents],[MaxDailyCreditCents],[MaxDailyPaymentCount],[DuplicateWindowHours],[DuplicateAction],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c3',100,200,300,100,200,300,10,24,N'BOGUS','2026-12-27T16:00:00+00:00',N'c3','2026-12-27T16:00:00+00:00',N'c3')",
            "INSERT INTO [dbo].[AchVelocityLimit] ([Id],[ClientId],[MaxSingleDebitCents],[MaxBatchDebitCents],[MaxDailyDebitCents],[MaxSingleCreditCents],[MaxBatchCreditCents],[MaxDailyCreditCents],[MaxDailyPaymentCount],[DuplicateWindowHours],[DuplicateAction],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c4',100,200,300,100,200,300,10,24,N'REJECT','2026-12-27T11:00:00-05:00',N'c4','2026-12-27T16:00:00+00:00',N'c4')"
        ];
        foreach (string sql in badInserts)
        {
            await using SqlCommand cmd = connection.CreateCommand();
#pragma warning disable CA2100
            cmd.CommandText = sql;
#pragma warning restore CA2100
            SqlException ex = await Assert.ThrowsAsync<SqlException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(547, ex.Number);
        }

        // Verify upsert -> soft delete -> reuse via filtered unique index.
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAchVelocityLimitRepository repo = scope.ServiceProvider.GetRequiredService<IAchVelocityLimitRepository>();

        AchVelocityLimitRecord first = await repo.UpsertAsync(
            new AchVelocityLimitRecord(null, "client-v", true, 100, 200, 300, 100, 200, 300, 5, 24, DuplicatePaymentAction.Reject, BaseTime, "client-v", BaseTime, "client-v"),
            TimeSpan.FromSeconds(5));
        Assert.NotNull(first.Id);

        Assert.True(await repo.TrySoftDeleteAsync("client-v", BaseTime.AddMinutes(1), TimeSpan.FromSeconds(5)));
        Assert.Null(await repo.FindByClientIdAsync("client-v"));

        AchVelocityLimitRecord recreated = await repo.UpsertAsync(
            new AchVelocityLimitRecord(null, "client-v", true, 500, 600, 700, 500, 600, 700, 10, 12, DuplicatePaymentAction.Flag, BaseTime.AddMinutes(2), "client-v", BaseTime.AddMinutes(2), "client-v"),
            TimeSpan.FromSeconds(5));
        Assert.NotEqual(first.Id, recreated.Id);
        Assert.Equal(DuplicatePaymentAction.Flag, recreated.DuplicateAction);

        // Verify CK_AchPayment_DuplicateConsistency rejects half-populated duplicate fields.
        (Guid batchId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-v");
        await using SqlCommand badDup = connection.CreateCommand();
        badDup.CommandText = """
            INSERT INTO [dbo].[AchPayment]
            ([Id],[IdempotencyKey],[RequestHash],[AchBatchHeaderTemplateId],[AccountTokenId],[Direction],[EntryType],[TransactionCode],[AmountCents],[SameDay],[EffectiveEntryDate],[IndividualName],[AddendaCount],[Status],[StateSequence],[DuplicateFlag],[DuplicateOfPaymentId],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy])
            VALUES
            (@id,N'bad-dup',REPLICATE(N'a',64),@tpl,@tok,N'DEBIT',N'LIVE',N'27',100,0,'2026-12-30',N'Alice',0,N'PENDING',1,N'FLAGGED_DUPLICATE',NULL,@now,N'client-v',@now,N'client-v');
            """;
        badDup.Parameters.AddWithValue("@id", Guid.NewGuid());
        badDup.Parameters.AddWithValue("@tpl", batchId);
        badDup.Parameters.AddWithValue("@tok", tokenId);
        badDup.Parameters.AddWithValue("@now", BaseTime);
        SqlException dupEx = await Assert.ThrowsAsync<SqlException>(() => badDup.ExecuteNonQueryAsync());
        Assert.Equal(547, dupEx.Number);
    }

    [Fact]
    public async Task CreateAtomicWithVelocityCheck_ConcurrentDailyBurst_IsSerializedByAppLock()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchId, _) = await SeedPrerequisitesAsync(connectionString, "client-daily");

        await using (ServiceProvider seedProvider = SqlServerTestFixture.BuildServiceProvider(connectionString))
        await using (AsyncServiceScope seedScope = seedProvider.CreateAsyncScope())
        {
            IAchVelocityLimitRepository limitRepo = seedScope.ServiceProvider.GetRequiredService<IAchVelocityLimitRepository>();
            await limitRepo.UpsertAsync(
                new AchVelocityLimitRecord(null, "client-daily", true, 1000, 3000, 3000, 1000, 3000, 3000, 20, 24, DuplicatePaymentAction.Reject, BaseTime, "client-daily", BaseTime, "client-daily"),
                TimeSpan.FromSeconds(10));
        }

        // Distinct tokens avoid duplicate detection so only the 3000-cent daily cap gates the burst.
        Guid[] tokens = await SeedTokensAsync(connectionString, "client-daily", 10);
        Task<AchPaymentCreationResult>[] tasks = Enumerable.Range(0, 10)
            .Select(i => RunOriginationAsync(
                connectionString,
                "client-daily",
                $"daily-{i}",
                batchId,
                tokens[i],
                new DateOnly(2026, 12, 30).AddDays(i),
                1000L,
                BaseTime.AddMilliseconds(i)))
            .ToArray();

        AchPaymentCreationResult[] results = await Task.WhenAll(tasks);

        Assert.Equal(3, results.Count(r => r.Outcome == AchPaymentCreationOutcome.Created));
        Assert.Equal(7, results.Count(r => r.Outcome == AchPaymentCreationOutcome.VelocityViolation));
        Assert.Equal(3000L, await SumPaymentAmountAsync(connectionString, "client-daily"));
    }

    [Fact]
    public async Task CreateAtomicWithVelocityCheck_ConcurrentBatchBurst_IsSerializedByAppLock()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchId, _) = await SeedPrerequisitesAsync(connectionString, "client-batch");

        await using (ServiceProvider seedProvider = SqlServerTestFixture.BuildServiceProvider(connectionString))
        await using (AsyncServiceScope seedScope = seedProvider.CreateAsyncScope())
        {
            IAchVelocityLimitRepository limitRepo = seedScope.ServiceProvider.GetRequiredService<IAchVelocityLimitRepository>();
            await limitRepo.UpsertAsync(
                new AchVelocityLimitRecord(null, "client-batch", true, 1000, 2000, 50000, 1000, 2000, 50000, 50, 24, DuplicatePaymentAction.Reject, BaseTime, "client-batch", BaseTime, "client-batch"),
                TimeSpan.FromSeconds(10));
        }

        Guid[] tokens = await SeedTokensAsync(connectionString, "client-batch", 8);
        DateOnly sameBatchDate = new(2026, 12, 30);

        Task<AchPaymentCreationResult>[] tasks = Enumerable.Range(0, 8)
            .Select(i => RunOriginationAsync(
                connectionString,
                "client-batch",
                $"batch-{i}",
                batchId,
                tokens[i],
                sameBatchDate,
                1000L,
                BaseTime.AddMilliseconds(i)))
            .ToArray();

        AchPaymentCreationResult[] results = await Task.WhenAll(tasks);

        Assert.Equal(2, results.Count(r => r.Outcome == AchPaymentCreationOutcome.Created));
        Assert.Equal(6, results.Count(r => r.Outcome == AchPaymentCreationOutcome.VelocityViolation));
        Assert.Equal(2000L, await SumPaymentAmountAsync(connectionString, "client-batch"));
    }

    [Fact]
    public async Task CreateAtomicWithVelocityCheck_ConcurrentDuplicateBurst_EnforcesRejectAndFlagModes()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        (Guid batchId, Guid tokenId) = await SeedPrerequisitesAsync(connectionString, "client-dup");

        // REJECT mode: 8 concurrent identical-business-payload requests -> 1 Created, 7 DuplicateRejected.
        await using (ServiceProvider seedProvider = SqlServerTestFixture.BuildServiceProvider(connectionString))
        await using (AsyncServiceScope seedScope = seedProvider.CreateAsyncScope())
        {
            IAchVelocityLimitRepository limitRepo = seedScope.ServiceProvider.GetRequiredService<IAchVelocityLimitRepository>();
            await limitRepo.UpsertAsync(
                new AchVelocityLimitRecord(null, "client-dup", true, 1000, 50000, 50000, 1000, 50000, 50000, 50, 24, DuplicatePaymentAction.Reject, BaseTime, "client-dup", BaseTime, "client-dup"),
                TimeSpan.FromSeconds(10));
        }

        Task<AchPaymentCreationResult>[] rejectResultsTask = Enumerable.Range(0, 8)
            .Select(i => RunOriginationAsync(
                connectionString,
                "client-dup",
                $"dup-rej-{i}",
                batchId,
                tokenId,
                new DateOnly(2026, 12, 30),
                500L,
                BaseTime.AddMilliseconds(i)))
            .ToArray();

        AchPaymentCreationResult[] rejectResults = await Task.WhenAll(rejectResultsTask);
        Assert.Equal(1, rejectResults.Count(r => r.Outcome == AchPaymentCreationOutcome.Created));
        Assert.Equal(7, rejectResults.Count(r => r.Outcome == AchPaymentCreationOutcome.DuplicateRejected));

        // FLAG mode: 8 concurrent identical-business-payload requests on a new date -> 1 unflagged, 7 FLAGGED_DUPLICATE.
        await using (ServiceProvider seedProvider = SqlServerTestFixture.BuildServiceProvider(connectionString))
        await using (AsyncServiceScope seedScope = seedProvider.CreateAsyncScope())
        {
            IAchVelocityLimitRepository limitRepo = seedScope.ServiceProvider.GetRequiredService<IAchVelocityLimitRepository>();
            await limitRepo.UpsertAsync(
                new AchVelocityLimitRecord(null, "client-dup", true, 1000, 50000, 50000, 1000, 50000, 50000, 50, 24, DuplicatePaymentAction.Flag, BaseTime, "client-dup", BaseTime.AddSeconds(1), "client-dup"),
                TimeSpan.FromSeconds(10));
        }

        Task<AchPaymentCreationResult>[] flagResultsTask = Enumerable.Range(0, 8)
            .Select(i => RunOriginationAsync(
                connectionString,
                "client-dup",
                $"dup-flag-{i}",
                batchId,
                tokenId,
                new DateOnly(2026, 12, 31),
                500L,
                BaseTime.AddMilliseconds(100 + i)))
            .ToArray();

        AchPaymentCreationResult[] flagResults = await Task.WhenAll(flagResultsTask);
        Assert.All(flagResults, r => Assert.Equal(AchPaymentCreationOutcome.Created, r.Outcome));
        Assert.Equal(1, flagResults.Count(r => r.Payment!.DuplicateFlag is null));
        Assert.Equal(7, flagResults.Count(r => string.Equals(r.Payment!.DuplicateFlag, AchVelocityLimitConstants.DuplicateFlagValue, StringComparison.Ordinal)));
        HashSet<Guid> allFlagBurstIds = flagResults.Select(r => r.Payment!.Id).ToHashSet();
        Assert.All(flagResults.Where(r => r.Payment!.DuplicateFlag is not null), r =>
        {
            Assert.NotNull(r.Payment!.DuplicateOfPaymentId);
            Assert.NotEqual(r.Payment.Id, r.Payment.DuplicateOfPaymentId.Value);
            Assert.Contains(r.Payment.DuplicateOfPaymentId.Value, allFlagBurstIds);
        });
    }

    private static async Task<AchPaymentCreationResult> RunOriginationAsync(
        string connectionString,
        string clientId,
        string idempotencyKey,
        Guid batchId,
        Guid tokenId,
        DateOnly effectiveDate,
        long amountCents,
        DateTimeOffset occurredAtUtc)
    {
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAchPaymentRepository repo = scope.ServiceProvider.GetRequiredService<IAchPaymentRepository>();

        DateTimeOffset dayStart = new(BaseTime.Year, BaseTime.Month, BaseTime.Day, 5, 0, 0, TimeSpan.Zero);
        DateTimeOffset dayEnd = dayStart.AddDays(1);

        AchPaymentOriginationRequest request = new(
            clientId,
            idempotencyKey,
            new string('a', 64),
            batchId,
            tokenId,
            AchPaymentDirection.Debit,
            AchEntryType.Live,
            amountCents,
            effectiveDate,
            occurredAtUtc,
            dayStart,
            dayEnd,
            DefaultDuplicateWindowHours: 24,
            AdvisoryLockTimeout: TimeSpan.FromSeconds(15));

        return await repo.CreateAtomicWithVelocityCheckAsync(request, snapshot =>
        {
            AchVelocityLimitRecord lim = snapshot.CustomLimit!;
            if (snapshot.BatchPendingDirectionCents > lim.MaxBatchDebitCents - amountCents)
            {
                return new AchPaymentOriginationDecision(
                    AchPaymentOriginationDecisionKind.RejectVelocity,
                    null,
                    [new BusinessRuleViolation("amountCents", "VELOCITY_BATCH_DEBIT_LIMIT_EXCEEDED", "Batch limit exceeded.")],
                    null);
            }

            if (snapshot.DailyDirectionTotalCents > lim.MaxDailyDebitCents - amountCents)
            {
                return new AchPaymentOriginationDecision(
                    AchPaymentOriginationDecisionKind.RejectVelocity,
                    null,
                    [new BusinessRuleViolation("amountCents", "VELOCITY_DAILY_DEBIT_LIMIT_EXCEEDED", "Daily limit exceeded.")],
                    null);
            }

            string? dupFlag = null;
            Guid? dupOfId = null;
            if (snapshot.DuplicateOfPaymentId.HasValue)
            {
                if (lim.DuplicateAction == DuplicatePaymentAction.Reject)
                {
                    return new AchPaymentOriginationDecision(
                        AchPaymentOriginationDecisionKind.RejectDuplicate,
                        null,
                        null,
                        snapshot.DuplicateOfPaymentId.Value);
                }

                dupFlag = AchVelocityLimitConstants.DuplicateFlagValue;
                dupOfId = snapshot.DuplicateOfPaymentId.Value;
            }

            Guid paymentId = Guid.NewGuid();
            AchPaymentRecord payment = new(
                paymentId,
                idempotencyKey,
                new string('a', 64),
                batchId,
                tokenId,
                AchPaymentDirection.Debit,
                AchEntryType.Live,
                "27",
                amountCents,
                SameDay: false,
                effectiveDate,
                null,
                "Alice Example",
                null,
                0,
                AchPaymentStatus.Pending,
                1,
                null,
                null,
                occurredAtUtc,
                clientId,
                occurredAtUtc,
                clientId,
                [],
                dupFlag,
                dupOfId);

            AchPaymentStateHistoryRecord history = new(
                Guid.NewGuid(), paymentId, 1, null, AchPaymentStatus.Pending, "Originated", occurredAtUtc, clientId);
            AchOutboxEventDraft outbox = new(
                Guid.NewGuid(), clientId, AchOutboxEventTypes.PaymentSubmitted, AchOutboxAggregateTypes.AchPayment,
                paymentId, $"payment:{paymentId:D}:submitted", """{"status":"PENDING"}""", occurredAtUtc, clientId);

            return new AchPaymentOriginationDecision(
                AchPaymentOriginationDecisionKind.Accept,
                new NewAchPaymentCommand(payment, history, outbox),
                null,
                null);
        });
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
            new NewAccountTokenRecord(tokenId, "enc-v1", "v1", "1234", "021000021", AccountType.Checking, "Alice Example", BaseTime, clientId)
        ]);

        return (batchId, tokenId);
    }

    private static async Task<Guid[]> SeedTokensAsync(string connectionString, string clientId, int count)
    {
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        IAccountTokenRepository tokenRepo = scope.ServiceProvider.GetRequiredService<IAccountTokenRepository>();

        Guid[] ids = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        NewAccountTokenRecord[] tokens = ids
            .Select(id => new NewAccountTokenRecord(id, "enc-v1", "v1", "1234", "021000021", AccountType.Checking, "Alice Example", BaseTime, clientId))
            .ToArray();
        await tokenRepo.CreateBulkAsync(tokens);
        return ids;
    }

    private static async Task<long> SumPaymentAmountAsync(string connectionString, string clientId)
    {
        await using SqlConnection conn = new(connectionString);
        await conn.OpenAsync();
        await using SqlCommand cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(SUM([AmountCents]), 0) FROM [dbo].[AchPayment] WHERE [CreatedBy] = @clientId;";
        cmd.Parameters.AddWithValue("@clientId", clientId);
        object? result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }
}
