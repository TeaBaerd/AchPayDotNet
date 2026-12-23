using System.Text.RegularExpressions;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Persistence;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

[Collection("SqlServer")]
[Trait("Category", "SqlServer")]
public sealed partial class SqlServerPersistenceIntegrationTests
{
    private readonly SqlServerTestFixture _fixture;

    public SqlServerPersistenceIntegrationTests(SqlServerTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task MigrationsAndIdempotentSqlScript_ApplyCleanlyTwice()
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
            "src", "AchPay.Repository", "Migrations", "Scripts", "0001_InitialPersistenceFoundation.sql");
        string fullScript = await File.ReadAllTextAsync(Path.GetFullPath(scriptPath));
        string[] batches = GoBatchSplitter().Split(fullScript)
            .Where(static batch => !string.IsNullOrWhiteSpace(batch))
            .ToArray();

        Assert.NotEmpty(batches);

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
        verifyCmd.CommandText = "SELECT COUNT(*) FROM sys.sequences WHERE name = N'SeqAchTraceNumber' AND schema_id = SCHEMA_ID(N'dbo');";
        int sequenceCount = Convert.ToInt32(await verifyCmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(1, sequenceCount);
    }

    [Fact]
    public async Task DefaultQueries_UseAsNoTracking()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid eventId = Guid.NewGuid();

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using (AsyncServiceScope writeScope = provider.CreateAsyncScope())
        {
            AchPayDbContext writeDb = writeScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            writeDb.OutboxEvents.Add(AchOutboxEventEntity.Create(
                eventId,
                "client-a",
                "PAYMENT_SUBMITTED",
                "AchPayment",
                Guid.NewGuid(),
                "idem-1",
                "{}",
                now,
                "client-a"));
            await writeDb.SaveChangesAsync();
        }

