using AchPay.Abstractions.AccountTokens;
using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAccountTokenRepository : IAccountTokenRepository
{
    private readonly AchPayDbContext _dbContext;

    public SqlServerAccountTokenRepository(AchPayDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public async Task CreateBulkAsync(
        IReadOnlyList<NewAccountTokenRecord> tokens,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        if (tokens.Count == 0)
        {
            return;
        }

        List<AchAccountTokenEntity> entities = new(tokens.Count);
        foreach (NewAccountTokenRecord token in tokens)
        {
            entities.Add(AchAccountTokenEntity.Create(
                token.Id,
                token.AccountNumberEncrypted,
                token.EncryptionKeyVersion,
                token.AccountNumberLastFour,
                token.RoutingNumber,
                AccountTypeValues.ToStorageValue(token.AccountType),
                token.AccountHolderName,
                token.CreatedAtUtc,
                token.CreatedBy));
        }

        await _dbContext.AccountTokens.AddRangeAsync(entities, cancellationToken).ConfigureAwait(false);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AccountTokenSummary?> FindSummaryAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        var row = await _dbContext.AccountTokens
            .AsNoTracking()
            .Where(t => t.Id == accountTokenId && t.CreatedBy == clientId)
            .Select(t => new
            {
                t.Id,
                t.AccountNumberLastFour,
                t.RoutingNumber,
                t.AccountType,
                t.AccountHolderName,
                t.CreatedAt
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        return new AccountTokenSummary(
            row.Id,
            row.AccountNumberLastFour,
            row.RoutingNumber,
            AccountTypeValues.FromStorageValue(row.AccountType),
            row.AccountHolderName,
            row.CreatedAt);
    }

    public async Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accountTokenIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        Guid[] distinctIds = accountTokenIds.Where(static id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, AccountTokenSummary>();
        }

        var rows = await _dbContext.AccountTokens
            .AsNoTracking()
            .Where(t => t.CreatedBy == clientId && distinctIds.Contains(t.Id))
            .Select(t => new
            {
                t.Id,
                t.AccountNumberLastFour,
                t.RoutingNumber,
                t.AccountType,
                t.AccountHolderName,
                t.CreatedAt
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, AccountTokenSummary> map = new(rows.Count);
        foreach (var row in rows)
        {
            map[row.Id] = new AccountTokenSummary(
                row.Id,
                row.AccountNumberLastFour,
                row.RoutingNumber,
                AccountTypeValues.FromStorageValue(row.AccountType),
                row.AccountHolderName,
                row.CreatedAt);
        }

        return map;
    }

    public async Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchAccountTokenEntity? entity = await _dbContext.AccountTokens
            .AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == accountTokenId && t.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : MapEncrypted(entity);
    }

    public async Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accountTokenIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        Guid[] distinctIds = accountTokenIds.Where(static id => id != Guid.Empty).Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, AccountTokenEncryptedRecord>();
        }

        List<AchAccountTokenEntity> entities = await _dbContext.AccountTokens
            .AsNoTracking()
            .Where(t => t.CreatedBy == clientId && distinctIds.Contains(t.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, AccountTokenEncryptedRecord> map = new(entities.Count);
        foreach (AchAccountTokenEntity entity in entities)
        {
            map[entity.Id] = MapEncrypted(entity);
        }

        return map;
    }

    public async Task<bool> TrySoftDeleteBulkAsync(
        IReadOnlyList<Guid> accountTokenIds,
        string clientId,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accountTokenIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        Guid[] distinctIds = accountTokenIds.Distinct().ToArray();
        if (distinctIds.Length == 0)
        {
            return false;
        }

        List<AchAccountTokenEntity> entities = await _dbContext.AccountTokens
            .AsTracking()
            .Where(t => distinctIds.Contains(t.Id) && t.CreatedBy == clientId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (entities.Count != distinctIds.Length)
        {
            return false;
        }

        foreach (AchAccountTokenEntity entity in entities)
        {
            entity.MarkRemoved(clientId, removedAtUtc);
        }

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

    public async Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(
        string activeKeyVersion,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activeKeyVersion);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        List<AchAccountTokenEntity> entities = await _dbContext.AccountTokens
            .AsNoTracking()
            .Where(t => t.EncryptionKeyVersion != activeKeyVersion)
            .OrderBy(t => t.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return entities.Select(MapEncrypted).ToArray();
    }

    public async Task<bool> TryUpdateEncryptedPayloadAsync(
        Guid accountTokenId,
        string expectedKeyVersion,
        string newAccountNumberEncrypted,
        string newEncryptionKeyVersion,
        string updatedBy,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedKeyVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(newAccountNumberEncrypted);
        ArgumentException.ThrowIfNullOrWhiteSpace(newEncryptionKeyVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatedBy);

        AchAccountTokenEntity? entity = await _dbContext.AccountTokens
            .AsTracking()
            .SingleOrDefaultAsync(
                t => t.Id == accountTokenId && t.EncryptionKeyVersion == expectedKeyVersion,
                cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return false;
        }

        entity.RotateEncryption(newAccountNumberEncrypted, newEncryptionKeyVersion, updatedAtUtc, updatedBy);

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

    private static AccountTokenEncryptedRecord MapEncrypted(AchAccountTokenEntity entity)
    {
        return new AccountTokenEncryptedRecord(
            entity.Id,
            entity.AccountNumberEncrypted,
            entity.EncryptionKeyVersion,
            entity.AccountNumberLastFour,
            entity.RoutingNumber,
            AccountTypeValues.FromStorageValue(entity.AccountType),
            entity.AccountHolderName,
            entity.CreatedAt,
            entity.CreatedBy);
    }
}
