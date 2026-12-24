using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;
using AchPay.Logic.Templates;

namespace AchPay.Logic.Tests;

public sealed class AchHeaderTemplateServiceTests
{
    private const string ValidImmediateDestination = " 021000021";
    private const string ValidImmediateOrigin = "0123456789";
    private const string ValidOdfi = "02100002";

    private static (AchFileHeaderTemplateService FileService, AchBatchHeaderTemplateService BatchService, FakeFileHeaderRepo FileRepo, FakeBatchHeaderRepo BatchRepo) CreateSut()
    {
        FakeFileHeaderRepo fileRepo = new();
        FakeBatchHeaderRepo batchRepo = new(fileRepo);
        FixedTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero));
        AchFileHeaderTemplateService fileService = new(fileRepo, batchRepo, clock);
        AchBatchHeaderTemplateService batchService = new(batchRepo, fileRepo, clock);
        return (fileService, batchService, fileRepo, batchRepo);
    }

    [Fact]
    public async Task CreateFileHeader_PreservesLeadingSpaceAndLeadingZero()
    {
        (AchFileHeaderTemplateService fileService, _, _, _) = CreateSut();

        AchFileHeaderTemplateRecord created = await fileService.CreateAsync(
            new CreateAchFileHeaderTemplateInput(
                ValidImmediateDestination,
                ValidImmediateOrigin,
                "FIRST BANK",
                "ACME CORP",
                "REF00001"),
            "client-alpha");

        Assert.Equal(" 021000021", created.ImmediateDestination);
        Assert.Equal("0123456789", created.ImmediateOrigin);
        Assert.Equal("REF00001", created.ReferenceCode);
        Assert.Equal("client-alpha", created.CreatedBy);
        Assert.Equal(TimeSpan.Zero, created.CreatedAtUtc.Offset);
    }

    [Theory]
    [InlineData("0210000210", ValidImmediateOrigin, "INVALID_IMMEDIATE_DESTINATION")]
    [InlineData(" 021000022", ValidImmediateOrigin, "INVALID_IMMEDIATE_DESTINATION")]
    [InlineData(" 000000000", ValidImmediateOrigin, "INVALID_IMMEDIATE_DESTINATION")]
    [InlineData(ValidImmediateDestination, "0000000000", "INVALID_IMMEDIATE_ORIGIN")]
    [InlineData(ValidImmediateDestination, " 000000000", "INVALID_IMMEDIATE_ORIGIN")]
    [InlineData(ValidImmediateDestination, "A123456789", "INVALID_IMMEDIATE_ORIGIN")]
    public async Task CreateFileHeader_RejectsInvalidRoutingIdentifiers(
        string destination,
        string origin,
        string expectedCode)
    {
        (AchFileHeaderTemplateService fileService, _, _, _) = CreateSut();

        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            fileService.CreateAsync(
                new CreateAchFileHeaderTemplateInput(destination, origin, "BANK", "ACME", null),
                "client-alpha"));

        Assert.Contains(ex.Violations, v => v.Code == expectedCode);
    }

    [Fact]
    public async Task CreateBatchHeader_RejectsIatAsUnsupportedSec()
    {
        (AchFileHeaderTemplateService fileService, AchBatchHeaderTemplateService batchService, _, _) = CreateSut();

        AchFileHeaderTemplateRecord parent = await fileService.CreateAsync(
            new CreateAchFileHeaderTemplateInput(ValidImmediateDestination, ValidImmediateOrigin, "BANK", "ACME", null),
            "client-alpha");

        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            batchService.CreateAsync(
                new CreateAchBatchHeaderTemplateInput(
                    parent.Id,
                    "220",
                    "ACME CORP",
                    null,
                    "1234567890",
                    "IAT",
                    "PAYROLL",
                    null,
                    ValidOdfi),
                "client-alpha"));

        Assert.Contains(ex.Violations, v => v.Code == "UNSUPPORTED_SEC");
    }

    [Fact]
    public async Task CreateBatchHeader_PreservesLeadingZeroes_AndEnforcesOwnedActiveParent()
    {
        (AchFileHeaderTemplateService fileService, AchBatchHeaderTemplateService batchService, _, _) = CreateSut();

        AchFileHeaderTemplateRecord parent = await fileService.CreateAsync(
            new CreateAchFileHeaderTemplateInput(ValidImmediateDestination, ValidImmediateOrigin, "BANK", "ACME", null),
            "client-alpha");

        AchBatchHeaderTemplateRecord batch = await batchService.CreateAsync(
            new CreateAchBatchHeaderTemplateInput(
                parent.Id,
                "200",
                "ACME CORP",
                "DISC DATA",
                "0001234567",
                "PPD",
                "PAYROLL",
                "261224",
                "00123456"),
            "client-alpha");

        Assert.Equal("0001234567", batch.CompanyIdentification);
        Assert.Equal("00123456", batch.OriginatingDfiIdentification);

        // Missing parent -> 404
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            batchService.CreateAsync(
                new CreateAchBatchHeaderTemplateInput(
                    Guid.NewGuid(), "200", "ACME", null, "1234567890", "PPD", "PAYROLL", null, ValidOdfi),
                "client-alpha"));

        // Cross-client parent -> 404
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            batchService.CreateAsync(
                new CreateAchBatchHeaderTemplateInput(
                    parent.Id, "200", "ACME", null, "1234567890", "PPD", "PAYROLL", null, ValidOdfi),
                "client-beta"));

        // Active child blocks deleting parent -> 409
        await Assert.ThrowsAsync<DomainConflictException>(() =>
            fileService.SoftDeleteAsync(parent.Id, "client-alpha"));

        // Delete child first, then delete parent succeeds.
        await batchService.SoftDeleteAsync(batch.Id, "client-alpha");
        await fileService.SoftDeleteAsync(parent.Id, "client-alpha");

        // Soft-deleted parent -> 404
        await Assert.ThrowsAsync<ResourceNotFoundException>(() =>
            batchService.CreateAsync(
                new CreateAchBatchHeaderTemplateInput(
                    parent.Id, "200", "ACME", null, "1234567890", "PPD", "PAYROLL", null, ValidOdfi),
                "client-alpha"));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class FakeFileHeaderRepo : IAchFileHeaderTemplateRepository
    {
        public Dictionary<Guid, AchFileHeaderTemplateRecord> Records { get; } = [];
        public HashSet<Guid> DeletedIds { get; } = [];

        public Task CreateAsync(AchFileHeaderTemplateRecord record, CancellationToken cancellationToken = default)
        {
            Records[record.Id] = record;
            return Task.CompletedTask;
        }

        public Task<AchFileHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
        {
            if (DeletedIds.Contains(templateId)
                || !Records.TryGetValue(templateId, out AchFileHeaderTemplateRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchFileHeaderTemplateRecord?>(null);
            }

            return Task.FromResult<AchFileHeaderTemplateRecord?>(rec);
        }

        public Task<bool> ExistsActiveForClientAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
        {
            bool exists = !DeletedIds.Contains(templateId)
                && Records.TryGetValue(templateId, out AchFileHeaderTemplateRecord? rec)
                && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal);
            return Task.FromResult(exists);
        }

        public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(string clientId, PageRequest pageRequest, CancellationToken cancellationToken = default)
        {
            AchFileHeaderTemplateRecord[] items = Records.Values
                .Where(r => !DeletedIds.Contains(r.Id) && string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal))
                .ToArray();
            return Task.FromResult(new PagedResult<AchFileHeaderTemplateRecord>(items, null, false, pageRequest.PageSize));
        }

        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
        {
            if (DeletedIds.Contains(templateId)
                || !Records.TryGetValue(templateId, out AchFileHeaderTemplateRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            DeletedIds.Add(templateId);
            return Task.FromResult(true);
        }
    }

    private sealed class FakeBatchHeaderRepo(FakeFileHeaderRepo fileRepo) : IAchBatchHeaderTemplateRepository
    {
        private readonly FakeFileHeaderRepo _fileRepo = fileRepo;
        public Dictionary<Guid, AchBatchHeaderTemplateRecord> Records { get; } = [];
        public HashSet<Guid> DeletedIds { get; } = [];

        public Task CreateAsync(AchBatchHeaderTemplateRecord record, CancellationToken cancellationToken = default)
        {
            _ = _fileRepo;
            Records[record.Id] = record;
            return Task.CompletedTask;
        }

        public Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
        {
            if (DeletedIds.Contains(templateId)
                || !Records.TryGetValue(templateId, out AchBatchHeaderTemplateRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchBatchHeaderTemplateRecord?>(null);
            }

            return Task.FromResult<AchBatchHeaderTemplateRecord?>(rec);
        }

        public Task<bool> HasActiveForFileHeaderTemplateAsync(Guid fileHeaderTemplateId, string clientId, CancellationToken cancellationToken = default)
        {
            bool hasAny = Records.Values.Any(r =>
                !DeletedIds.Contains(r.Id)
                && r.AchFileHeaderTemplateId == fileHeaderTemplateId
                && string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal));
            return Task.FromResult(hasAny);
        }

        public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(string clientId, Guid? fileHeaderTemplateId, PageRequest pageRequest, CancellationToken cancellationToken = default)
        {
            AchBatchHeaderTemplateRecord[] items = Records.Values
                .Where(r => !DeletedIds.Contains(r.Id)
                    && string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal)
                    && (!fileHeaderTemplateId.HasValue || r.AchFileHeaderTemplateId == fileHeaderTemplateId.Value))
                .ToArray();
            return Task.FromResult(new PagedResult<AchBatchHeaderTemplateRecord>(items, null, false, pageRequest.PageSize));
        }

        public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
        {
            if (DeletedIds.Contains(templateId)
                || !Records.TryGetValue(templateId, out AchBatchHeaderTemplateRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            DeletedIds.Add(templateId);
            return Task.FromResult(true);
        }
    }
}
