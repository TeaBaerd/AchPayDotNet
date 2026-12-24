using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchBatchHeaderTemplateRepository : IAchBatchHeaderTemplateRepository
{
    private readonly AchPayDbContext _dbContext;
    private readonly IKeysetCursorCodec _cursorCodec;

    public SqlServerAchBatchHeaderTemplateRepository(
        AchPayDbContext dbContext,
        IKeysetCursorCodec cursorCodec)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
    }

    public async Task CreateAsync(
        AchBatchHeaderTemplateRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        AchBatchHeaderTemplateEntity entity = AchBatchHeaderTemplateEntity.Create(
            record.Id,
            record.AchFileHeaderTemplateId,
            record.ServiceClassCode,
            record.CompanyName,
            record.CompanyDiscretionaryData,
            record.CompanyIdentification,
            record.StandardEntryClassCode,
            record.CompanyEntryDescription,
            record.CompanyDescriptiveDate,
            record.OriginatingDfiIdentification,
            record.CreatedAtUtc,
            record.CreatedBy);

        await _dbContext.BatchHeaderTemplates.AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        return await _dbContext.BatchHeaderTemplates
            .AsNoTracking()
            .Where(t => t.Id == templateId && t.CreatedBy == clientId)
            .Select(t => new AchBatchHeaderTemplateRecord(
                t.Id,
                t.AchFileHeaderTemplateId,
                t.ServiceClassCode,
                t.CompanyName,
                t.CompanyDiscretionaryData,
                t.CompanyIdentification,
                t.StandardEntryClassCode,
                t.CompanyEntryDescription,
                t.CompanyDescriptiveDate,
                t.OriginatingDfiIdentification,
                t.CreatedAt,
                t.CreatedBy))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> HasActiveForFileHeaderTemplateAsync(
        Guid fileHeaderTemplateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        return _dbContext.BatchHeaderTemplates
            .AsNoTracking()
            .AnyAsync(
                t => t.AchFileHeaderTemplateId == fileHeaderTemplateId && t.CreatedBy == clientId,
                cancellationToken);
    }

    public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(
        string clientId,
        Guid? fileHeaderTemplateId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(pageRequest);

        IQueryable<AchBatchHeaderTemplateEntity> query = _dbContext.BatchHeaderTemplates
            .AsNoTracking()
            .Where(t => t.CreatedBy == clientId);

        if (fileHeaderTemplateId.HasValue)
        {
            Guid parentId = fileHeaderTemplateId.Value;
            query = query.Where(t => t.AchFileHeaderTemplateId == parentId);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            t => new AchBatchHeaderTemplateRecord(
                t.Id,
                t.AchFileHeaderTemplateId,
                t.ServiceClassCode,
                t.CompanyName,
                t.CompanyDiscretionaryData,
                t.CompanyIdentification,
                t.StandardEntryClassCode,
                t.CompanyEntryDescription,
                t.CompanyDescriptiveDate,
                t.OriginatingDfiIdentification,
                t.CreatedAt,
                t.CreatedBy),
            static item => new KeysetCursor(item.CreatedAtUtc, item.Id),
            cancellationToken);
    }

    public async Task<bool> TrySoftDeleteAsync(
        Guid templateId,
        string clientId,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchBatchHeaderTemplateEntity? entity = await _dbContext.BatchHeaderTemplates
            .AsTracking()
            .SingleOrDefaultAsync(t => t.Id == templateId && t.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return false;
        }

        entity.MarkRemoved(clientId, removedAtUtc);

        try
        {
            await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }
}
