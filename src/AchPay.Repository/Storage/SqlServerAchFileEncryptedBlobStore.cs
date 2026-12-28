using AchPay.Abstractions.Files;
using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;

namespace AchPay.Repository.Storage;

internal sealed class SqlServerAchFileEncryptedBlobStore : IAchFileEncryptedBlobStore
{
    private const string ReferencePrefix = "sql://dbo.AchGeneratedFileContent/";

    private readonly AchPayDbContext _dbContext;

    public SqlServerAchFileEncryptedBlobStore(AchPayDbContext dbContext)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
    }

    public string ProviderName => AchFileGenerationConstants.StorageProviderSqlServer;

    public async Task<string> PutAsync(
        Guid fileId,
        string ciphertext,
        string encryptionKeyVersion,
        string contentSha256,
        long plaintextByteLength,
        string actor,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken = default)
    {
        AchGeneratedFileContentEntity entity = AchGeneratedFileContentEntity.Create(
            Guid.NewGuid(),
            fileId,
            ciphertext,
            encryptionKeyVersion,
            contentSha256,
            plaintextByteLength,
            createdAtUtc,
            actor);

        await _dbContext.GeneratedFileContents.AddAsync(entity, cancellationToken).ConfigureAwait(false);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        // Detach so subsequent transaction/savepoint operations stay clean and participate atomically.
        _dbContext.Entry(entity).State = EntityState.Detached;

        return $"{ReferencePrefix}{fileId:D}";
    }

    public async Task<StoredEncryptedFileBlob?> GetAsync(
        Guid fileId,
        string storageReference,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            return null;
        }

        AchGeneratedFileContentEntity? entity = await _dbContext.GeneratedFileContents
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.FileId == fileId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        return new StoredEncryptedFileBlob(
            entity.FileId,
            entity.Ciphertext,
            entity.EncryptionKeyVersion,
            entity.ContentSha256,
            entity.PlaintextByteLength,
            ProviderName,
            $"{ReferencePrefix}{entity.FileId:D}");
    }

    public async Task DeleteAsync(
        Guid fileId,
        string storageReference,
        string actor,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (fileId == Guid.Empty)
        {
            return;
        }

        AchGeneratedFileContentEntity? entity = await _dbContext.GeneratedFileContents
            .AsTracking()
            .SingleOrDefaultAsync(c => c.FileId == fileId, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return;
        }

        entity.MarkRemoved(actor, removedAtUtc);
        await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _dbContext.Entry(entity).State = EntityState.Detached;
    }
}
