namespace AchPay.Repository.Entities;

internal sealed class AchDistributedLockEntity : AuditableEntity
{
    private AchDistributedLockEntity()
    {
    }

    public string LockName { get; private set; } = string.Empty;

    public string OwnerId { get; private set; } = string.Empty;

    public DateTimeOffset AcquiredAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public static AchDistributedLockEntity Create(
        Guid id,
        string lockName,
        string ownerId,
        DateTimeOffset acquiredAtUtc,
        DateTimeOffset expiresAtUtc,
        string createdBy)
    {
        DateTimeOffset acquired = EnsureUtc(acquiredAtUtc, nameof(acquiredAtUtc));
        DateTimeOffset expires = EnsureUtc(expiresAtUtc, nameof(expiresAtUtc));
        if (expires < acquired)
        {
            throw new ArgumentException("Lease expiration cannot precede acquisition time.", nameof(expiresAtUtc));
        }

        AchDistributedLockEntity entity = new()
        {
            LockName = NormalizeRequiredText(lockName, PersistenceConstants.MaxLockNameLength, nameof(lockName)),
            OwnerId = NormalizeRequiredText(ownerId, PersistenceConstants.MaxOwnerIdLength, nameof(ownerId)),
            AcquiredAt = acquired,
            ExpiresAt = expires
        };

        entity.InitializeAudit(id, createdBy, acquired);
        return entity;
    }

    public void Renew(string ownerId, DateTimeOffset expiresAtUtc, DateTimeOffset utcNow, string updatedBy)
    {
        EnsureNotRemoved();

        string normalizedOwner = NormalizeRequiredText(ownerId, PersistenceConstants.MaxOwnerIdLength, nameof(ownerId));
        if (!string.Equals(OwnerId, normalizedOwner, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only the current lease owner can renew this lock.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        DateTimeOffset expires = EnsureUtc(expiresAtUtc, nameof(expiresAtUtc));
        if (expires < AcquiredAt)
        {
            throw new ArgumentException("Lease expiration cannot precede acquisition time.", nameof(expiresAtUtc));
        }

        ExpiresAt = expires;
        MarkUpdated(updatedBy, now);
    }
}
