using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.Calendar;
using AchPay.Logic.Payments;
using AchPay.Logic.Validation;
using AchPay.Logic.VelocityLimits;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class AchVelocityLimitAndPreBatchValidationTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero); // Sunday 10:00 EST
    private static readonly DateOnly ValidEffectiveDate = new(2026, 12, 30);

    [Fact]
    public async Task VelocityLimitService_EnforcesHierarchyCeilingsWindowActionAndDelete404()
    {
        FakeVelocityLimitRepository repo = new();
        AchVelocityLimitService service = new(repo, Options.Create(new AchVelocityLimitOptions()), new FixedTimeProvider(FixedNow));

        // Default returned when no custom limit exists.
        AchVelocityLimitRecord defaults = await service.GetEffectiveAsync("client-a");
        Assert.False(defaults.IsCustom);
        Assert.Equal(DuplicatePaymentAction.Reject, defaults.DuplicateAction);

        // Delete when no custom record -> 404.
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.DeleteAsync("client-a"));

        // Invalid hierarchy, ceiling, window, action -> 422.
        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            service.UpsertAsync(
                new UpsertAchVelocityLimitInput(
                    MaxSingleDebitCents: 5000,
                    MaxBatchDebitCents: 4000,
                    MaxDailyDebitCents: 3000,
                    MaxSingleCreditCents: 10_000_000_000L, // > ceiling
                    MaxBatchCreditCents: 10_000_000_000L,
                    MaxDailyCreditCents: 10_000_000_000L,
                    MaxDailyPaymentCount: 0,
                    DuplicateWindowHours: 721,
                    DuplicateAction: "WARN"),
                "client-a"));

        Assert.Contains(ex.Violations, v => v.Code == "VELOCITY_HIERARCHY_VIOLATION");
        Assert.Contains(ex.Violations, v => v.Code == "VELOCITY_CEILING_EXCEEDED");
        Assert.Contains(ex.Violations, v => v.Code == "INVALID_VELOCITY_LIMIT");
        Assert.Contains(ex.Violations, v => v.Code == "INVALID_DUPLICATE_WINDOW_HOURS");
        Assert.Contains(ex.Violations, v => v.Code == "INVALID_DUPLICATE_ACTION");

        // Valid upsert -> custom persisted; delete -> reverts to defaults.
        AchVelocityLimitRecord saved = await service.UpsertAsync(
            new UpsertAchVelocityLimitInput(1000, 2000, 3000, 1000, 2000, 3000, 5, 12, "FLAG"),
            "client-a");
        Assert.True(saved.IsCustom);
        Assert.Equal(DuplicatePaymentAction.Flag, saved.DuplicateAction);

        await service.DeleteAsync("client-a");
        AchVelocityLimitRecord reverted = await service.GetEffectiveAsync("client-a");
        Assert.False(reverted.IsCustom);
    }

    [Fact]
    public async Task PaymentOrigination_EnforcesVelocityCapsDuplicateModesAndComplianceHolds()
    {
        TestHarness harness = new();
        (Guid fileId, Guid batchId) = harness.SeedTemplates("client-a");
        Guid tokenId = harness.SeedToken("client-a");
        _ = fileId;

        await harness.VelocityService.UpsertAsync(
            new UpsertAchVelocityLimitInput(
                MaxSingleDebitCents: 1000,
                MaxBatchDebitCents: 2000,
                MaxDailyDebitCents: 2500,
                MaxSingleCreditCents: 1000,
                MaxBatchCreditCents: 2000,
                MaxDailyCreditCents: 2500,
                MaxDailyPaymentCount: 3,
                DuplicateWindowHours: 24,
                DuplicateAction: "REJECT"),
            "client-a");

        // Single-entry cap breach -> 422.
        BusinessRuleViolationException singleEx = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.PaymentService.CreateAsync(BuildInput("k-big", batchId, tokenId, 1001), "client-a"));
        Assert.Contains(singleEx.Violations, v => v.Code == "VELOCITY_SINGLE_DEBIT_LIMIT_EXCEEDED");

        // First valid debit succeeds.
        CreateAchPaymentResult first = await harness.PaymentService.CreateAsync(BuildInput("k-1", batchId, tokenId, 1000), "client-a");
        Assert.Null(first.Payment.DuplicateFlag);

        // Duplicate under REJECT -> 409.
        await Assert.ThrowsAsync<DomainConflictException>(() =>
            harness.PaymentService.CreateAsync(BuildInput("k-dup-reject", batchId, tokenId, 1000), "client-a"));

        // Canceled payment does NOT trigger duplicate.
        await harness.PaymentService.CancelAsync(first.Payment.Id, "oops", "client-a");
        CreateAchPaymentResult afterCancel = await harness.PaymentService.CreateAsync(BuildInput("k-after-cancel", batchId, tokenId, 1000), "client-a");
        Assert.Null(afterCancel.Payment.DuplicateFlag);

        // Switch to FLAG -> duplicate persists FLAGGED_DUPLICATE and emits PII-free outbox flag.
        await harness.VelocityService.UpsertAsync(
            new UpsertAchVelocityLimitInput(1000, 2000, 2500, 1000, 2000, 2500, 3, 24, "FLAG"),
            "client-a");
        CreateAchPaymentResult flagged = await harness.PaymentService.CreateAsync(BuildInput("k-dup-flag", batchId, tokenId, 1000), "client-a");
        Assert.Equal(AchVelocityLimitConstants.DuplicateFlagValue, flagged.Payment.DuplicateFlag);
        Assert.Equal(afterCancel.Payment.Id, flagged.Payment.DuplicateOfPaymentId);
        Assert.Contains("FLAGGED_DUPLICATE", harness.PaymentRepo.OutboxEvents[^1].PayloadJson, StringComparison.Ordinal);

        // Third debit exceeds batch cap (2000) -> 422.
        BusinessRuleViolationException batchEx = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.PaymentService.CreateAsync(BuildInput("k-batch-cap", batchId, tokenId, 500), "client-a"));
        Assert.Contains(batchEx.Violations, v => v.Code == "VELOCITY_BATCH_DEBIT_LIMIT_EXCEEDED");

        // Disable duplicate window (0h) -> distinct amount allowed on another token with credit direction, but hold blocks debit.
        Guid heldTokenId = harness.SeedToken("client-a");
        harness.HoldChecker.Holds[heldTokenId] =
        [
            new AccountComplianceHoldInfo(Guid.NewGuid(), heldTokenId, "UNAUTHORIZED_RETURN", BlocksDebits: true, BlocksCredits: false, FixedNow)
        ];
        BusinessRuleViolationException holdEx = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.PaymentService.CreateAsync(BuildInput("k-held", batchId, heldTokenId, 100), "client-a"));
        Assert.Contains(holdEx.Violations, v => v.Code == "ACCOUNT_COMPLIANCE_HOLD");

        // DuplicateWindowHours = 0 disables duplicate check.
        await harness.VelocityService.UpsertAsync(
            new UpsertAchVelocityLimitInput(1000, 5000, 5000, 1000, 5000, 5000, 10, 0, "REJECT"),
            "client-a");
        CreateAchPaymentResult noDupCheck = await harness.PaymentService.CreateAsync(BuildInput("k-no-dup", batchId, tokenId, 1000), "client-a");
        Assert.Null(noDupCheck.Payment.DuplicateFlag);
    }

    [Fact]
    public async Task ValidatePaymentAndBatchGroup_SkipsInvalidPaymentsUsesBatchedLookupsAndFlagsDuplicates()
    {
        TestHarness harness = new();
        (Guid fileId, Guid batchId) = harness.SeedTemplates("client-a");
        Guid goodToken = harness.SeedToken("client-a");
        Guid deletedToken = harness.SeedToken("client-a");
        Guid heldToken = harness.SeedToken("client-a");

        await harness.VelocityService.UpsertAsync(
            new UpsertAchVelocityLimitInput(1000, 5000, 5000, 1000, 5000, 5000, 20, 24, "FLAG"),
            "client-a");

        // Advance clock so deterministic (CreatedAtUtc, Id) ordering processes p1 before p1Dup.
        CreateAchPaymentResult p1 = await harness.PaymentService.CreateAsync(BuildInput("v1", batchId, goodToken, 800), "client-a");
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        CreateAchPaymentResult p1Dup = await harness.PaymentService.CreateAsync(BuildInput("v1-dup", batchId, goodToken, 800), "client-a");
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        CreateAchPaymentResult pDeleted = await harness.PaymentService.CreateAsync(BuildInput("v-del", batchId, deletedToken, 200), "client-a");
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        CreateAchPaymentResult pHeld = await harness.PaymentService.CreateAsync(BuildInput("v-hold", batchId, heldToken, 200), "client-a");
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        CreateAchPaymentResult pSmall = await harness.PaymentService.CreateAsync(BuildInput("v-small", batchId, goodToken, 600), "client-a");

        // Post-origination mutations: tighten batch cap to 1500, soft-delete token, and add compliance hold.
        await harness.VelocityService.UpsertAsync(
            new UpsertAchVelocityLimitInput(1000, 1500, 5000, 1000, 5000, 5000, 20, 24, "FLAG"),
            "client-a");
        harness.TokenRepo.DeletedIds.Add(deletedToken);
        harness.HoldChecker.Holds[heldToken] =
        [
            new AccountComplianceHoldInfo(Guid.NewGuid(), heldToken, "STOP_PAYMENT", BlocksDebits: true, BlocksCredits: false, FixedNow)
        ];

        // Single payment validation catches deleted token & surfaces FLAGGED_DUPLICATE warning.
        AchPaymentValidationResult delVal = await harness.ValidationService.ValidatePaymentAsync(pDeleted.Payment.Id, "client-a");
        Assert.False(delVal.Valid);
        Assert.Contains(delVal.Violations, v => v.Code == "INACTIVE_ACCOUNT_TOKEN");

        AchPaymentValidationResult dupVal = await harness.ValidationService.ValidatePaymentAsync(p1Dup.Payment.Id, "client-a");
        Assert.Contains(dupVal.Warnings, w => w.Code == AchVelocityLimitConstants.DuplicateFlagValue);

        // Batch validation uses 1 batched token lookup and 1 batched hold lookup (no N+1).
        harness.TokenRepo.FindSummariesByIdsCalls = 0;
        harness.HoldChecker.BatchHoldCalls = 0;

        PreBatchValidationResult batchResult = await harness.ValidationService.ValidateBatchGroupAsync(
            new PreBatchValidationRequest(
                "client-a",
                harness.FileRepo.Records[fileId],
                harness.BatchRepo.Records[batchId],
                ValidEffectiveDate,
                [p1.Payment, p1Dup.Payment, pDeleted.Payment, pHeld.Payment, pSmall.Payment]));

        Assert.Equal(1, harness.TokenRepo.FindSummariesByIdsCalls);
        Assert.Equal(1, harness.HoldChecker.BatchHoldCalls);

        // p1 (800) + pSmall (600) = 1400 fit under 1500 batch cap; p1Dup (800) overflows batch cap; pDeleted & pHeld skipped.
        Assert.Equal(2, batchResult.EligiblePayments.Count);
        Assert.Equal(1400L, batchResult.TotalDebitCents);
        Assert.Equal(2, batchResult.TotalEntryAndAddendaCount);
        Assert.Equal(3, batchResult.SkippedPayments.Count);
        Assert.Contains(batchResult.SkippedPayments, s => s.PaymentId == p1Dup.Payment.Id && s.Violations.Any(v => v.Code == "VELOCITY_BATCH_DEBIT_LIMIT_EXCEEDED"));
        Assert.Contains(batchResult.SkippedPayments, s => s.PaymentId == pDeleted.Payment.Id && s.Violations.Any(v => v.Code == "INACTIVE_ACCOUNT_TOKEN"));
        Assert.Contains(batchResult.SkippedPayments, s => s.PaymentId == pHeld.Payment.Id && s.Violations.Any(v => v.Code == "ACCOUNT_COMPLIANCE_HOLD"));
    }

    private static CreateAchPaymentInput BuildInput(string key, Guid batchId, Guid tokenId, long amountCents)
    {
        return new CreateAchPaymentInput(
            key,
            batchId,
            tokenId,
            "DEBIT",
            "LIVE",
            amountCents,
            SameDay: false,
            ValidEffectiveDate,
            null,
            "Alice",
            null,
            null);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class TestHarness
    {
        public FixedTimeProvider Clock { get; } = new(FixedNow);
        public FakeVelocityLimitRepository VelocityRepo { get; } = new();
        public FakeFileHeaderRepository FileRepo { get; } = new();
        public FakeBatchHeaderRepository BatchRepo { get; } = new();
        public FakeAccountTokenRepository TokenRepo { get; } = new();
        public FakeHoldChecker HoldChecker { get; } = new();
        public FakePaymentRepository PaymentRepo { get; }
        public AchVelocityLimitService VelocityService { get; }
        public AchPaymentService PaymentService { get; }
        public PreBatchValidationService ValidationService { get; }

        public TestHarness()
        {
            FixedTimeProvider clock = Clock;
            AchVelocityLimitOptions velOpts = new();
            FederalReserveBankingCalendar calendar = new(Options.Create(new AchCalendarOptions()), clock);
            NachaBusinessRulesValidator rules = new(Options.Create(new AchBusinessRulesOptions()));

            PaymentRepo = new FakePaymentRepository(VelocityRepo);
            VelocityService = new AchVelocityLimitService(VelocityRepo, Options.Create(velOpts), clock);
            PaymentService = new AchPaymentService(
                PaymentRepo,
                BatchRepo,
                FileRepo,
                TokenRepo,
                new AchPaymentStateMachine(),
                calendar,
                rules,
                HoldChecker,
                Options.Create(velOpts),
                clock);
            ValidationService = new PreBatchValidationService(
                PaymentRepo,
                BatchRepo,
                FileRepo,
                TokenRepo,
                calendar,
                rules,
                HoldChecker,
                VelocityService,
                clock);
        }

        public (Guid FileId, Guid BatchId) SeedTemplates(string clientId)
        {
            Guid fileId = Guid.NewGuid();
            FileRepo.Records[fileId] = new AchFileHeaderTemplateRecord(
                fileId, " 021000021", "0123456789", "BANK", "ACME", "REF1", FixedNow, clientId);
            Guid batchId = Guid.NewGuid();
            BatchRepo.Records[batchId] = new AchBatchHeaderTemplateRecord(
                batchId, fileId, "200", "ACME CORP", null, "1234567890", "PPD", "PAYROLL", null, "02100002", FixedNow, clientId);
            return (fileId, batchId);
        }

        public Guid SeedToken(string clientId)
        {
            Guid id = Guid.NewGuid();
            TokenRepo.Records[id] = (clientId, new AccountTokenSummary(id, "1234", "021000021", AccountType.Checking, "Alice", FixedNow));
            return id;
        }
    }

    private sealed class FakeVelocityLimitRepository : IAchVelocityLimitRepository
    {
        public Dictionary<string, AchVelocityLimitRecord> Limits { get; } = new(StringComparer.Ordinal);

        public Task<AchVelocityLimitRecord?> FindByClientIdAsync(string clientId, CancellationToken cancellationToken = default)
        {
            Limits.TryGetValue(clientId, out AchVelocityLimitRecord? rec);
            return Task.FromResult(rec);
        }

        public Task<AchVelocityLimitRecord> UpsertAsync(AchVelocityLimitRecord record, TimeSpan advisoryLockTimeout, CancellationToken cancellationToken = default)
        {
            AchVelocityLimitRecord saved = record with { Id = record.Id ?? Guid.NewGuid(), IsCustom = true };
            Limits[record.ClientId] = saved;
            return Task.FromResult(saved);
        }

        public Task<bool> TrySoftDeleteAsync(string clientId, DateTimeOffset removedAtUtc, TimeSpan advisoryLockTimeout, CancellationToken cancellationToken = default)
            => Task.FromResult(Limits.Remove(clientId));
    }

    private sealed class FakeFileHeaderRepository : IAchFileHeaderTemplateRepository
    {
        public Dictionary<Guid, AchFileHeaderTemplateRecord> Records { get; } = [];
        public Task CreateAsync(AchFileHeaderTemplateRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> ExistsActiveForClientAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Records.ContainsKey(templateId));
        public Task<AchFileHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Records.TryGetValue(templateId, out AchFileHeaderTemplateRecord? rec) && rec.CreatedBy == clientId ? rec : null);
        public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(string clientId, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchFileHeaderTemplateRecord>([], null, false, pageRequest.PageSize));
        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeBatchHeaderRepository : IAchBatchHeaderTemplateRepository
    {
        public Dictionary<Guid, AchBatchHeaderTemplateRecord> Records { get; } = [];
        public Task CreateAsync(AchBatchHeaderTemplateRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Records.TryGetValue(templateId, out AchBatchHeaderTemplateRecord? rec) && rec.CreatedBy == clientId ? rec : null);
        public Task<bool> HasActiveForFileHeaderTemplateAsync(Guid fileHeaderTemplateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
        public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(string clientId, Guid? fileHeaderTemplateId, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchBatchHeaderTemplateRecord>([], null, false, pageRequest.PageSize));
        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeAccountTokenRepository : IAccountTokenRepository
    {
        public Dictionary<Guid, (string ClientId, AccountTokenSummary Summary)> Records { get; } = [];
        public HashSet<Guid> DeletedIds { get; } = [];
        public int FindSummariesByIdsCalls { get; set; }

        public Task CreateBulkAsync(IReadOnlyList<NewAccountTokenRecord> tokens, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AccountTokenSummary?> FindSummaryAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(!DeletedIds.Contains(accountTokenId) && Records.TryGetValue(accountTokenId, out var e) && e.ClientId == clientId ? e.Summary : null);
        public Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
        {
            FindSummariesByIdsCalls++;
            Dictionary<Guid, AccountTokenSummary> map = [];
            foreach (Guid id in accountTokenIds.Distinct())
            {
                if (!DeletedIds.Contains(id) && Records.TryGetValue(id, out var e) && e.ClientId == clientId)
                {
                    map[id] = e.Summary;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenSummary>>(map);
        }

        public Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult<AccountTokenEncryptedRecord?>(null);
        public Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>>(new Dictionary<Guid, AccountTokenEncryptedRecord>());
        public Task<bool> TrySoftDeleteBulkAsync(IReadOnlyList<Guid> accountTokenIds, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
        public Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(string activeKeyVersion, int batchSize, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AccountTokenEncryptedRecord>>([]);
        public Task<bool> TryUpdateEncryptedPayloadAsync(Guid accountTokenId, string expectedKeyVersion, string newAccountNumberEncrypted, string newEncryptionKeyVersion, string updatedBy, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeHoldChecker : IAccountComplianceHoldChecker
    {
        public Dictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>> Holds { get; } = [];
        public int BatchHoldCalls { get; set; }

        public Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AccountComplianceHoldInfo>>(Holds.TryGetValue(accountTokenId, out var list) ? list : []);

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
        {
            BatchHoldCalls++;
            Dictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>> map = [];
            foreach (Guid id in accountTokenIds.Distinct())
            {
                if (Holds.TryGetValue(id, out var list))
                {
                    map[id] = list;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>>(map);
        }
    }

    private sealed class FakePaymentRepository(FakeVelocityLimitRepository velocityRepo) : IAchPaymentRepository
    {
        private readonly Dictionary<Guid, AchPaymentRecord> _payments = [];
        public List<AchOutboxEventDraft> OutboxEvents { get; } = [];

        public Task<AchPaymentRecord?> FindByIdAsync(Guid paymentId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(_payments.TryGetValue(paymentId, out AchPaymentRecord? rec) && rec.CreatedBy == clientId ? rec : null);

        public Task<AchPaymentRecord?> FindByIdempotencyKeyAsync(string clientId, string idempotencyKey, CancellationToken cancellationToken = default)
            => Task.FromResult(_payments.Values.SingleOrDefault(p => p.CreatedBy == clientId && p.IdempotencyKey == idempotencyKey));

        public Task<AchPaymentCreationResult> CreateAtomicWithOutboxAsync(NewAchPaymentCommand command, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<AchPaymentCreationResult> CreateAtomicWithVelocityCheckAsync(
            AchPaymentOriginationRequest request,
            Func<AchPaymentVelocitySnapshot, AchPaymentOriginationDecision> evaluator,
            CancellationToken cancellationToken = default)
        {
            velocityRepo.Limits.TryGetValue(request.ClientId, out AchVelocityLimitRecord? custom);
            int window = custom?.DuplicateWindowHours ?? request.DefaultDuplicateWindowHours;
            AchPaymentVelocityUsage usage = ComputeUsage(request.ClientId, request.AchBatchHeaderTemplateId, request.EffectiveEntryDate, request.Direction, request.DailyWindowStartUtc, request.DailyWindowEndUtc, null);

            Guid? dupId = null;
            if (window > 0)
            {
                DateTimeOffset cutoff = request.OccurredAtUtc.AddHours(-window);
                dupId = _payments.Values
                    .Where(p => p.CreatedBy == request.ClientId
                        && p.AchBatchHeaderTemplateId == request.AchBatchHeaderTemplateId
                        && p.AccountTokenId == request.AccountTokenId
                        && p.Direction == request.Direction
                        && p.EntryType == request.EntryType
                        && p.AmountCents == request.AmountCents
                        && p.EffectiveEntryDate == request.EffectiveEntryDate
                        && p.CreatedAtUtc >= cutoff
                        && p.Status != AchPaymentStatus.Canceled
                        && p.Status != AchPaymentStatus.Failed)
                    .OrderByDescending(p => p.CreatedAtUtc)
                    .Select(p => (Guid?)p.Id)
                    .FirstOrDefault();
            }

            AchPaymentOriginationDecision decision = evaluator(new AchPaymentVelocitySnapshot(custom, usage.BatchPendingDirectionCents, usage.DailyDirectionTotalCents, usage.DailyPaymentCount, dupId));
            if (decision.Kind == AchPaymentOriginationDecisionKind.RejectVelocity)
            {
                return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.VelocityViolation, null, decision.Violations));
            }

            if (decision.Kind == AchPaymentOriginationDecisionKind.RejectDuplicate)
            {
                return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.DuplicateRejected, null, null, decision.DuplicateOfPaymentId));
            }

            NewAchPaymentCommand cmd = decision.Command!;
            _payments[cmd.Payment.Id] = cmd.Payment;
            OutboxEvents.Add(cmd.OutboxEvent);
            return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, cmd.Payment));
        }

        public Task<AchPaymentVelocityUsage> GetVelocityUsageAsync(string clientId, Guid achBatchHeaderTemplateId, DateOnly effectiveEntryDate, AchPaymentDirection direction, DateTimeOffset dailyWindowStartUtc, DateTimeOffset dailyWindowEndUtc, Guid? excludePaymentId = null, CancellationToken cancellationToken = default)
            => Task.FromResult(ComputeUsage(clientId, achBatchHeaderTemplateId, effectiveEntryDate, direction, dailyWindowStartUtc, dailyWindowEndUtc, excludePaymentId));

        public Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(string clientId, AchPaymentListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchPaymentSummaryRecord>([], null, false, pageRequest.PageSize));

        public Task<IReadOnlyList<AchPaymentStateHistoryRecord>?> GetHistoryAsync(Guid paymentId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AchPaymentStateHistoryRecord>?>(null);

        public Task<AchPaymentTransitionResult> TryTransitionStatusAsync(AchPaymentTransitionRequest request, CancellationToken cancellationToken = default)
        {
            if (!_payments.TryGetValue(request.PaymentId, out AchPaymentRecord? existing))
            {
                return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.NotFound, null, null));
            }

            AchPaymentRecord updated = existing with
            {
                Status = request.ToStatus,
                StateSequence = existing.StateSequence + 1,
                CanceledAtUtc = request.ToStatus == AchPaymentStatus.Canceled ? request.OccurredAtUtc : existing.CanceledAtUtc,
                CancellationReason = request.ToStatus == AchPaymentStatus.Canceled ? request.Reason : existing.CancellationReason,
                UpdatedAtUtc = request.OccurredAtUtc,
                UpdatedBy = request.Actor
            };
            _payments[request.PaymentId] = updated;
            return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.Transitioned, updated, request.ToStatus));
        }

        private AchPaymentVelocityUsage ComputeUsage(string clientId, Guid batchId, DateOnly effDate, AchPaymentDirection dir, DateTimeOffset startUtc, DateTimeOffset endUtc, Guid? excludeId)
        {
            long batchPending = _payments.Values
                .Where(p => p.CreatedBy == clientId && (!excludeId.HasValue || p.Id != excludeId.Value) && p.AchBatchHeaderTemplateId == batchId && p.EffectiveEntryDate == effDate && p.Direction == dir && p.Status == AchPaymentStatus.Pending)
                .Sum(p => p.AmountCents);
            AchPaymentRecord[] daily = _payments.Values
                .Where(p => p.CreatedBy == clientId && (!excludeId.HasValue || p.Id != excludeId.Value) && p.CreatedAtUtc >= startUtc && p.CreatedAtUtc < endUtc && p.Status != AchPaymentStatus.Canceled && p.Status != AchPaymentStatus.Failed)
                .ToArray();
            return new AchPaymentVelocityUsage(batchPending, daily.Where(p => p.Direction == dir).Sum(p => p.AmountCents), daily.Length);
        }
    }
}