        await using (AsyncServiceScope readScope = provider.CreateAsyncScope())
        {
            AchPayDbContext readDb = readScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchOutboxEventEntity? loaded = await readDb.OutboxEvents.SingleOrDefaultAsync(e => e.Id == eventId);
            Assert.NotNull(loaded);
            Assert.Empty(readDb.ChangeTracker.Entries());
        }
    }

    [Fact]
    public async Task UtcTimestampsAndSqlCheckConstraints_AreEnforced()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset preciseUtc = new(2026, 12, 22, 14, 15, 16, TimeSpan.Zero);
        preciseUtc = preciseUtc.AddTicks(1234567);
        Guid eventId = Guid.NewGuid();

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.OutboxEvents.Add(AchOutboxEventEntity.Create(
                eventId,
                "client-utc",
                "PAYMENT_SUBMITTED",
                "AchPayment",
                Guid.NewGuid(),
                "idem-utc",
                "{}",
                preciseUtc,
                "client-utc"));
            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope readScope = provider.CreateAsyncScope())
        {
            AchPayDbContext readDb = readScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchOutboxEventEntity loaded = await readDb.OutboxEvents.SingleAsync(e => e.Id == eventId);
            Assert.Equal(TimeSpan.Zero, loaded.CreatedAt.Offset);
            Assert.Equal(preciseUtc, loaded.CreatedAt);
            Assert.Equal(1234567, loaded.CreatedAt.Ticks % TimeSpan.TicksPerSecond);
        }

        await using (AsyncServiceScope badScope = provider.CreateAsyncScope())
        {
            AchPayDbContext badDb = badScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchOutboxEventEntity entity = AchOutboxEventEntity.Create(
                Guid.NewGuid(),
                "client-utc",
                "PAYMENT_SUBMITTED",
                "AchPayment",
                Guid.NewGuid(),
                "idem-bad-offset",
                "{}",
                preciseUtc,
                "client-utc");
            badDb.OutboxEvents.Add(entity);
            badDb.Entry(entity).Property(e => e.CreatedAt).CurrentValue = new DateTimeOffset(2026, 12, 22, 14, 15, 16, TimeSpan.FromHours(5));
            await Assert.ThrowsAsync<InvalidOperationException>(() => badDb.SaveChangesAsync());
        }

        await using SqlConnection sql = new(connectionString);
        await sql.OpenAsync();

        string[] violatingInserts =
        [
            "INSERT INTO [dbo].[AchOutboxEvent] ([Id],[ClientId],[EventType],[AggregateType],[AggregateId],[IdempotencyKey],[PayloadJson],[Status],[AttemptCount],[NextAttemptAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c',N'E',N'A',NEWID(),N'k1',N'{}',N'PENDING',0,'2026-12-22T14:15:16+00:00','2026-12-22T14:15:16-05:00',N'c','2026-12-22T14:15:16+00:00',N'c')",
            "INSERT INTO [dbo].[AchOutboxEvent] ([Id],[ClientId],[EventType],[AggregateType],[AggregateId],[IdempotencyKey],[PayloadJson],[Status],[AttemptCount],[NextAttemptAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c',N'E',N'A',NEWID(),N'k2',N'{}',N'BOGUS',0,'2026-12-22T14:15:16+00:00','2026-12-22T14:15:16+00:00',N'c','2026-12-22T14:15:16+00:00',N'c')",
            "INSERT INTO [dbo].[AchOutboxEvent] ([Id],[ClientId],[EventType],[AggregateType],[AggregateId],[IdempotencyKey],[PayloadJson],[Status],[AttemptCount],[NextAttemptAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy]) VALUES (NEWID(),N'c',N'E',N'A',NEWID(),N'k3',N'{}',N'PENDING',-1,'2026-12-22T14:15:16+00:00','2026-12-22T14:15:16+00:00',N'c','2026-12-22T14:15:16+00:00',N'c')",
            "INSERT INTO [dbo].[AchOutboxEvent] ([Id],[ClientId],[EventType],[AggregateType],[AggregateId],[IdempotencyKey],[PayloadJson],[Status],[AttemptCount],[NextAttemptAt],[CreatedAt],[CreatedBy],[UpdatedAt],[UpdatedBy],[RemovedAt],[RemovedBy]) VALUES (NEWID(),N'c',N'E',N'A',NEWID(),N'k4',N'{}',N'PENDING',0,'2026-12-22T14:15:16+00:00','2026-12-22T14:15:16+00:00',N'c','2026-12-22T14:15:16+00:00',N'c','2026-12-22T14:16:00+00:00',NULL)"
        ];

        foreach (string insertSql in violatingInserts)
        {
            await using SqlCommand cmd = sql.CreateCommand();
#pragma warning disable CA2100
            cmd.CommandText = insertSql;
#pragma warning restore CA2100
            SqlException ex = await Assert.ThrowsAsync<SqlException>(() => cmd.ExecuteNonQueryAsync());
            Assert.Equal(547, ex.Number);
        }
    }

    [Fact]
    public async Task SoftDeleteFilterAndFilteredUniqueIndexes_AllowReuseAfterRemoval()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);

        // OutboxEvent filtered unique index
        Guid firstOutboxId = Guid.NewGuid();
        await using (AsyncServiceScope scope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.OutboxEvents.Add(AchOutboxEventEntity.Create(
                firstOutboxId, "client-1", "PAYMENT_SUBMITTED", "AchPayment", Guid.NewGuid(), "dup-key", "{}", now, "client-1"));
            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope dupScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = dupScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.OutboxEvents.Add(AchOutboxEventEntity.Create(
                Guid.NewGuid(), "client-1", "PAYMENT_SUBMITTED", "AchPayment", Guid.NewGuid(), "dup-key", "{}", now, "client-1"));
            DbUpdateException ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            SqlException sqlEx = Assert.IsType<SqlException>(ex.InnerException);
            Assert.Equal(2601, sqlEx.Number);
        }

        await using (AsyncServiceScope deleteScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = deleteScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchOutboxEventEntity entity = await db.OutboxEvents.AsTracking().SingleAsync(e => e.Id == firstOutboxId);
            entity.MarkRemoved("client-1", now.AddMinutes(1));
            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope reinsertScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = reinsertScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            Assert.Empty(await db.OutboxEvents.ToListAsync());
            Assert.Single(await db.OutboxEvents.IgnoreQueryFilters().ToListAsync());

            db.OutboxEvents.Add(AchOutboxEventEntity.Create(
                Guid.NewGuid(), "client-1", "PAYMENT_SUBMITTED", "AchPayment", Guid.NewGuid(), "dup-key", "{}", now.AddMinutes(2), "client-1"));
            await db.SaveChangesAsync();
        }

        // DistributedLock filtered unique index
        Guid firstLockId = Guid.NewGuid();
        await using (AsyncServiceScope lockScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = lockScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.DistributedLocks.Add(AchDistributedLockEntity.Create(
                firstLockId, "cutoff-dispatch", "worker-1", now, now.AddMinutes(5), "system"));
            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope dupLockScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = dupLockScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.DistributedLocks.Add(AchDistributedLockEntity.Create(
                Guid.NewGuid(), "cutoff-dispatch", "worker-2", now, now.AddMinutes(5), "system"));
            DbUpdateException ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            SqlException sqlEx = Assert.IsType<SqlException>(ex.InnerException);
            Assert.Equal(2601, sqlEx.Number);
        }

        await using (AsyncServiceScope removeLockScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = removeLockScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            AchDistributedLockEntity entity = await db.DistributedLocks.AsTracking().SingleAsync(l => l.Id == firstLockId);
            entity.MarkRemoved("system", now.AddMinutes(1));
            await db.SaveChangesAsync();
        }

        await using (AsyncServiceScope reacquireLockScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = reacquireLockScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.DistributedLocks.Add(AchDistributedLockEntity.Create(
                Guid.NewGuid(), "cutoff-dispatch", "worker-2", now.AddMinutes(2), now.AddMinutes(7), "system"));
            await db.SaveChangesAsync();
        }
    }

    [Fact]
    public async Task OptimisticConcurrency_WithRowVersion_ThrowsOnConflictingUpdate()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid lockId = Guid.NewGuid();

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using (AsyncServiceScope seedScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = seedScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            db.DistributedLocks.Add(AchDistributedLockEntity.Create(
                lockId, "conc-lock", "worker-1", now, now.AddMinutes(5), "system"));
            await db.SaveChangesAsync();
        }

        await using AsyncServiceScope scope1 = provider.CreateAsyncScope();
        await using AsyncServiceScope scope2 = provider.CreateAsyncScope();
        AchPayDbContext db1 = scope1.ServiceProvider.GetRequiredService<AchPayDbContext>();
        AchPayDbContext db2 = scope2.ServiceProvider.GetRequiredService<AchPayDbContext>();

        AchDistributedLockEntity lock1 = await db1.DistributedLocks.AsTracking().SingleAsync(l => l.Id == lockId);
        AchDistributedLockEntity lock2 = await db2.DistributedLocks.AsTracking().SingleAsync(l => l.Id == lockId);

        lock1.Renew("worker-1", now.AddMinutes(10), now.AddMinutes(1), "system");
        await db1.SaveChangesAsync();

        lock2.Renew("worker-1", now.AddMinutes(15), now.AddMinutes(2), "system");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db2.SaveChangesAsync());
    }

    [Fact]
    public async Task TransactionSavepoints_RollbackFailedInsertAndCommitValidRow()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Guid validId = Guid.NewGuid();

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        await using AsyncServiceScope scope = provider.CreateAsyncScope();
        AchPayDbContext db = scope.ServiceProvider.GetRequiredService<AchPayDbContext>();

        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync();

        db.OutboxEvents.Add(AchOutboxEventEntity.Create(
            validId, "client-sp", "PAYMENT_SUBMITTED", "AchPayment", Guid.NewGuid(), "sp-key", "{}", now, "client-sp"));
        await db.SaveChangesAsync();

        await tx.CreateSavepointAsync("BeforeDuplicate");

        AchOutboxEventEntity duplicate = AchOutboxEventEntity.Create(
            Guid.NewGuid(), "client-sp", "PAYMENT_SUBMITTED", "AchPayment", Guid.NewGuid(), "sp-key", "{}", now, "client-sp");
        db.OutboxEvents.Add(duplicate);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await tx.RollbackToSavepointAsync("BeforeDuplicate");
        db.Entry(duplicate).State = EntityState.Detached;

        await tx.CommitAsync();

        await using AsyncServiceScope verifyScope = provider.CreateAsyncScope();
        AchPayDbContext verifyDb = verifyScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
        List<AchOutboxEventEntity> rows = await verifyDb.OutboxEvents.ToListAsync();
        Assert.Single(rows);
        Assert.Equal(validId, rows[0].Id);
    }

    [Fact]
    public async Task TraceSequenceAllocator_ConcurrentSingleAndRangeCalls_ProduceUniqueValues()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);

        Task<string>[] singleTasks = Enumerable.Range(0, 20)
            .Select(async _ =>
            {
                await using AsyncServiceScope scope = provider.CreateAsyncScope();
                ITraceSequenceAllocator allocator = scope.ServiceProvider.GetRequiredService<ITraceSequenceAllocator>();
                return await allocator.NextTraceNumberAsync("12345678");
            })
            .ToArray();

        string[] singleTraces = await Task.WhenAll(singleTasks);
        Assert.Equal(20, singleTraces.Distinct(StringComparer.Ordinal).Count());
        Assert.All(singleTraces, static trace =>
        {
            Assert.Equal(15, trace.Length);
            Assert.StartsWith("12345678", trace, StringComparison.Ordinal);
        });

        await using AsyncServiceScope rangeScope = provider.CreateAsyncScope();
        ITraceSequenceAllocator rangeAllocator = rangeScope.ServiceProvider.GetRequiredService<ITraceSequenceAllocator>();
        IReadOnlyList<long> range = await rangeAllocator.NextSequenceRangeAsync(10);

        Assert.Equal(10, range.Count);
        for (int i = 1; i < range.Count; i++)
        {
            Assert.Equal(range[i - 1] + 1, range[i]);
        }

        long[] singleSeqs = singleTraces.Select(static t => long.Parse(t[8..], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Empty(singleSeqs.Intersect(range));
    }

    [Fact]
    public async Task AdvisoryLockProvider_SerializesConcurrentTransactions()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);

        await using AsyncServiceScope scope1 = provider.CreateAsyncScope();
        await using AsyncServiceScope scope2 = provider.CreateAsyncScope();

        AchPayDbContext db1 = scope1.ServiceProvider.GetRequiredService<AchPayDbContext>();
        AchPayDbContext db2 = scope2.ServiceProvider.GetRequiredService<AchPayDbContext>();
        IAdvisoryLockProvider lock1 = scope1.ServiceProvider.GetRequiredService<IAdvisoryLockProvider>();
        IAdvisoryLockProvider lock2 = scope2.ServiceProvider.GetRequiredService<IAdvisoryLockProvider>();

        await using IDbContextTransaction tx1 = await db1.Database.BeginTransactionAsync();
        await using IDbContextTransaction tx2 = await db2.Database.BeginTransactionAsync();

        const string resource = "achpay:velocity:client-lock";
        Assert.True(await lock1.TryAcquireTransactionLockAsync(resource, TimeSpan.FromSeconds(1)));
        Assert.False(await lock2.TryAcquireTransactionLockAsync(resource, TimeSpan.FromMilliseconds(200)));
        await Assert.ThrowsAsync<DomainConflictException>(() =>
            lock2.AcquireTransactionLockAsync(resource, TimeSpan.FromMilliseconds(200)));

        await tx1.CommitAsync();

        Assert.True(await lock2.TryAcquireTransactionLockAsync(resource, TimeSpan.FromSeconds(1)));
        await tx2.CommitAsync();
    }

    [Fact]
    public async Task KeysetPagination_WithEqualTimestamps_VisitsAllRowsWithoutDuplicatesOrGaps()
    {
        string connectionString = await _fixture.CreateMigratedDatabaseAsync();
        DateTimeOffset baseUtc = new(2026, 12, 22, 10, 0, 0, TimeSpan.Zero);

        await using ServiceProvider provider = SqlServerTestFixture.BuildServiceProvider(connectionString);
        Guid[] seededIds = new Guid[7];
        DateTimeOffset[] timestamps =
        [
            baseUtc,
            baseUtc.AddSeconds(10),
            baseUtc.AddSeconds(10),
            baseUtc.AddSeconds(10),
            baseUtc.AddSeconds(20),
            baseUtc.AddSeconds(30),
            baseUtc.AddSeconds(40)
        ];

        await using (AsyncServiceScope seedScope = provider.CreateAsyncScope())
        {
            AchPayDbContext db = seedScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
            for (int i = 0; i < seededIds.Length; i++)
            {
                seededIds[i] = Guid.NewGuid();
                db.OutboxEvents.Add(AchOutboxEventEntity.Create(
                    seededIds[i],
                    "client-page",
                    "PAYMENT_SUBMITTED",
                    "AchPayment",
                    Guid.NewGuid(),
                    $"page-key-{i}",
                    "{}",
                    timestamps[i],
                    "client-page"));
            }

            await db.SaveChangesAsync();
        }

        await using AsyncServiceScope queryScope = provider.CreateAsyncScope();
        AchPayDbContext queryDb = queryScope.ServiceProvider.GetRequiredService<AchPayDbContext>();
        IKeysetCursorCodec codec = queryScope.ServiceProvider.GetRequiredService<IKeysetCursorCodec>();

        foreach (SortDirection direction in new[] { SortDirection.Descending, SortDirection.Ascending })
        {
            List<Guid> visited = [];
            string? cursor = null;

            while (true)
            {
                PagedResult<OutboxPageRow> page = await queryDb.OutboxEvents
                    .Where(e => e.ClientId == "client-page")
                    .ToPagedResultAsync(
                        new PageRequest(PageSize: 2, Cursor: cursor, Direction: direction),
                        codec,
                        e => new OutboxPageRow(e.Id, e.CreatedAt),
                        static row => new KeysetCursor(row.CreatedAt, row.Id));

                visited.AddRange(page.Items.Select(static r => r.Id));
                if (!page.HasMore)
                {
                    Assert.Null(page.NextCursor);
                    break;
                }

                Assert.NotNull(page.NextCursor);
                cursor = page.NextCursor;
            }

            Assert.Equal(seededIds.Length, visited.Count);
            Assert.Equal(seededIds.OrderBy(static id => id), visited.OrderBy(static id => id));
        }

        await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            queryDb.OutboxEvents.ToPagedResultAsync(
                new PageRequest(PageSize: 0),
                codec,
                e => e.Id,
                static id => new KeysetCursor(DateTimeOffset.UtcNow, id)));

        await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            queryDb.OutboxEvents.ToPagedResultAsync(
                new PageRequest(PageSize: 10, Cursor: "bad-cursor"),
                codec,
                e => e.Id,
                static id => new KeysetCursor(DateTimeOffset.UtcNow, id)));
    }

    [GeneratedRegex(@"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex GoBatchSplitter();

    private sealed record OutboxPageRow(Guid Id, DateTimeOffset CreatedAt);
}
