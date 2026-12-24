using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.EntityFrameworkCore;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchFileHeaderTemplateRepository : IAchFileHeaderTemplateRepository
{
    private readonly AchPayDbContext _dbContext;
    private readonly IKeysetCursorCodec _cursorCodec;

    public SqlServerAchFileHeaderTemplateRepository(
        AchPayDbContext dbContext,
        IKeysetCursorCodec cursorCodec)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
    }

    public async Task CreateAsync(
        AchFileHeaderTemplateRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        AchFileHeaderTemplateEntity entity = AchFileHeaderTemplateEntity.Create(
            record.Id,
            record.ImmediateDestination,
            record.ImmediateOrigin,
            record.ImmediateDestinationName,
            record.ImmediateOriginName,
            record.ReferenceCode,
            record.CreatedAtUtc,
            record.CreatedBy);

        await _dbContext.FileHeaderTemplates.AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AchFileHeaderTemplateRecord?> FindByIdAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        return await _dbContext.FileHeaderTemplates
            .AsNoTracking()
            .Where(t => t.Id == templateId && t.CreatedBy == clientId)
            .Select(t => new AchFileHeaderTemplateRecord(
                t.Id,
                t.ImmediateDestination,
                t.ImmediateOrigin,
                t.ImmediateDestinationName,
                t.ImmediateOriginName,
                t.ReferenceCode,
                t.CreatedAt,
                t.CreatedBy))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> ExistsActiveForClientAsync(
        Guid templateId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        return _dbContext.FileHeaderTemplates
            .AsNoTracking()
            .AnyAsync(t => t.Id == templateId && t.CreatedBy == clientId, cancellationToken);
    }

    public Task<PagedResult<AchFileHeaderTemplateRecord>> ListAsync(
        string clientId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _dbContext.FileHeaderTemplates
            .AsNoTracking()
            .Where(t => t.CreatedBy == clientId)
            .ToPagedResultAsync(
                pageRequest,
                _cursorCodec,
                t => new AchFileHeaderTemplateRecord(
                    t.Id,
                    t.ImmediateDestination,
                    t.ImmediateOrigin,
                    t.ImmediateDestinationName,
                    t.ImmediateOriginName,
                    t.ReferenceCode,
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

        AchFileHeaderTemplateEntity? entity = await _dbContext.FileHeaderTemplates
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
