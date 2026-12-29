using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Pagination;
using AchPay.Logic.Calendar;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Inbound;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class AchInboundServiceTests
{
    [Fact]
    public async Task IngestFileAsync_EncryptsNocCorrectedData_ComputesSixBankingDayDeadline_AndAppliesToToken()
    {
        const string newAccount = "4455667788990";
        const string newRouting = "021000021";
        Guid tokenId = Guid.NewGuid();
        FixedTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 23, 15, 0, 0, TimeSpan.Zero));
        AesGcmAeadEncryptionService encryption = CreateEncryptionService();
        FakeInboundRepository repository = new();
        repository.SeedNocTokenId = tokenId;

        AchInboundService service = CreateService(repository, encryption, timeProvider);
        string raw = string.Join('\n', NachaInboundFileParserTests.BuildNocFileLines("C03", $"{newRouting}   {newAccount,-17}", 0L));

        IngestAchInboundFileResult result = await service.IngestFileAsync(new IngestAchInboundFileInput("noc.ach", raw), "client-1");

        Assert.False(result.IsReplay);
        Assert.NotNull(repository.LastPackage);
        PreparedInboundNocCommand prepared = Assert.Single(repository.LastPackage!.Nocs);
        Assert.DoesNotContain(newAccount, prepared.CorrectedDataEncrypted, StringComparison.Ordinal);
        Assert.DoesNotContain(newAccount, prepared.MaskedCorrectedDataSummary, StringComparison.Ordinal);
        Assert.Equal("****8990", prepared.MaskedCorrectedAccountNumber);
        Assert.Equal(newRouting, prepared.CorrectedRoutingNumber);
        Assert.True(prepared.TriggersComplianceHold);

        // Dec 23 (Wed) + 6 Fed banking days (skipping Dec 25 Christmas, weekends, Jan 1 New Year's Day) = Jan 4, 2027.
        Assert.Equal(new DateOnly(2027, 1, 4), prepared.ComplianceDeadlineDate);

        // Verify Apply decrypts NOC ciphertext and re-encrypts account number under AchAccountToken domain.
        ApplyAchNocResult applied = await service.ApplyNocAsync(prepared.Id, "Updated bank details", "client-1");
        Assert.True(applied.AccountTokenUpdated);
        Assert.NotNull(repository.LastTokenMutation);
        Assert.Equal(tokenId, repository.LastTokenMutation!.AccountTokenId);
        Assert.Equal(newRouting, repository.LastTokenMutation.NewRoutingNumber);
        Assert.Equal("8990", repository.LastTokenMutation.NewAccountNumberLastFour);

        string decryptedAccount = await encryption.DecryptStringAsync(
            new EncryptedPayload(repository.LastTokenMutation.NewAccountNumberEncrypted!, repository.LastTokenMutation.NewEncryptionKeyVersion!),
            new AeadContext(AeadDomains.AchAccountToken, tokenId.ToString("D")));
        Assert.Equal(newAccount, decryptedAccount);
    }

    [Fact]
    public async Task IngestFileAsync_MalformedFile_RecordsSanitizedFailedAuditRowAndThrows422()
    {
        const string secretAcct = "55443322110099";
        FixedTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));
        FakeInboundRepository repository = new();
        AchInboundService service = CreateService(repository, CreateEncryptionService(), timeProvider);

        string badContent = $"MALFORMED-{secretAcct}-RECORD";
        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(
            () => service.IngestFileAsync(new IngestAchInboundFileInput("bad.ach", badContent), "client-1"));

        Assert.NotEmpty(ex.Violations);
        Assert.NotNull(repository.LastFailedFile);
        Assert.Equal(AchInboundFileStatus.Failed, repository.LastFailedFile!.Status);
        Assert.DoesNotContain(secretAcct, repository.LastFailedFile.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(secretAcct, string.Join(' ', ex.Violations.Select(static v => v.Message)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IngestFileAsync_HoldRules_MapReturnCodesCorrectly()
    {
        FixedTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));
        FakeInboundRepository repository = new();
        AchInboundService service = CreateService(repository, CreateEncryptionService(), timeProvider);

        (string Code, AchComplianceHoldType? ExpectedType, bool BlocksDebits, bool BlocksCredits)[] cases =
        [
            ("R05", AchComplianceHoldType.UnauthorizedReturn, true, false),
            ("R07", AchComplianceHoldType.UnauthorizedReturn, true, false),
            ("R10", AchComplianceHoldType.UnauthorizedReturn, true, false),
            ("R11", AchComplianceHoldType.UnauthorizedReturn, true, false),
            ("R29", AchComplianceHoldType.UnauthorizedReturn, true, false),
            ("R51", AchComplianceHoldType.UnauthorizedReturn, true, false),
            ("R08", AchComplianceHoldType.StopPayment, true, false),
            ("R02", AchComplianceHoldType.ReinitiationBlocked, true, true),
            ("R03", AchComplianceHoldType.ReinitiationBlocked, true, true),
            ("R04", AchComplianceHoldType.ReinitiationBlocked, true, true),
            ("R01", null, false, false)
        ];

        foreach ((string code, AchComplianceHoldType? expectedType, bool blocksDebits, bool blocksCredits) in cases)
        {
            string raw = string.Join('\n', NachaInboundFileParserTests.BuildReturnFileLines(code, "021000020000101", "021000020009999", 1000, "26", null, null));
            await service.IngestFileAsync(new IngestAchInboundFileInput($"{code}.ach", raw), "client-1");
            PreparedInboundReturnCommand ret = Assert.Single(repository.LastPackage!.Returns);
            Assert.Equal(expectedType, ret.HoldType);
            Assert.Equal(blocksDebits, ret.HoldBlocksDebits);
            Assert.Equal(blocksCredits, ret.HoldBlocksCredits);
        }
    }

    [Fact]
    public async Task GetReturnRatesAsync_ComputesRolling60DayRatesAndThresholdBreaches()
    {
        FixedTimeProvider timeProvider = new(new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero));
        FakeInboundRepository repository = new()
        {
            Snapshot = new AchReturnRateSnapshot(
                TotalDebitEntryCount: 100,
                TotalDebitAmountCents: 1_000_000,
                UnauthorizedReturnCount: 1,     // 1.0% > 0.5%
                UnauthorizedReturnAmountCents: 10_000,
                AdministrativeReturnCount: 4,   // 4.0% > 3.0%
                AdministrativeReturnAmountCents: 40_000,
                OverallReturnCount: 16,         // 16.0% > 15.0%
                OverallReturnAmountCents: 160_000)
        };
        AchInboundService service = CreateService(repository, CreateEncryptionService(), timeProvider);

        AchReturnRatesRecord rates = await service.GetReturnRatesAsync("client-1", windowDays: null);

        Assert.Equal(60, rates.WindowDays);
        Assert.Equal(1.0m, rates.UnauthorizedReturnRatePercent);
        Assert.True(rates.UnauthorizedThresholdExceeded);
        Assert.Equal(4.0m, rates.AdministrativeReturnRatePercent);
        Assert.True(rates.AdministrativeThresholdExceeded);
        Assert.Equal(16.0m, rates.OverallReturnRatePercent);
        Assert.True(rates.OverallThresholdExceeded);
        Assert.True(rates.AnyThresholdExceeded);
    }

    [Fact]
    public void StartupValidator_RejectsInvalidOptions()
    {
        Assert.Throws<InvalidOperationException>(() => AchInboundStartupValidator.Validate(new AchInboundOptions
        {
            UnauthorizedReturnRateThresholdPercent = 5m,
            AdministrativeReturnRateThresholdPercent = 3m,
            OverallReturnRateThresholdPercent = 15m
        }));
        Assert.Throws<InvalidOperationException>(() => AchInboundStartupValidator.Validate(new AchInboundOptions { NocComplianceBankingDays = 0 }));
        Assert.Throws<InvalidOperationException>(() => AchInboundStartupValidator.Validate(new AchInboundOptions { ReturnRateWindowDays = 500 }));
    }

    private static AesGcmAeadEncryptionService CreateEncryptionService()
    {
        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        IOptions<AeadEncryptionOptions> options = Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{key}"
        });
        return new AesGcmAeadEncryptionService(new EnvironmentKeyRingProvider(options));
    }

    private static AchInboundService CreateService(
        FakeInboundRepository repository,
        AesGcmAeadEncryptionService encryption,
        TimeProvider timeProvider)
    {
        FederalReserveBankingCalendar calendar = new(Options.Create(new AchCalendarOptions()), timeProvider);
        return new AchInboundService(
            repository,
            new NachaInboundFileParser(),
            encryption,
            calendar,
            Options.Create(new AchInboundOptions()),
            timeProvider);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeInboundRepository : IAchInboundRepository
    {
        private readonly Dictionary<Guid, AchNotificationOfChangeEncryptedRecord> _encryptedNocs = [];
        private readonly Dictionary<Guid, AchNotificationOfChangeRecord> _publicNocs = [];

        public IngestAchInboundFilePackage? LastPackage { get; private set; }
        public AchInboundFileRecord? LastFailedFile { get; private set; }
        public AchNocTokenMutationCommand? LastTokenMutation { get; private set; }
        public Guid? SeedNocTokenId { get; set; }
        public AchReturnRateSnapshot Snapshot { get; set; } = new(0, 0, 0, 0, 0, 0, 0, 0);

        public Task<AchInboundFileRecord?> FindFileByContentSha256Async(string clientId, string contentSha256, CancellationToken cancellationToken = default)
            => Task.FromResult<AchInboundFileRecord?>(null);

        public Task<AchInboundFileRecord> RecordFailedFileAsync(AchInboundFileRecord failedFile, CancellationToken cancellationToken = default)
        {
            LastFailedFile = failedFile;
            return Task.FromResult(failedFile);
        }

        public Task<IngestAchInboundFileResult> IngestProcessedFileAtomicAsync(IngestAchInboundFilePackage package, CancellationToken cancellationToken = default)
        {
            LastPackage = package;
            List<AchNotificationOfChangeRecord> nocs = [];
            foreach (PreparedInboundNocCommand n in package.Nocs)
            {
                _encryptedNocs[n.Id] = new AchNotificationOfChangeEncryptedRecord(
                    n.Id,
                    package.File.Id,
                    SeedNocTokenId.HasValue ? Guid.NewGuid() : null,
                    SeedNocTokenId,
                    n.ChangeCode,
                    n.CorrectedDataEncrypted,
                    n.EncryptionKeyVersion,
                    SeedNocTokenId.HasValue ? AchInboundMatchStatus.Matched : AchInboundMatchStatus.Unmatched,
                    AchNocStatus.Pending,
                    package.File.CreatedBy);

                AchNotificationOfChangeRecord rec = new(
                    n.Id,
                    package.File.Id,
                    null,
                    SeedNocTokenId,
                    n.OriginalTraceNumber,
                    n.NocTraceNumber,
                    n.ChangeCode,
                    n.OriginalRdfiIdentification,
                    n.MaskedCorrectedAccountNumber,
                    n.CorrectedRoutingNumber,
                    n.CorrectedAccountType,
                    n.CorrectedTransactionCode,
                    n.MaskedCorrectedDataSummary,
                    n.ComplianceDeadlineDate,
                    AchInboundMatchStatus.Matched,
                    AchNocStatus.Pending,
                    null,
                    null,
                    null,
                    null,
                    null,
                    package.ProcessedAtUtc,
                    package.File.CreatedBy,
                    package.ProcessedAtUtc,
                    package.File.CreatedBy);
                _publicNocs[n.Id] = rec;
                nocs.Add(rec);
            }

            return Task.FromResult(new IngestAchInboundFileResult(package.File, false, [], nocs, [], 0, []));
        }

        public Task<AchNotificationOfChangeEncryptedRecord?> FindEncryptedNocByIdAsync(Guid nocId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(_encryptedNocs.GetValueOrDefault(nocId));

        public Task<ApplyAchNocResult> ApplyNocAtomicAsync(Guid nocId, string clientId, AchNocTokenMutationCommand? tokenMutation, string? resolutionNotes, DateTimeOffset appliedAtUtc, CancellationToken cancellationToken = default)
        {
            LastTokenMutation = tokenMutation;
            AchNotificationOfChangeRecord updated = _publicNocs[nocId] with { Status = AchNocStatus.Applied, AppliedAtUtc = appliedAtUtc, AppliedBy = clientId, ResolutionNotes = resolutionNotes };
            _publicNocs[nocId] = updated;
            return Task.FromResult(new ApplyAchNocResult(updated, tokenMutation is not null, [Guid.NewGuid()]));
        }

        public Task<AchReturnRateSnapshot> GetDebitReturnRateSnapshotAsync(string clientId, DateTimeOffset windowStartUtc, DateTimeOffset windowEndUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(Snapshot);

        public Task<IngestAchInboundFileResult?> GetReplayResultByFileIdAsync(Guid inboundFileId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<ConfirmAchSettlementsResult> ConfirmSettlementsAtomicAsync(string clientId, ConfirmAchSettlementsInput input, DateOnly settlementDate, TimeSpan advisoryLockTimeout, DateTimeOffset utcNow, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchInboundFileRecord?> FindFileByIdAsync(Guid inboundFileId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AchInboundFileRecord>> ListFilesAsync(string clientId, AchInboundFileListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchSettlementRecord?> FindSettlementByIdAsync(Guid settlementId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AchSettlementRecord>> ListSettlementsAsync(string clientId, AchSettlementListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchReturnRecord?> FindReturnByIdAsync(Guid returnId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AchReturnRecord>> ListReturnsAsync(string clientId, AchReturnListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchReturnRecord> ResolveReturnAsync(Guid returnId, string? resolutionNotes, string clientId, DateTimeOffset resolvedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchNotificationOfChangeRecord?> FindNocByIdAsync(Guid nocId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AchNotificationOfChangeRecord>> ListNocsAsync(string clientId, AchNocListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchNotificationOfChangeRecord> DismissNocAsync(Guid nocId, string reason, string clientId, DateTimeOffset dismissedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchComplianceHoldRecord?> FindHoldByIdAsync(Guid holdId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AchComplianceHoldRecord>> ListHoldsAsync(string clientId, AchComplianceHoldListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PagedResult<AchComplianceHoldRecord>> SearchHoldsByAccountTokenAsync(string clientId, SearchAchComplianceHoldsInput input, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AchComplianceHoldRecord> ReleaseHoldAsync(Guid holdId, string releaseReason, string clientId, DateTimeOffset releasedAtUtc, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
