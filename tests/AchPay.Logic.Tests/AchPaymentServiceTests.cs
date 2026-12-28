using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.Calendar;
using AchPay.Logic.Compliance;
using AchPay.Logic.Payments;
using AchPay.Logic.Validation;
using AchPay.Logic.VelocityLimits;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class AchPaymentServiceTests
{
    private static readonly DateOnly ValidEffectiveDate = new(2026, 12, 30);
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 27, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(AccountType.Checking, "CREDIT", "LIVE", 100L, "22")]
    [InlineData(AccountType.Checking, "CREDIT", "PRENOTE", 0L, "23")]
    [InlineData(AccountType.Checking, "DEBIT", "LIVE", 100L, "27")]
    [InlineData(AccountType.Checking, "DEBIT", "PRENOTE", 0L, "28")]
    [InlineData(AccountType.Savings, "CREDIT", "LIVE", 100L, "32")]
    [InlineData(AccountType.Savings, "CREDIT", "PRENOTE", 0L, "33")]
    [InlineData(AccountType.Savings, "DEBIT", "LIVE", 100L, "37")]
    [InlineData(AccountType.Savings, "DEBIT", "PRENOTE", 0L, "38")]
    public async Task CreateAsync_DerivesCorrectTransactionCode(
        AccountType accountType,
        string direction,
        string entryType,
        long amountCents,
        string expectedTransactionCode)
    {
        TestHarness harness = new();
        Guid batchTemplateId = harness.SeedBatchTemplate("client-a", "200");
        Guid tokenId = harness.SeedAccountToken("client-a", accountType);

        CreateAchPaymentResult result = await harness.Service.CreateAsync(
            BuildInput($"idem-{expectedTransactionCode}", batchTemplateId, tokenId, direction, entryType, amountCents),
            "client-a");

        Assert.Equal(CreateAchPaymentOutcome.Created, result.Outcome);
        Assert.Equal(expectedTransactionCode, result.Payment.TransactionCode);
        Assert.Equal(AchPaymentStatus.Pending, result.Payment.Status);
        Assert.Equal(1, result.Payment.StateSequence);
        Assert.Equal(TimeSpan.Zero, result.Payment.CreatedAtUtc.Offset);
        Assert.False(harness.AccountTokenRepo.FindEncryptedCalled);

        AchOutboxEventDraft outbox = Assert.Single(harness.PaymentRepo.OutboxEvents);
        Assert.Equal(AchOutboxEventTypes.PaymentSubmitted, outbox.EventType);
        Assert.DoesNotContain(tokenId.ToString("D"), outbox.PayloadJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("021000021", outbox.PayloadJson, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("220", "DEBIT", false)]
    [InlineData("220", "CREDIT", true)]
    [InlineData("225", "CREDIT", false)]
    [InlineData("225", "DEBIT", true)]
    [InlineData("200", "DEBIT", true)]
    [InlineData("200", "CREDIT", true)]
    public async Task CreateAsync_EnforcesServiceClassCodeCompatibility(
        string serviceClassCode,
        string direction,
        bool shouldSucceed)
    {
        TestHarness harness = new();
        Guid batchTemplateId = harness.SeedBatchTemplate("client-a", serviceClassCode);
        Guid tokenId = harness.SeedAccountToken("client-a", AccountType.Checking);

        CreateAchPaymentInput input = BuildInput($"idem-{serviceClassCode}-{direction}", batchTemplateId, tokenId, direction, "LIVE", 500L);

        if (shouldSucceed)
        {
            CreateAchPaymentResult result = await harness.Service.CreateAsync(input, "client-a");
            Assert.Equal(CreateAchPaymentOutcome.Created, result.Outcome);
        }
        else
        {
            BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(
                () => harness.Service.CreateAsync(input, "client-a"));
            Assert.Contains(ex.Violations, v => v.Code == "SERVICE_CLASS_DIRECTION_MISMATCH");
        }
    }

    [Theory]
    [InlineData("LIVE", 1L, true)]
    [InlineData("LIVE", 9_999_999_999L, true)]
    [InlineData("LIVE", 0L, false)]
    [InlineData("LIVE", -1L, false)]
    [InlineData("LIVE", 10_000_000_000L, false)]
    [InlineData("PRENOTE", 0L, true)]
    [InlineData("PRENOTE", 1L, false)]
    public async Task CreateAsync_ValidatesAmountCentsBounds(string entryType, long amountCents, bool shouldSucceed)
    {
        TestHarness harness = new(new AchVelocityLimitOptions
        {
            DefaultMaxSingleDebitCents = AchPaymentLimits.MaxLiveAmountCents,
            DefaultMaxBatchDebitCents = AchVelocityLimitConstants.NachaMaxBatchControlTotalCents,
            DefaultMaxDailyDebitCents = 9_999_999_999_999L,
            DefaultMaxSingleCreditCents = AchPaymentLimits.MaxLiveAmountCents,
            DefaultMaxBatchCreditCents = AchVelocityLimitConstants.NachaMaxBatchControlTotalCents,
            DefaultMaxDailyCreditCents = 9_999_999_999_999L
        });
        Guid batchTemplateId = harness.SeedBatchTemplate("client-a", "200");
        Guid tokenId = harness.SeedAccountToken("client-a", AccountType.Checking);

        CreateAchPaymentInput input = BuildInput($"idem-amt-{entryType}-{amountCents}", batchTemplateId, tokenId, "DEBIT", entryType, amountCents);

        if (shouldSucceed)
        {
            CreateAchPaymentResult result = await harness.Service.CreateAsync(input, "client-a");
            Assert.Equal(amountCents, result.Payment.AmountCents);
        }
        else
        {
            BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(
                () => harness.Service.CreateAsync(input, "client-a"));
            Assert.Contains(ex.Violations, v => v.Code == "INVALID_AMOUNT_CENTS");
        }
    }

    [Fact]
    public async Task CreateAsync_NormalizesAddendaOrderingPreservesSpacesAndEnforcesMax()
    {
        TestHarness harness = new();
        Guid batchTemplateId = harness.SeedBatchTemplate("client-a", "200", "CTX");
        Guid tokenId = harness.SeedAccountToken("client-a", AccountType.Checking);

        // Explicit out-of-order contiguous addenda sorted ascending + spaces preserved.
        CreateAchPaymentInput explicitInput = new(
            "idem-addenda-explicit",
            batchTemplateId,
            tokenId,
            "CREDIT",
            "LIVE",
            2500L,
            SameDay: true,
            ValidEffectiveDate,
            " INV-001 ",
            " Alice Example ",
            " A",
            [
                new CreateAchPaymentAddendaInput(2, null, "Second line  "),
                new CreateAchPaymentAddendaInput(1, "05", " First line")
            ]);

        CreateAchPaymentResult result = await harness.Service.CreateAsync(explicitInput, "client-a");
        Assert.Equal(" INV-001 ", result.Payment.IndividualIdentificationNumber);
        Assert.Equal(" Alice Example ", result.Payment.IndividualName);
        Assert.Equal(" A", result.Payment.DiscretionaryData);
        Assert.Equal(2, result.Payment.AddendaCount);
        Assert.Equal(1, result.Payment.Addenda[0].SequenceNumber);
        Assert.Equal(" First line", result.Payment.Addenda[0].PaymentRelatedInformation);
        Assert.Equal("05", result.Payment.Addenda[1].AddendaTypeCode);
        Assert.Equal(2, result.Payment.Addenda[1].SequenceNumber);
        Assert.Equal("Second line  ", result.Payment.Addenda[1].PaymentRelatedInformation);

        // 9,999 addenda allowed.
        CreateAchPaymentAddendaInput[] maxAddenda = Enumerable.Range(1, AchPaymentLimits.MaxAddendaCount)
            .Select(i => new CreateAchPaymentAddendaInput(null, null, $"LINE {i}"))
            .ToArray();

        CreateAchPaymentResult maxResult = await harness.Service.CreateAsync(
            BuildInput("idem-addenda-max", batchTemplateId, tokenId, "CREDIT", "LIVE", 100L, maxAddenda),
            "client-a");
        Assert.Equal(AchPaymentLimits.MaxAddendaCount, maxResult.Payment.AddendaCount);
        Assert.Equal(AchPaymentLimits.MaxAddendaCount, maxResult.Payment.Addenda[^1].SequenceNumber);

        // 10,000 addenda rejected.
        CreateAchPaymentAddendaInput[] tooMany = Enumerable.Range(1, AchPaymentLimits.MaxAddendaCount + 1)
            .Select(i => new CreateAchPaymentAddendaInput(null, null, $"LINE {i}"))
            .ToArray();
        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.Service.CreateAsync(
                BuildInput("idem-addenda-too-many", batchTemplateId, tokenId, "CREDIT", "LIVE", 100L, tooMany),
                "client-a"));
        Assert.Contains(ex.Violations, v => v.Code == "MAX_ADDENDA_EXCEEDED");

        // Gap in sequence numbers rejected.
        BusinessRuleViolationException gapEx = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.Service.CreateAsync(
                BuildInput("idem-addenda-gap", batchTemplateId, tokenId, "CREDIT", "LIVE", 100L,
                [
                    new CreateAchPaymentAddendaInput(1, "05", "Line 1"),
                    new CreateAchPaymentAddendaInput(3, "05", "Line 3")
                ]),
                "client-a"));
        Assert.Contains(gapEx.Violations, v => v.Code == "INVALID_ADDENDA_SEQUENCE_NUMBER");

        // Unsupported addenda type code rejected.
        BusinessRuleViolationException typeEx = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.Service.CreateAsync(
                BuildInput("idem-addenda-type", batchTemplateId, tokenId, "CREDIT", "LIVE", 100L,
                [
                    new CreateAchPaymentAddendaInput(null, "99", "Invalid addenda type")
                ]),
                "client-a"));
        Assert.Contains(typeEx.Violations, v => v.Code == "INVALID_ADDENDA_TYPE_CODE");
    }

    [Fact]
    public async Task CreateAsync_EnforcesIdempotencyReplayConflictAndClientIsolation()
    {
        TestHarness harness = new();
        Guid templateA = harness.SeedBatchTemplate("client-a", "200");
        Guid tokenA = harness.SeedAccountToken("client-a", AccountType.Checking);
        Guid templateB = harness.SeedBatchTemplate("client-b", "200");
        Guid tokenB = harness.SeedAccountToken("client-b", AccountType.Checking);

        CreateAchPaymentInput inputA = BuildInput("shared-key", templateA, tokenA, "DEBIT", "LIVE", 1234L);
        CreateAchPaymentResult created = await harness.Service.CreateAsync(inputA, "client-a");
        CreateAchPaymentResult replay = await harness.Service.CreateAsync(inputA, "client-a");

        Assert.Equal(CreateAchPaymentOutcome.Created, created.Outcome);
        Assert.Equal(CreateAchPaymentOutcome.IdempotentReplay, replay.Outcome);
        Assert.Equal(created.Payment.Id, replay.Payment.Id);

        // Same key with different payload -> conflict.
        CreateAchPaymentInput modified = inputA with { AmountCents = 9999L };
        await Assert.ThrowsAsync<DomainConflictException>(() => harness.Service.CreateAsync(modified, "client-a"));

        // Different client using the same key succeeds independently.
        CreateAchPaymentResult clientBCreated = await harness.Service.CreateAsync(
            BuildInput("shared-key", templateB, tokenB, "DEBIT", "LIVE", 5555L),
            "client-b");
        Assert.Equal(CreateAchPaymentOutcome.Created, clientBCreated.Outcome);
        Assert.NotEqual(created.Payment.Id, clientBCreated.Payment.Id);

        // Cross-client references return 404.
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            harness.Service.CreateAsync(BuildInput("cross-tpl", templateA, tokenB, "DEBIT", "LIVE", 100L), "client-b"));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            harness.Service.CreateAsync(BuildInput("cross-tok", templateB, tokenA, "DEBIT", "LIVE", 100L), "client-b"));
    }

    [Fact]
    public async Task CancelAndTransition_EnforceStateMachineAndEmitOutboxEvent()
    {
        TestHarness harness = new();
        Guid batchTemplateId = harness.SeedBatchTemplate("client-a", "200");
        Guid tokenId = harness.SeedAccountToken("client-a", AccountType.Checking);

        CreateAchPaymentResult p1 = await harness.Service.CreateAsync(
            BuildInput("idem-cancel", batchTemplateId, tokenId, "DEBIT", "LIVE", 2500L),
            "client-a");

        // Cross-client cancel -> 404.
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            harness.Service.CancelAsync(p1.Payment.Id, "Nope", "client-b"));

        AchPaymentRecord canceled = await harness.Service.CancelAsync(p1.Payment.Id, "Customer requested", "client-a");
        Assert.Equal(AchPaymentStatus.Canceled, canceled.Status);
        Assert.Equal(FixedNow, canceled.CanceledAtUtc);
        Assert.Equal("Customer requested", canceled.CancellationReason);
        Assert.Contains(harness.PaymentRepo.OutboxEvents, e => e.EventType == AchOutboxEventTypes.PaymentCanceled);

        // Second cancel -> 409 conflict.
        await Assert.ThrowsAsync<DomainConflictException>(() =>
            harness.Service.CancelAsync(p1.Payment.Id, "Retry", "client-a"));

        IReadOnlyList<AchPaymentStateHistoryRecord> history = await harness.Service.GetHistoryAsync(p1.Payment.Id, "client-a");
        Assert.Equal(2, history.Count);
        Assert.Null(history[0].FromStatus);
        Assert.Equal(AchPaymentStatus.Pending, history[0].ToStatus);
        Assert.Equal(AchPaymentStatus.Pending, history[1].FromStatus);
        Assert.Equal(AchPaymentStatus.Canceled, history[1].ToStatus);

        // Lifecycle transitions.
        CreateAchPaymentResult p2 = await harness.Service.CreateAsync(
            BuildInput("idem-lifecycle", batchTemplateId, tokenId, "CREDIT", "LIVE", 3000L),
            "client-a");

        await Assert.ThrowsAsync<DomainConflictException>(() =>
            harness.Service.TransitionStatusAsync(p2.Payment.Id, AchPaymentStatus.Pending, AchPaymentStatus.Settled, "system"));

        await harness.Service.TransitionStatusAsync(p2.Payment.Id, AchPaymentStatus.Pending, AchPaymentStatus.Batched, "system");
        await Assert.ThrowsAsync<DomainConflictException>(() =>
            harness.Service.CancelAsync(p2.Payment.Id, "Too late", "client-a"));
    }

    [Fact]
    public async Task ListAsync_RejectsInvertedDateRange()
    {
        TestHarness harness = new();
        AchPaymentListFilter invalid = new(
            null,
            null,
            null,
            null,
            null,
            new DateOnly(2026, 12, 31),
            new DateOnly(2026, 12, 1));

        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            harness.Service.ListAsync("client-a", invalid, new PageRequest(10, null, SortDirection.Descending)));
        Assert.Contains(ex.Violations, v => v.Code == "INVALID_DATE_RANGE");
    }

    private static CreateAchPaymentInput BuildInput(
        string idempotencyKey,
        Guid batchTemplateId,
        Guid accountTokenId,
        string direction,
        string entryType,
        long amountCents,
        IReadOnlyList<CreateAchPaymentAddendaInput>? addenda = null)
    {
        return new CreateAchPaymentInput(
            idempotencyKey,
            batchTemplateId,
            accountTokenId,
            direction,
            entryType,
            amountCents,
            SameDay: false,
            ValidEffectiveDate,
            null,
            "John Doe",
            null,
            addenda);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestHarness
    {
        public FakePaymentRepository PaymentRepo { get; } = new();
        public FakeFileHeaderTemplateRepository FileTemplateRepo { get; } = new();
        public FakeBatchTemplateRepository BatchTemplateRepo { get; } = new();
        public FakeAccountTokenRepository AccountTokenRepo { get; } = new();
        public AchPaymentService Service { get; }

        public TestHarness(AchVelocityLimitOptions? velocityLimitOptions = null)
        {
            FixedTimeProvider clock = new(FixedNow);
            FederalReserveBankingCalendar calendar = new(Options.Create(new AchCalendarOptions()), clock);
            NachaBusinessRulesValidator rulesValidator = new(Options.Create(new AchBusinessRulesOptions()));
            AchVelocityLimitOptions options = velocityLimitOptions ?? new AchVelocityLimitOptions();

            Service = new AchPaymentService(
                PaymentRepo,
                BatchTemplateRepo,
                FileTemplateRepo,
                AccountTokenRepo,
                new AchPaymentStateMachine(),
                calendar,
                rulesValidator,
                new NoOpAccountComplianceHoldChecker(),
                Options.Create(options),
                clock);
        }

        public Guid SeedBatchTemplate(string clientId, string serviceClassCode, string standardEntryClassCode = "PPD")
        {
            Guid fileId = Guid.NewGuid();
            FileTemplateRepo.Records[fileId] = new AchFileHeaderTemplateRecord(
                fileId,
                " 021000021",
                "0123456789",
                "FIRST BANK",
                "ACME CORP",
                "REF01",
                FixedNow,
                clientId);

            Guid id = Guid.NewGuid();
            BatchTemplateRepo.Records[id] = new AchBatchHeaderTemplateRecord(
                id,
                fileId,
                serviceClassCode,
                "ACME CORP",
                null,
                "1234567890",
                standardEntryClassCode,
                "PAYROLL",
                null,
                "02100002",
                FixedNow,
                clientId);
            return id;
        }

        public Guid SeedAccountToken(string clientId, AccountType accountType)
        {
            Guid id = Guid.NewGuid();
            AccountTokenRepo.Summaries[id] = (clientId, new AccountTokenSummary(
                id,
                "1234",
                "021000021",
                accountType,
                "John Doe",
                FixedNow));
            return id;
        }
    }

    private sealed class FakeFileHeaderTemplateRepository : IAchFileHeaderTemplateRepository
    {
        public Dictionary<Guid, AchFileHeaderTemplateRecord> Records { get; } = [];

        public Task CreateAsync(AchFileHeaderTemplateRecord record, CancellationToken cancellationToken = default)
        {
            Records[record.Id] = record;
            return Task.CompletedTask;
        }

        public Task<bool> ExistsActiveForClientAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Records.TryGetValue(templateId, out AchFileHeaderTemplateRecord? rec) && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal));

        public Task<AchFileHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
        {
            if (Records.TryGetValue(templateId, out AchFileHeaderTemplateRecord? rec)
                && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchFileHeaderTemplateRecord?>(rec);
            }

            return Task.FromResult<AchFileHeaderTemplateRecord?>(null);
        }

        public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(string clientId, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchFileHeaderTemplateRecord>([], null, false, pageRequest.PageSize));

        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeBatchTemplateRepository : IAchBatchHeaderTemplateRepository
    {
        public Dictionary<Guid, AchBatchHeaderTemplateRecord> Records { get; } = [];

        public Task CreateAsync(AchBatchHeaderTemplateRecord record, CancellationToken cancellationToken = default)
        {
            Records[record.Id] = record;
            return Task.CompletedTask;
        }

        public Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
        {
            if (Records.TryGetValue(templateId, out AchBatchHeaderTemplateRecord? rec)
                && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchBatchHeaderTemplateRecord?>(rec);
            }

            return Task.FromResult<AchBatchHeaderTemplateRecord?>(null);
        }

        public Task<bool> HasActiveForFileHeaderTemplateAsync(Guid fileHeaderTemplateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(string clientId, Guid? fileHeaderTemplateId, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchBatchHeaderTemplateRecord>([], null, false, pageRequest.PageSize));

        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeAccountTokenRepository : IAccountTokenRepository
    {
        public Dictionary<Guid, (string ClientId, AccountTokenSummary Summary)> Summaries { get; } = [];
        public bool FindEncryptedCalled { get; private set; }

        public Task CreateBulkAsync(IReadOnlyList<NewAccountTokenRecord> tokens, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<AccountTokenSummary?> FindSummaryAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
        {
            if (Summaries.TryGetValue(accountTokenId, out var entry)
                && string.Equals(entry.ClientId, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AccountTokenSummary?>(entry.Summary);
            }

            return Task.FromResult<AccountTokenSummary?>(null);
        }

        public Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
        {
            Dictionary<Guid, AccountTokenSummary> map = [];
            foreach (Guid id in accountTokenIds.Distinct())
            {
                if (Summaries.TryGetValue(id, out var entry)
                    && string.Equals(entry.ClientId, clientId, StringComparison.Ordinal))
                {
                    map[id] = entry.Summary;
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenSummary>>(map);
        }

        public Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
        {
            FindEncryptedCalled = true;
            return Task.FromResult<AccountTokenEncryptedRecord?>(null);
        }

        public Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
        {
            FindEncryptedCalled = true;
            return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>>(new Dictionary<Guid, AccountTokenEncryptedRecord>());
        }

        public Task<bool> TrySoftDeleteBulkAsync(IReadOnlyList<Guid> accountTokenIds, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);

        public Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(string activeKeyVersion, int batchSize, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AccountTokenEncryptedRecord>>([]);

        public Task<bool> TryUpdateEncryptedPayloadAsync(Guid accountTokenId, string expectedKeyVersion, string newAccountNumberEncrypted, string newEncryptionKeyVersion, string updatedBy, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakePaymentRepository : IAchPaymentRepository
    {
        private readonly Dictionary<Guid, AchPaymentRecord> _payments = [];
        private readonly Dictionary<Guid, List<AchPaymentStateHistoryRecord>> _history = [];
        public List<AchOutboxEventDraft> OutboxEvents { get; } = [];

        public Task<AchPaymentRecord?> FindByIdAsync(Guid paymentId, string clientId, CancellationToken cancellationToken = default)
        {
            if (_payments.TryGetValue(paymentId, out AchPaymentRecord? rec)
                && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchPaymentRecord?>(rec);
            }

            return Task.FromResult<AchPaymentRecord?>(null);
        }

        public Task<AchPaymentRecord?> FindByIdempotencyKeyAsync(string clientId, string idempotencyKey, CancellationToken cancellationToken = default)
        {
            AchPaymentRecord? existing = _payments.Values.SingleOrDefault(p =>
                string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                && string.Equals(p.IdempotencyKey, idempotencyKey, StringComparison.Ordinal));
            return Task.FromResult(existing);
        }

        public Task<AchPaymentCreationResult> CreateAtomicWithOutboxAsync(NewAchPaymentCommand command, CancellationToken cancellationToken = default)
        {
            AchPaymentRecord? existing = _payments.Values.SingleOrDefault(p =>
                string.Equals(p.CreatedBy, command.Payment.CreatedBy, StringComparison.Ordinal)
                && string.Equals(p.IdempotencyKey, command.Payment.IdempotencyKey, StringComparison.Ordinal));

            if (existing is not null)
            {
                return Task.FromResult(string.Equals(existing.RequestHash, command.Payment.RequestHash, StringComparison.Ordinal)
                    ? new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotentReplay, existing)
                    : new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotencyConflict, null));
            }

            _payments[command.Payment.Id] = command.Payment;
            _history[command.Payment.Id] = [command.InitialHistory];
            OutboxEvents.Add(command.OutboxEvent);
            return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, command.Payment));
        }

        public Task<AchPaymentCreationResult> CreateAtomicWithVelocityCheckAsync(
            AchPaymentOriginationRequest request,
            Func<AchPaymentVelocitySnapshot, AchPaymentOriginationDecision> evaluator,
            CancellationToken cancellationToken = default)
        {
            AchPaymentRecord? existing = _payments.Values.SingleOrDefault(p =>
                string.Equals(p.CreatedBy, request.ClientId, StringComparison.Ordinal)
                && string.Equals(p.IdempotencyKey, request.IdempotencyKey, StringComparison.Ordinal));

            if (existing is not null)
            {
                return Task.FromResult(string.Equals(existing.RequestHash, request.RequestHash, StringComparison.Ordinal)
                    ? new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotentReplay, existing)
                    : new AchPaymentCreationResult(AchPaymentCreationOutcome.IdempotencyConflict, null));
            }

            AchPaymentVelocityUsage usage = ComputeUsage(
                request.ClientId,
                request.AchBatchHeaderTemplateId,
                request.EffectiveEntryDate,
                request.Direction,
                request.DailyWindowStartUtc,
                request.DailyWindowEndUtc,
                excludePaymentId: null);

            Guid? duplicateId = null;
            if (request.DefaultDuplicateWindowHours > 0)
            {
                DateTimeOffset cutoff = request.OccurredAtUtc.AddHours(-request.DefaultDuplicateWindowHours);
                duplicateId = _payments.Values
                    .Where(p => string.Equals(p.CreatedBy, request.ClientId, StringComparison.Ordinal)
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

            AchPaymentOriginationDecision decision = evaluator(new AchPaymentVelocitySnapshot(
                CustomLimit: null,
                usage.BatchPendingDirectionCents,
                usage.DailyDirectionTotalCents,
                usage.DailyPaymentCount,
                duplicateId));

            if (decision.Kind == AchPaymentOriginationDecisionKind.RejectVelocity)
            {
                return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.VelocityViolation, null, decision.Violations));
            }

            if (decision.Kind == AchPaymentOriginationDecisionKind.RejectDuplicate)
            {
                return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.DuplicateRejected, null, null, decision.DuplicateOfPaymentId));
            }

            NewAchPaymentCommand command = decision.Command!;
            _payments[command.Payment.Id] = command.Payment;
            _history[command.Payment.Id] = [command.InitialHistory];
            OutboxEvents.Add(command.OutboxEvent);
            return Task.FromResult(new AchPaymentCreationResult(AchPaymentCreationOutcome.Created, command.Payment));
        }

        public Task<AchPaymentVelocityUsage> GetVelocityUsageAsync(
            string clientId,
            Guid achBatchHeaderTemplateId,
            DateOnly effectiveEntryDate,
            AchPaymentDirection direction,
            DateTimeOffset dailyWindowStartUtc,
            DateTimeOffset dailyWindowEndUtc,
            Guid? excludePaymentId = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ComputeUsage(
                clientId,
                achBatchHeaderTemplateId,
                effectiveEntryDate,
                direction,
                dailyWindowStartUtc,
                dailyWindowEndUtc,
                excludePaymentId));
        }

        private AchPaymentVelocityUsage ComputeUsage(
            string clientId,
            Guid achBatchHeaderTemplateId,
            DateOnly effectiveEntryDate,
            AchPaymentDirection direction,
            DateTimeOffset dailyWindowStartUtc,
            DateTimeOffset dailyWindowEndUtc,
            Guid? excludePaymentId)
        {
            long batchPending = _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                    && (!excludePaymentId.HasValue || p.Id != excludePaymentId.Value)
                    && p.AchBatchHeaderTemplateId == achBatchHeaderTemplateId
                    && p.EffectiveEntryDate == effectiveEntryDate
                    && p.Direction == direction
                    && p.Status == AchPaymentStatus.Pending)
                .Sum(p => p.AmountCents);

            AchPaymentRecord[] daily = _payments.Values
                .Where(p => string.Equals(p.CreatedBy, clientId, StringComparison.Ordinal)
                    && (!excludePaymentId.HasValue || p.Id != excludePaymentId.Value)
                    && p.CreatedAtUtc >= dailyWindowStartUtc
                    && p.CreatedAtUtc < dailyWindowEndUtc
                    && p.Status != AchPaymentStatus.Canceled
                    && p.Status != AchPaymentStatus.Failed)
                .ToArray();

            return new AchPaymentVelocityUsage(
                batchPending,
                daily.Where(p => p.Direction == direction).Sum(p => p.AmountCents),
                daily.Length);
        }

        public Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(string clientId, AchPaymentListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchPaymentSummaryRecord>([], null, false, pageRequest.PageSize));

        public Task<IReadOnlyList<AchPaymentStateHistoryRecord>?> GetHistoryAsync(Guid paymentId, string clientId, CancellationToken cancellationToken = default)
        {
            if (!_payments.TryGetValue(paymentId, out AchPaymentRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<IReadOnlyList<AchPaymentStateHistoryRecord>?>(null);
            }

            return Task.FromResult<IReadOnlyList<AchPaymentStateHistoryRecord>?>(_history[paymentId].ToArray());
        }

        public Task<AchPaymentTransitionResult> TryTransitionStatusAsync(AchPaymentTransitionRequest request, CancellationToken cancellationToken = default)
        {
            if (!_payments.TryGetValue(request.PaymentId, out AchPaymentRecord? existing)
                || (request.RequiredClientId is not null && !string.Equals(existing.CreatedBy, request.RequiredClientId, StringComparison.Ordinal)))
            {
                return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.NotFound, null, null));
            }

            if (existing.Status != request.ExpectedFromStatus)
            {
                return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.StatusMismatch, null, existing.Status));
            }

            int nextSeq = existing.StateSequence + 1;
            AchPaymentRecord updated = existing with
            {
                Status = request.ToStatus,
                StateSequence = nextSeq,
                CanceledAtUtc = request.ToStatus == AchPaymentStatus.Canceled ? request.OccurredAtUtc : existing.CanceledAtUtc,
                CancellationReason = request.ToStatus == AchPaymentStatus.Canceled ? request.Reason : existing.CancellationReason,
                UpdatedAtUtc = request.OccurredAtUtc,
                UpdatedBy = request.Actor
            };

            _payments[request.PaymentId] = updated;
            _history[request.PaymentId].Add(new AchPaymentStateHistoryRecord(
                Guid.NewGuid(),
                request.PaymentId,
                nextSeq,
                request.ExpectedFromStatus,
                request.ToStatus,
                request.Reason,
                request.OccurredAtUtc,
                request.Actor));

            if (request.OutboxEvent is not null)
            {
                OutboxEvents.Add(request.OutboxEvent);
            }

            return Task.FromResult(new AchPaymentTransitionResult(AchPaymentTransitionOutcome.Transitioned, updated, request.ToStatus));
        }
    }
}
