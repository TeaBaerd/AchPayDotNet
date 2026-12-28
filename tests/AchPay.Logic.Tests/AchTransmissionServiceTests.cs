using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Transmissions;
using AchPay.Logic.Calendar;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Files;
using AchPay.Logic.Transmissions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class AchTransmissionServiceTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 28, 15, 25, 0, TimeSpan.Zero); // Monday 10:25 ET (before 10:30 Same-Day window 1)

    [Fact]
    public async Task TransmitFile_Accepted_ArchivesUnderSeparateDomainAndEmitsBothZeroPiiOutboxEvents()
    {
        TestHarness harness = CreateHarness(
            new StubTransport(OdfiTransmissionOutcome.Accepted),
            BaseUtc);
        AchGeneratedFileRecord file = harness.SeedGeneratedFile("client-a", new string('6', 94));

        AchFileTransmissionRecord tx = await harness.Service.TransmitFileAsync(file.Id, "client-a");

        Assert.Equal(AchTransmissionStatus.Acknowledged, tx.Status);
        Assert.Equal(AchFileStatus.Acknowledged, harness.Repository.Files[file.Id].Status);
        AchTransmittedFileArchiveRecord archive = Assert.Single(harness.Repository.Archives.Values);
        Assert.Equal(file.Id, archive.AchGeneratedFileId);

        byte[] archivedPlaintext = await harness.ContentStore.RetrieveArchivePlaintextBytesAsync(
            archive.Id,
            archive.StorageReference,
            archive.EncryptionKeyVersion,
            archive.ContentSha256);
        Assert.Equal(new string('6', 94), Encoding.ASCII.GetString(archivedPlaintext));

        string[] eventTypes = harness.Repository.OutboxEvents.Select(static e => e.EventType).ToArray();
        Assert.Contains(AchOutboxEventTypes.AchFileTransmitted, eventTypes);
        Assert.Contains(AchOutboxEventTypes.AchFileAcknowledged, eventTypes);
        Assert.All(harness.Repository.OutboxEvents, static e =>
            Assert.DoesNotContain("6666666666", e.PayloadJson, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TransmitAndRetry_TransientFailuresUseExponentialBackoffThenCascadeFailed()
    {
        TestHarness harness = CreateHarness(
            new StubTransport(OdfiTransmissionOutcome.TransientFailure),
            BaseUtc,
            new AchTransmissionOptions
            {
                MaxAttempts = 3,
                InitialRetryDelaySeconds = 30,
                MaxRetryDelaySeconds = 3600,
                RetryBackoffMultiplier = 2.0
            });
        AchGeneratedFileRecord file = harness.SeedGeneratedFile("client-a", new string('1', 94));

        AchFileTransmissionRecord attempt1 = await harness.Service.TransmitFileAsync(file.Id, "client-a");
        Assert.Equal(AchTransmissionStatus.RetryScheduled, attempt1.Status);
        Assert.Equal(BaseUtc.AddSeconds(30), attempt1.NextRetryAtUtc);
        Assert.Equal(AchFileStatus.Generated, harness.Repository.Files[file.Id].Status);

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(30));
        AchFileTransmissionRecord attempt2 = await harness.Service.RetryFileAsync(file.Id, "client-a");
        Assert.Equal(AchTransmissionStatus.RetryScheduled, attempt2.Status);
        Assert.Equal(attempt2.CompletedAtUtc!.Value.AddSeconds(60), attempt2.NextRetryAtUtc);

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(60));
        AchFileTransmissionRecord attempt3 = await harness.Service.RetryFileAsync(file.Id, "client-a");
        Assert.Equal(AchTransmissionStatus.Failed, attempt3.Status);
        Assert.Equal("RETRY_EXHAUSTED", attempt3.ErrorCode);
        Assert.Equal(AchFileStatus.Failed, harness.Repository.Files[file.Id].Status);
        Assert.Contains(harness.Repository.OutboxEvents, e => e.EventType == AchOutboxEventTypes.AchFileTransmissionFailed);
    }

    [Fact]
    public async Task CutoffWindowEvaluator_MatchesSameDayAndStandardWindowsOnBankingDaysOnly()
    {
        AchCalendarOptions calendarOptions = new();
        FederalReserveBankingCalendar calendar = new(Options.Create(calendarOptions), TimeProvider.System);
        AchTransmissionOptions txOptions = new() { CutoffDispatchLeadMinutes = 15, CutoffDispatchGraceMinutes = 5 };

        // Monday 10:25 ET -> 15:25 UTC (EST = UTC-5) -> matches Same-Day window 1 (10:30 ET)
        EvaluatedCutoffWindow? sdWindow = AchCutoffWindowEvaluator.Evaluate(
            calendar.GetSchedule(new DateTimeOffset(2026, 12, 28, 15, 25, 0, TimeSpan.Zero)),
            txOptions);
        Assert.NotNull(sdWindow);
        Assert.Equal(AchDispatchRunType.ScheduledSameDay, sdWindow.RunType);
        Assert.Equal("SD:2026-12-28:W1", sdWindow.CutoffWindowKey);
        Assert.Equal(new DateOnly(2026, 12, 28), sdWindow.MaxEffectiveEntryDateInclusive);

        // Monday 16:55 ET -> 21:55 UTC -> matches Standard cutoff (17:00 ET)
        EvaluatedCutoffWindow? stdWindow = AchCutoffWindowEvaluator.Evaluate(
            calendar.GetSchedule(new DateTimeOffset(2026, 12, 28, 21, 55, 0, TimeSpan.Zero)),
            txOptions);
        Assert.NotNull(stdWindow);
        Assert.Equal(AchDispatchRunType.ScheduledStandard, stdWindow.RunType);
        Assert.Equal("STD:2026-12-28", stdWindow.CutoffWindowKey);
        Assert.Null(stdWindow.MaxEffectiveEntryDateInclusive);

        // Saturday 10:25 ET -> null (not a banking day)
        EvaluatedCutoffWindow? weekendWindow = AchCutoffWindowEvaluator.Evaluate(
            calendar.GetSchedule(new DateTimeOffset(2026, 12, 26, 15, 25, 0, TimeSpan.Zero)),
            txOptions);
        Assert.Null(weekendWindow);
    }

    [Fact]
    public async Task ScheduledCutoffDispatch_DeduplicatesByCutoffWindowKey()
    {
        TestHarness harness = CreateHarness(new StubTransport(OdfiTransmissionOutcome.Accepted), BaseUtc);
        harness.SeedGeneratedFile("client-a", new string('5', 94));

        AchDispatchExecutionResult? first = await harness.Service.RunScheduledCutoffDispatchAsync();
        Assert.NotNull(first);
        Assert.Equal(AchDispatchRunType.ScheduledSameDay, first.Run.RunType);
        Assert.Equal("SD:2026-12-28:W1", first.Run.CutoffWindowKey);
        Assert.Single(first.Transmissions);

        AchDispatchExecutionResult? second = await harness.Service.RunScheduledCutoffDispatchAsync();
        Assert.Null(second);
    }

    [Fact]
    public async Task DispatchAsync_StopsProcessingRemainingFilesWhenLeaseIsLost()
    {
        CancellationTokenSource leaseLost = new();
        int transmitCalls = 0;
        StubTransport transport = new(OdfiTransmissionOutcome.Accepted)
        {
            OnTransmit = () =>
            {
                transmitCalls++;
                if (transmitCalls == 1)
                {
                    leaseLost.Cancel();
                }
            }
        };

        TestHarness harness = CreateHarness(transport, BaseUtc, lockLeaseLostCts: leaseLost);
        harness.SeedGeneratedFile("client-a", new string('1', 94));
        harness.SeedGeneratedFile("client-a", new string('2', 94));

        AchDispatchExecutionResult result = await harness.Service.DispatchAsync(
            new DispatchAchTransmissionsInput(),
            "client-a",
            isAdmin: false);

        Assert.Equal(1, transmitCalls);
        Assert.Equal(AchDispatchRunStatus.Failed, result.Run.Status);
        Assert.Equal("Distributed lock lease lost during dispatch.", result.Run.ErrorMessage);
    }

    [Fact]
    public async Task PollAcknowledgment_UsesActualFileNameAndCascadesRejection()
    {
        string? polledFileName = null;
        StubTransport transport = new(OdfiTransmissionOutcome.PendingAcknowledgment)
        {
            PollStatus = OdfiAcknowledgmentStatus.Rejected,
            OnPoll = req => polledFileName = req.FileName
        };

        TestHarness harness = CreateHarness(transport, BaseUtc);
        AchGeneratedFileRecord file = harness.SeedGeneratedFile("client-a", new string('9', 94), fileName: "CUSTOM-ORIG-FILE.ach");

        AchFileTransmissionRecord tx = await harness.Service.TransmitFileAsync(file.Id, "client-a");
        Assert.Equal(AchTransmissionStatus.PendingAck, tx.Status);

        AchFileTransmissionRecord polled = await harness.Service.PollAcknowledgmentAsync(tx.Id, "client-a", isAdmin: false);
        Assert.Equal("CUSTOM-ORIG-FILE.ach", polledFileName);
        Assert.Equal(AchTransmissionStatus.Rejected, polled.Status);
        Assert.Equal(AchFileStatus.Failed, harness.Repository.Files[file.Id].Status);
        Assert.Contains(harness.Repository.OutboxEvents, e => e.EventType == AchOutboxEventTypes.AchFileTransmissionRejected);
    }

    private static TestHarness CreateHarness(
        IOdfiTransport transport,
        DateTimeOffset nowUtc,
        AchTransmissionOptions? options = null,
        CancellationTokenSource? lockLeaseLostCts = null)
    {
        DistributedLockManagerTests.ManualTimeProvider timeProvider = new(nowUtc);
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        AesGcmAeadEncryptionService crypto = new(new EnvironmentKeyRingProvider(Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{keyV1}"
        })));
        MemoryBlobStore blobStore = new();
        EncryptedAchFileContentStore contentStore = new(crypto, blobStore, timeProvider, NullLogger<EncryptedAchFileContentStore>.Instance);
        FakeTransmissionRepository repository = new();
        FakeLockManager lockManager = new(lockLeaseLostCts);
        FederalReserveBankingCalendar calendar = new(Options.Create(new AchCalendarOptions()), timeProvider);

        AchTransmissionService service = new(
            repository,
            contentStore,
            transport,
            lockManager,
            calendar,
            Options.Create(options ?? new AchTransmissionOptions()),
            timeProvider,
            NullLogger<AchTransmissionService>.Instance);

        return new TestHarness(service, repository, contentStore, timeProvider);
    }

    private sealed record TestHarness(
        AchTransmissionService Service,
        FakeTransmissionRepository Repository,
        EncryptedAchFileContentStore ContentStore,
        DistributedLockManagerTests.ManualTimeProvider TimeProvider)
    {
        public AchGeneratedFileRecord SeedGeneratedFile(string clientId, string nachaLine, string fileName = "ACH-TEST.ach")
        {
            Guid fileId = Guid.NewGuid();
            byte[] bytes = Encoding.ASCII.GetBytes(nachaLine);
            StoredAchFileContentMetadata stored = ContentStore.StoreAsync(fileId, bytes, clientId).GetAwaiter().GetResult();
            DateTimeOffset now = TimeProvider.GetUtcNow();
            AchGeneratedFileRecord record = new(
                fileId,
                Guid.NewGuid(),
                fileName,
                " 021000021",
                "0123456789",
                "DEST BANK",
                "ORIG CORP",
                "REF",
                new DateOnly(2026, 12, 28),
                "1025",
                "A",
                1,
                1,
                1,
                "0021000021",
                1000,
                0,
                10,
                AchFileStatus.Generated,
                stored.StorageProvider,
                stored.StorageReference,
                stored.EncryptionKeyVersion,
                stored.ContentSha256,
                stored.PlaintextByteLength,
                now,
                now,
                clientId,
                now,
                clientId);
            Repository.Files[fileId] = record;
            return record;
        }
    }

    private sealed class StubTransport : IOdfiTransport
    {
        private readonly OdfiTransmissionOutcome _outcome;

        public StubTransport(OdfiTransmissionOutcome outcome)
        {
            _outcome = outcome;
        }

        public Action? OnTransmit { get; set; }

        public Action<OdfiAcknowledgmentPollRequest>? OnPoll { get; set; }

        public OdfiAcknowledgmentStatus PollStatus { get; set; } = OdfiAcknowledgmentStatus.Acknowledged;

        public string TransportName => AchTransmissionConstants.TransportLocalMock;

        public bool SupportsAcknowledgmentPolling => true;

        public Task<OdfiTransmissionResponse> TransmitAsync(OdfiTransmissionRequest request, CancellationToken cancellationToken = default)
        {
            OnTransmit?.Invoke();
            return Task.FromResult(new OdfiTransmissionResponse(
                _outcome,
                $"REF-{request.TransmissionId:N}",
                _outcome == OdfiTransmissionOutcome.Accepted ? "ACK" : "P01",
                "Stub response",
                200,
                _outcome == OdfiTransmissionOutcome.TransientFailure,
                DateTimeOffset.UtcNow));
        }

        public Task<OdfiAcknowledgmentResponse> PollAcknowledgmentAsync(OdfiAcknowledgmentPollRequest request, CancellationToken cancellationToken = default)
        {
            OnPoll?.Invoke(request);
            return Task.FromResult(new OdfiAcknowledgmentResponse(
                PollStatus,
                request.OdfiReferenceId,
                PollStatus == OdfiAcknowledgmentStatus.Acknowledged ? "ACK" : "REJ",
                "Poll response",
                DateTimeOffset.UtcNow));
        }
    }

    private sealed class FakeLockManager : IDistributedLockManager
    {
        private readonly CancellationTokenSource? _leaseLostCts;

        public FakeLockManager(CancellationTokenSource? leaseLostCts)
        {
            _leaseLostCts = leaseLostCts;
        }

        public Task<IDistributedLockLease?> TryAcquireWithHeartbeatAsync(
            string lockName,
            TimeSpan leaseDuration,
            TimeSpan renewInterval,
            string actor,
            CancellationToken cancellationToken = default)
        {
            IDistributedLockLease lease = new FakeLease(lockName, _leaseLostCts?.Token ?? CancellationToken.None);
            return Task.FromResult<IDistributedLockLease?>(lease);
        }

        private sealed class FakeLease(string lockName, CancellationToken leaseLostToken) : IDistributedLockLease
        {
            public Guid LockId { get; } = Guid.NewGuid();
            public string LockName { get; } = lockName;
            public string OwnerId { get; } = "test-worker";
            public DateTimeOffset AcquiredAtUtc { get; } = DateTimeOffset.UtcNow;
            public DateTimeOffset ExpiresAtUtc { get; } = DateTimeOffset.UtcNow.AddMinutes(1);
            public CancellationToken LeaseLostToken { get; } = leaseLostToken;
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class MemoryBlobStore : IAchFileEncryptedBlobStore
    {
        private readonly Dictionary<Guid, StoredEncryptedFileBlob> _blobs = [];
        public string ProviderName => "SqlServer";

        public Task<string> PutAsync(Guid fileId, string ciphertext, string encryptionKeyVersion, string contentSha256, long plaintextByteLength, string actor, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
        {
            string reference = $"mem://{fileId:D}";
            _blobs[fileId] = new StoredEncryptedFileBlob(fileId, ciphertext, encryptionKeyVersion, contentSha256, plaintextByteLength, ProviderName, reference);
            return Task.FromResult(reference);
        }

        public Task<StoredEncryptedFileBlob?> GetAsync(Guid fileId, string storageReference, CancellationToken cancellationToken = default)
        {
            _blobs.TryGetValue(fileId, out StoredEncryptedFileBlob? blob);
            return Task.FromResult(blob);
        }

        public Task DeleteAsync(Guid fileId, string storageReference, string actor, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
        {
            _blobs.Remove(fileId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTransmissionRepository : IAchTransmissionRepository
    {
        public Dictionary<Guid, AchGeneratedFileRecord> Files { get; } = [];
        public Dictionary<Guid, AchFileTransmissionRecord> Transmissions { get; } = [];
        public Dictionary<Guid, AchTransmittedFileArchiveRecord> Archives { get; } = [];
        public Dictionary<Guid, AchDispatchRunRecord> Runs { get; } = [];
        public List<AchOutboxEventDraft> OutboxEvents { get; } = [];

        public Task<AchDispatchRunRecord> CreateDispatchRunAsync(AchDispatchRunRecord run, CancellationToken cancellationToken = default)
        {
            Runs[run.Id] = run;
            return Task.FromResult(run);
        }

        public Task<AchDispatchRunRecord> CompleteDispatchRunAsync(Guid dispatchRunId, AchDispatchRunStatus status, int filesAttempted, int filesTransmitted, int filesAcknowledged, int filesRetryScheduled, int filesFailed, string? errorMessage, DateTimeOffset completedAtUtc, string actor, CancellationToken cancellationToken = default)
        {
            AchDispatchRunRecord updated = Runs[dispatchRunId] with
            {
                Status = status,
                FilesAttempted = filesAttempted,
                FilesTransmitted = filesTransmitted,
                FilesAcknowledged = filesAcknowledged,
                FilesRetryScheduled = filesRetryScheduled,
                FilesFailed = filesFailed,
                ErrorMessage = errorMessage,
                CompletedAtUtc = completedAtUtc,
                UpdatedAtUtc = completedAtUtc,
                UpdatedBy = actor
            };
            Runs[dispatchRunId] = updated;
            return Task.FromResult(updated);
        }

        public Task<bool> HasCutoffWindowExecutedAsync(string cutoffWindowKey, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(Runs.Values.Any(r => string.Equals(r.CutoffWindowKey, cutoffWindowKey, StringComparison.Ordinal)));
        }

        public Task<AchDispatchRunRecord?> FindDispatchRunByIdAsync(Guid dispatchRunId, string? requiredClientId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Runs.GetValueOrDefault(dispatchRunId));

        public Task<PagedResult<AchDispatchRunRecord>> ListDispatchRunsAsync(string? requiredClientId, AchDispatchRunListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<AchDispatchRunRecord>(Runs.Values.ToArray(), null, false, pageRequest.PageSize));

        public Task<IReadOnlyList<Guid>> ListEligibleGeneratedFileIdsAsync(string? clientIdFilter, Guid? fileHeaderTemplateIdFilter, DateOnly? maxEffectiveEntryDateInclusive, int maxCount, CancellationToken cancellationToken = default)
        {
            Guid[] ids = Files.Values
                .Where(f => f.Status == AchFileStatus.Generated && (clientIdFilter is null || f.CreatedBy == clientIdFilter))
                .Select(f => f.Id)
                .Take(maxCount)
                .ToArray();
            return Task.FromResult<IReadOnlyList<Guid>>(ids);
        }

        public Task<IReadOnlyList<Guid>> ListDueRetryFileIdsAsync(DateTimeOffset asOfUtc, int maxCount, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<IReadOnlyList<AchFileTransmissionRecord>> ListPendingAcknowledgmentTransmissionsAsync(int maxCount, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AchFileTransmissionRecord>>(Transmissions.Values.Where(t => t.Status == AchTransmissionStatus.PendingAck).ToArray());

        public Task<AchTransmissionClaimResult> ClaimFileForTransmissionAsync(Guid fileId, Guid? dispatchRunId, string transportType, int maxAttempts, bool requireRetryScheduled, string? requiredClientId, string actor, DateTimeOffset utcNow, CancellationToken cancellationToken = default)
        {
            AchGeneratedFileRecord file = Files[fileId];
            int attempt = Transmissions.Values.Count(t => t.AchGeneratedFileId == fileId) + 1;
            AchFileTransmissionRecord tx = new(Guid.NewGuid(), fileId, dispatchRunId, attempt, maxAttempts, transportType, AchTransmissionStatus.InProgress, null, null, null, null, null, utcNow, null, null, null, null, utcNow, file.CreatedBy, utcNow, actor);
            Transmissions[tx.Id] = tx;
            Files[fileId] = file with { Status = AchFileStatus.Transmitting, UpdatedAtUtc = utcNow, UpdatedBy = actor };
            return Task.FromResult(new AchTransmissionClaimResult(tx, Files[fileId]));
        }

        public Task<AchFileTransmissionRecord> CompleteTransmissionAttemptAsync(AchTransmissionCompletionCommand command, CancellationToken cancellationToken = default)
        {
            AchFileTransmissionRecord updated = Transmissions[command.TransmissionId] with
            {
                Status = command.FinalTransmissionStatus,
                OdfiReferenceId = command.OdfiReferenceId,
                AcknowledgmentCode = command.AcknowledgmentCode,
                HttpStatusCode = command.HttpStatusCode,
                ErrorCode = command.ErrorCode,
                ErrorMessage = command.ErrorMessage,
                AcknowledgedAtUtc = command.AcknowledgedAtUtc,
                NextRetryAtUtc = command.NextRetryAtUtc,
                CompletedAtUtc = command.CompletedAtUtc,
                UpdatedAtUtc = command.CompletedAtUtc,
                UpdatedBy = command.Actor
            };
            Transmissions[command.TransmissionId] = updated;
            Files[command.FileId] = Files[command.FileId] with { Status = command.FinalFileStatus, UpdatedAtUtc = command.CompletedAtUtc, UpdatedBy = command.Actor };
            if (command.ArchiveRecord is not null)
            {
                Archives[command.ArchiveRecord.Id] = command.ArchiveRecord;
            }

            OutboxEvents.AddRange(command.FileOutboxEvents);
            return Task.FromResult(updated);
        }

        public Task<AchFileTransmissionRecord> ApplyAcknowledgmentDecisionAsync(Guid transmissionId, string? requiredClientId, AchAcknowledgmentDecisionCommand command, CancellationToken cancellationToken = default)
        {
            AchFileTransmissionRecord tx = Transmissions[transmissionId];
            AchFileTransmissionRecord updated = tx with
            {
                Status = command.Accepted ? AchTransmissionStatus.Acknowledged : AchTransmissionStatus.Rejected,
                OdfiReferenceId = command.OdfiReferenceId,
                AcknowledgmentCode = command.AcknowledgmentCode,
                ErrorCode = command.ErrorCode,
                ErrorMessage = command.ErrorMessage,
                AcknowledgedAtUtc = command.Accepted ? command.OccurredAtUtc : null,
                UpdatedAtUtc = command.OccurredAtUtc,
                UpdatedBy = command.Actor
            };
            Transmissions[transmissionId] = updated;
            Files[tx.AchGeneratedFileId] = Files[tx.AchGeneratedFileId] with
            {
                Status = command.Accepted ? AchFileStatus.Acknowledged : AchFileStatus.Failed,
                UpdatedAtUtc = command.OccurredAtUtc,
                UpdatedBy = command.Actor
            };
            OutboxEvents.AddRange(command.FileOutboxEvents);
            return Task.FromResult(updated);
        }

        public Task TouchAcknowledgmentPolledAsync(Guid transmissionId, DateTimeOffset polledAtUtc, string actor, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<AchStaleRecoveryResult> RecoverStaleWorkAsync(DateTimeOffset staleTransmissionBeforeUtc, DateTimeOffset staleDispatchRunBeforeUtc, DateTimeOffset utcNow, string actor, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AchStaleRecoveryResult(0, 0, 0, 0, utcNow));

        public Task<AchFileTransmissionRecord?> FindTransmissionByIdAsync(Guid transmissionId, string? requiredClientId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Transmissions.GetValueOrDefault(transmissionId));

        public Task<string?> FindFileNameAsync(Guid fileId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Files.TryGetValue(fileId, out AchGeneratedFileRecord? f) ? f.FileName : null);

        public Task<PagedResult<AchFileTransmissionRecord>> ListTransmissionsAsync(string? requiredClientId, AchTransmissionListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<AchFileTransmissionRecord>(Transmissions.Values.ToArray(), null, false, pageRequest.PageSize));

        public Task<AchTransmittedFileArchiveRecord?> FindArchiveByIdAsync(Guid archiveId, string? requiredClientId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Archives.GetValueOrDefault(archiveId));

        public Task<PagedResult<AchTransmittedFileArchiveRecord>> ListArchivesAsync(string? requiredClientId, AchTransmittedFileArchiveListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PagedResult<AchTransmittedFileArchiveRecord>(Archives.Values.ToArray(), null, false, pageRequest.PageSize));
    }
}
