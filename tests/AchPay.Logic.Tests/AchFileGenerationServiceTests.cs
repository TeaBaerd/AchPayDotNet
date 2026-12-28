using System.Globalization;
using System.Security.Cryptography;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.Calendar;
using AchPay.Logic.Cryptography;
using AchPay.Logic.Files;
using AchPay.Logic.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class AchFileGenerationServiceTests
{
    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class Harness
    {
        public DateTimeOffset NowUtc { get; } = new(2026, 12, 28, 14, 0, 0, TimeSpan.Zero); // Mon 9:00 AM ET
        public FixedTimeProvider Clock { get; }
        public AesGcmAeadEncryptionService Crypto { get; }
        public FakeBlobStore BlobStore { get; } = new();
        public EncryptedAchFileContentStore ContentStore { get; }
        public FakeTokenRepo TokenRepo { get; } = new();
        public FakeFileTemplateRepo FileTemplateRepo { get; } = new();
        public FakeBatchTemplateRepo BatchTemplateRepo { get; } = new();
        public FakeFileRepo FileRepo { get; } = new();
        public FakeTraceAllocator TraceAllocator { get; } = new();
        public FakePreBatchValidation PreBatch { get; } = new();
        public AchFileGenerationService Service { get; }

        public Harness()
        {
            Clock = new FixedTimeProvider(NowUtc);
            string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            Crypto = new AesGcmAeadEncryptionService(new EnvironmentKeyRingProvider(Options.Create(new AeadEncryptionOptions
            {
                ActiveKeyVersion = "v1",
                Keys = $"v1:{key}"
            })));
            ContentStore = new EncryptedAchFileContentStore(Crypto, BlobStore, Clock, NullLogger<EncryptedAchFileContentStore>.Instance);
            FederalReserveBankingCalendar calendar = new(Options.Create(new AchCalendarOptions()), Clock);

            Service = new AchFileGenerationService(
                FileRepo,
                FileTemplateRepo,
                TokenRepo,
                PreBatch,
                calendar,
                TraceAllocator,
                Crypto,
                ContentStore,
                Options.Create(new AchFileGenerationOptions { AdvisoryLockTimeoutSeconds = 10 }),
                Clock,
                NullLogger<AchFileGenerationService>.Instance);
        }

        public async Task<AccountTokenEncryptedRecord> AddTokenAsync(string accountNumber, string routingNumber, string clientId = "client-a")
        {
            Guid id = Guid.NewGuid();
            EncryptedPayload enc = await Crypto.EncryptStringAsync(accountNumber, new AeadContext(AeadDomains.AchAccountToken, id.ToString("D")));
            AccountTokenEncryptedRecord rec = new(id, enc.Ciphertext, enc.KeyVersion, accountNumber[^4..], routingNumber, AccountType.Checking, "User", NowUtc, clientId);
            TokenRepo.Tokens[id] = rec;
            return rec;
        }
    }

    [Fact]
    public async Task GenerateAsync_GroupsByFileTemplateAndDateBatchTemplate_SkipsInvalidWithoutBlocking_AndRedactsOutbox()
    {
        Harness h = new();
        const string rawAccount = "009988776655";
        const string routing = "021000021";

        AccountTokenEncryptedRecord token = await h.AddTokenAsync(rawAccount, routing);
        AchFileHeaderTemplateRecord fileTpl1 = new(Guid.NewGuid(), " 021000021", "0123456789", "DEST ONE", "ORIG ONE", "F1", h.NowUtc, "client-a");
        AchFileHeaderTemplateRecord fileTpl2 = new(Guid.NewGuid(), " 011000015", "0123456789", "DEST TWO", "ORIG TWO", "F2", h.NowUtc, "client-a");
        h.FileTemplateRepo.Templates[fileTpl1.Id] = fileTpl1;
        h.FileTemplateRepo.Templates[fileTpl2.Id] = fileTpl2;

        AchBatchHeaderTemplateRecord batchTpl1 = new(Guid.NewGuid(), fileTpl1.Id, "200", "CO1", null, "0001234567", "PPD", "PAYROLL", null, "00123456", h.NowUtc, "client-a");
        AchBatchHeaderTemplateRecord batchTpl2 = new(Guid.NewGuid(), fileTpl2.Id, "220", "CO2", null, "0001234567", "CCD", "PAYABLE", null, "00123456", h.NowUtc, "client-a");
        h.BatchTemplateRepo.Templates[batchTpl1.Id] = batchTpl1;
        h.BatchTemplateRepo.Templates[batchTpl2.Id] = batchTpl2;

        DateOnly d1 = new(2026, 12, 29);
        DateOnly d2 = new(2026, 12, 30);

        AchPaymentRecord p1 = MakePayment(batchTpl1.Id, token.Id, AchPaymentDirection.Debit, 1000, d1, h.NowUtc, duplicateFlag: AchVelocityLimitConstants.DuplicateFlagValue);
        AchPaymentRecord p2 = MakePayment(batchTpl1.Id, token.Id, AchPaymentDirection.Credit, 2000, d2, h.NowUtc);
        AchPaymentRecord p3 = MakePayment(batchTpl2.Id, token.Id, AchPaymentDirection.Credit, 3000, d1, h.NowUtc);
        AchPaymentRecord pInvalid = MakePayment(batchTpl1.Id, token.Id, AchPaymentDirection.Debit, 500, d1, h.NowUtc);
        AchPaymentRecord pOrphan = MakePayment(Guid.NewGuid(), token.Id, AchPaymentDirection.Debit, 700, d1, h.NowUtc);

        h.PreBatch.SkippedIds.Add(pInvalid.Id);
        h.FileRepo.Snapshot = new AchFileGenerationSnapshot(
            [p1, p2, p3, pInvalid, pOrphan],
            new Dictionary<Guid, AchBatchHeaderTemplateRecord> { [batchTpl1.Id] = batchTpl1, [batchTpl2.Id] = batchTpl2 },
            new Dictionary<Guid, AchFileHeaderTemplateRecord> { [fileTpl1.Id] = fileTpl1, [fileTpl2.Id] = fileTpl2 },
            new Dictionary<Guid, IReadOnlySet<char>>());

        GenerateAchFilesResult result = await h.Service.GenerateAsync(new GenerateAchFilesInput(), "client-a");

        Assert.Equal(2, result.GeneratedFiles.Count);
        Assert.Equal(3, result.TotalPaymentsIncluded);
        Assert.Equal(2, result.TotalSkippedPayments);
        Assert.Contains(result.SkippedPayments, s => s.PaymentId == pInvalid.Id);
        Assert.Contains(result.SkippedPayments, s => s.PaymentId == pOrphan.Id && s.Violations.Any(v => v.Code == "INACTIVE_BATCH_HEADER_TEMPLATE"));
        Assert.Single(result.Warnings, w => w.PaymentId == p1.Id && w.Warnings.Any(x => x.Code == AchVelocityLimitConstants.DuplicateFlagValue));

        AchGeneratedFileDetailRecord file1 = Assert.Single(result.GeneratedFiles, f => f.File.AchFileHeaderTemplateId == fileTpl1.Id);
        Assert.Equal(2, file1.Batches.Count);
        Assert.Equal("A", file1.File.FileIdModifier);

        AchGeneratedFileDetailRecord file2 = Assert.Single(result.GeneratedFiles, f => f.File.AchFileHeaderTemplateId == fileTpl2.Id);
        Assert.Single(file2.Batches);
        Assert.Equal("A", file2.File.FileIdModifier);

        // Zero-PII outbox check
        foreach (AchOutboxEventDraft evt in h.FileRepo.LastPlan!.Files.SelectMany(f => f.OutboxEvents))
        {
            Assert.DoesNotContain(rawAccount, evt.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain(routing, evt.PayloadJson, StringComparison.Ordinal);
            Assert.DoesNotContain(token.Id.ToString("D"), evt.PayloadJson, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task GenerateAsync_RotatesModifiersRetainingSoftDeleted_AndReturnsConflictOn37th()
    {
        Harness h = new();
        AccountTokenEncryptedRecord token = await h.AddTokenAsync("123456789", "021000021");
        AchFileHeaderTemplateRecord fileTpl = new(Guid.NewGuid(), " 021000021", "0123456789", "DEST", "ORIG", null, h.NowUtc, "client-a");
        AchBatchHeaderTemplateRecord batchTpl = new(Guid.NewGuid(), fileTpl.Id, "225", "CO", null, "0001234567", "PPD", "DEBIT", null, "00123456", h.NowUtc, "client-a");
        h.FileTemplateRepo.Templates[fileTpl.Id] = fileTpl;
        h.BatchTemplateRepo.Templates[batchTpl.Id] = batchTpl;

        AchPaymentRecord payment = MakePayment(batchTpl.Id, token.Id, AchPaymentDirection.Debit, 100, new DateOnly(2026, 12, 29), h.NowUtc);

        // First 35 modifiers ('A'..'Z','0'..'8') already used (including soft-deleted ones).
        HashSet<char> used35 = new(AchFileGenerationConstants.FileIdModifiers.Take(35));
        h.FileRepo.Snapshot = new AchFileGenerationSnapshot(
            [payment],
            new Dictionary<Guid, AchBatchHeaderTemplateRecord> { [batchTpl.Id] = batchTpl },
            new Dictionary<Guid, AchFileHeaderTemplateRecord> { [fileTpl.Id] = fileTpl },
            new Dictionary<Guid, IReadOnlySet<char>> { [fileTpl.Id] = used35 });

        GenerateAchFilesResult res36 = await h.Service.GenerateAsync(new GenerateAchFilesInput(), "client-a");
        Assert.Equal("9", res36.GeneratedFiles[0].File.FileIdModifier);

        // All 36 exhausted -> 409 DomainConflictException
        HashSet<char> used36 = new(AchFileGenerationConstants.FileIdModifiers);
        h.FileRepo.Snapshot = h.FileRepo.Snapshot with
        {
            UsedFileIdModifiersByTemplate = new Dictionary<Guid, IReadOnlySet<char>> { [fileTpl.Id] = used36 }
        };

        await Assert.ThrowsAsync<DomainConflictException>(() =>
            h.Service.GenerateAsync(new GenerateAchFilesInput(), "client-a"));
    }

    private static AchPaymentRecord MakePayment(
        Guid batchTemplateId,
        Guid tokenId,
        AchPaymentDirection direction,
        long amountCents,
        DateOnly effectiveDate,
        DateTimeOffset now,
        string? duplicateFlag = null)
    {
        return new AchPaymentRecord(
            Guid.NewGuid(),
            Guid.NewGuid().ToString("N"),
            new string('a', 64),
            batchTemplateId,
            tokenId,
            direction,
            AchEntryType.Live,
            direction == AchPaymentDirection.Debit ? "27" : "22",
            amountCents,
            false,
            effectiveDate,
            null,
            "Recipient",
            null,
            0,
            AchPaymentStatus.Pending,
            1,
            null,
            null,
            now,
            "client-a",
            now,
            "client-a",
            [],
            duplicateFlag,
            duplicateFlag is null ? null : Guid.NewGuid());
    }

    private sealed class FakeBlobStore : IAchFileEncryptedBlobStore
    {
        public Dictionary<Guid, StoredEncryptedFileBlob> Blobs { get; } = [];
        public string ProviderName => "SqlServer";
        public Task<string> PutAsync(Guid fileId, string ciphertext, string encryptionKeyVersion, string contentSha256, long plaintextByteLength, string actor, DateTimeOffset createdAtUtc, CancellationToken cancellationToken = default)
        {
            string refStr = $"sql://{fileId:D}";
            Blobs[fileId] = new StoredEncryptedFileBlob(fileId, ciphertext, encryptionKeyVersion, contentSha256, plaintextByteLength, ProviderName, refStr);
            return Task.FromResult(refStr);
        }

        public Task<StoredEncryptedFileBlob?> GetAsync(Guid fileId, string storageReference, CancellationToken cancellationToken = default)
        {
            Blobs.TryGetValue(fileId, out StoredEncryptedFileBlob? blob);
            return Task.FromResult(blob);
        }

        public Task DeleteAsync(Guid fileId, string storageReference, string actor, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
        {
            Blobs.Remove(fileId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTokenRepo : IAccountTokenRepository
    {
        public Dictionary<Guid, AccountTokenEncryptedRecord> Tokens { get; } = [];
        public Task CreateBulkAsync(IReadOnlyList<NewAccountTokenRecord> tokens, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AccountTokenSummary?> FindSummaryAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default) => Task.FromResult<AccountTokenSummary?>(null);
        public Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenSummary>>(new Dictionary<Guid, AccountTokenSummary>());
        public Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Tokens.TryGetValue(accountTokenId, out var t) && t.CreatedBy == clientId ? t : null);
        public Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(IReadOnlyCollection<Guid> accountTokenIds, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>>(
                accountTokenIds.Distinct().Where(id => Tokens.TryGetValue(id, out var t) && t.CreatedBy == clientId).ToDictionary(id => id, id => Tokens[id]));
        public Task<bool> TrySoftDeleteBulkAsync(IReadOnlyList<Guid> accountTokenIds, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(string activeKeyVersion, int batchSize, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AccountTokenEncryptedRecord>>([]);
        public Task<bool> TryUpdateEncryptedPayloadAsync(Guid accountTokenId, string expectedKeyVersion, string newAccountNumberEncrypted, string newEncryptionKeyVersion, string updatedBy, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
    }

    private sealed class FakeFileTemplateRepo : IAchFileHeaderTemplateRepository
    {
        public Dictionary<Guid, AchFileHeaderTemplateRecord> Templates { get; } = [];
        public Task CreateAsync(AchFileHeaderTemplateRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AchFileHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Templates.TryGetValue(templateId, out var t) && t.CreatedBy == clientId ? t : null);
        public Task<bool> ExistsActiveForClientAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Templates.TryGetValue(templateId, out var t) && t.CreatedBy == clientId);
        public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(string clientId, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchFileHeaderTemplateRecord>([], null, false, pageRequest.PageSize));
        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class FakeBatchTemplateRepo : IAchBatchHeaderTemplateRepository
    {
        public Dictionary<Guid, AchBatchHeaderTemplateRecord> Templates { get; } = [];
        public Task CreateAsync(AchBatchHeaderTemplateRecord record, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(Templates.TryGetValue(templateId, out var t) && t.CreatedBy == clientId ? t : null);
        public Task<bool> HasActiveForFileHeaderTemplateAsync(Guid fileHeaderTemplateId, string clientId, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
        public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(string clientId, Guid? fileHeaderTemplateId, PageRequest pageRequest, CancellationToken cancellationToken = default)
            => Task.FromResult(new PagedResult<AchBatchHeaderTemplateRecord>([], null, false, pageRequest.PageSize));
        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class FakeTraceAllocator : ITraceSequenceAllocator
    {
        private long _next;
        public Task<long> NextSequenceValueAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(Interlocked.Increment(ref _next));
        public Task<IReadOnlyList<long>> NextSequenceRangeAsync(int count, CancellationToken cancellationToken = default)
        {
            long end = Interlocked.Add(ref _next, count);
            long start = end - count + 1;
            return Task.FromResult<IReadOnlyList<long>>(Enumerable.Range(0, count).Select(i => start + i).ToArray());
        }

        public async Task<string> NextTraceNumberAsync(string odfiIdentification, CancellationToken cancellationToken = default)
            => string.Concat(odfiIdentification, (await NextSequenceValueAsync(cancellationToken)).ToString("D7", CultureInfo.InvariantCulture));
        public async Task<IReadOnlyList<string>> NextTraceNumberRangeAsync(string odfiIdentification, int count, CancellationToken cancellationToken = default)
            => (await NextSequenceRangeAsync(count, cancellationToken)).Select(v => string.Concat(odfiIdentification, v.ToString("D7", CultureInfo.InvariantCulture))).ToArray();
    }

    private sealed class FakePreBatchValidation : IPreBatchValidationService
    {
        public HashSet<Guid> SkippedIds { get; } = [];
        public Task<AchPaymentValidationResult> ValidatePaymentAsync(Guid paymentId, string clientId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PreBatchValidationResult> ValidateBatchGroupAsync(PreBatchValidationRequest request, CancellationToken cancellationToken = default)
        {
            List<AchPaymentRecord> eligible = [];
            List<SkippedAchPaymentRecord> skipped = [];
            List<AchPaymentValidationWarningRecord> warnings = [];
            long debit = 0;
            long credit = 0;
            int count = 0;

            foreach (AchPaymentRecord p in request.CandidatePayments)
            {
                if (request.BatchHeaderTemplate is null || request.FileHeaderTemplate is null)
                {
                    skipped.Add(new SkippedAchPaymentRecord(p.Id, [new BusinessRuleViolation("achBatchHeaderTemplateId", "INACTIVE_BATCH_HEADER_TEMPLATE", "Inactive template.")]));
                    continue;
                }

                if (SkippedIds.Contains(p.Id))
                {
                    skipped.Add(new SkippedAchPaymentRecord(p.Id, [new BusinessRuleViolation("accountTokenId", "ACCOUNT_COMPLIANCE_HOLD", "Held.")]));
                    continue;
                }

                eligible.Add(p);
                count += 1 + p.Addenda.Count;
                if (p.Direction == AchPaymentDirection.Debit)
                {
                    debit += p.AmountCents;
                }
                else
                {
                    credit += p.AmountCents;
                }

                if (string.Equals(p.DuplicateFlag, AchVelocityLimitConstants.DuplicateFlagValue, StringComparison.Ordinal))
                {
                    warnings.Add(new AchPaymentValidationWarningRecord(p.Id, [new BusinessRuleViolation("duplicateFlag", AchVelocityLimitConstants.DuplicateFlagValue, "Duplicate warning.")]));
                }
            }

            return Task.FromResult(new PreBatchValidationResult(eligible, skipped, warnings, debit, credit, count, DateTimeOffset.UtcNow));
        }
    }

    private sealed class FakeFileRepo : IAchFileRepository
    {
        public AchFileGenerationSnapshot Snapshot { get; set; } = new([], new Dictionary<Guid, AchBatchHeaderTemplateRecord>(), new Dictionary<Guid, AchFileHeaderTemplateRecord>(), new Dictionary<Guid, IReadOnlySet<char>>());
        public AchFileGenerationPlan? LastPlan { get; private set; }

        public async Task<GenerateAchFilesResult> GenerateAtomicAsync(
            string clientId,
            DateOnly fileCreationDateEastern,
            DateOnly? effectiveEntryDateFilter,
            bool? sameDayFilter,
            Guid? achFileHeaderTemplateIdFilter,
            TimeSpan advisoryLockTimeout,
            Func<AchFileGenerationSnapshot, CancellationToken, Task<AchFileGenerationPlan>> planBuilder,
            Func<IReadOnlyList<AchGeneratedFileRecord>, CancellationToken, Task> onRollbackCleanupAsync,
            CancellationToken cancellationToken = default)
        {
            AchFileGenerationPlan plan = await planBuilder(Snapshot, cancellationToken);
            LastPlan = plan;
            AchGeneratedFileDetailRecord[] details = plan.Files.Select(f => new AchGeneratedFileDetailRecord(f.File, f.Batches)).ToArray();
            int included = plan.Files.Sum(f => f.TraceMappings.Count);
            return new GenerateAchFilesResult(details, plan.SkippedPayments, plan.Warnings, included, plan.SkippedPayments.Count, plan.GeneratedAtUtc);
        }

        public Task<AchGeneratedFileDetailRecord?> FindFileByIdAsync(Guid fileId, string clientId, CancellationToken cancellationToken = default) => Task.FromResult<AchGeneratedFileDetailRecord?>(null);
        public Task<PagedResult<AchGeneratedFileRecord>> ListFilesAsync(string clientId, AchFileListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PagedResult<AchFileTraceMappingRecord>?> ListTraceMappingsAsync(Guid fileId, string clientId, AchFileTraceMappingListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<AchBatchRecord?> FindBatchByIdAsync(Guid batchId, string clientId, CancellationToken cancellationToken = default) => Task.FromResult<AchBatchRecord?>(null);
        public Task<PagedResult<AchBatchRecord>> ListBatchesAsync(string clientId, AchBatchListFilter filter, PageRequest pageRequest, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
