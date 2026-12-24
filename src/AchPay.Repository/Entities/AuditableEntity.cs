namespace AchPay.Repository.Entities;

internal abstract class AuditableEntity
{
    public Guid Id { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; private set; }

    public string UpdatedBy { get; private set; } = string.Empty;

    public DateTimeOffset? RemovedAt { get; private set; }

    public string? RemovedBy { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    protected void InitializeAudit(Guid id, string actor, DateTimeOffset utcNow)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Entity ID cannot be empty.", nameof(id));
        }

        DateTimeOffset normalizedUtc = EnsureUtc(utcNow, nameof(utcNow));
        string normalizedActor = NormalizeActor(actor, nameof(actor));

        Id = id;
        CreatedAt = normalizedUtc;
        CreatedBy = normalizedActor;
        UpdatedAt = normalizedUtc;
        UpdatedBy = normalizedActor;
        RemovedAt = null;
        RemovedBy = null;
    }

    protected void MarkUpdated(string actor, DateTimeOffset utcNow)
    {
        EnsureNotRemoved();
        UpdatedAt = EnsureUtc(utcNow, nameof(utcNow));
        UpdatedBy = NormalizeActor(actor, nameof(actor));
    }

    public void MarkRemoved(string actor, DateTimeOffset utcNow)
    {
        EnsureNotRemoved();
        DateTimeOffset normalizedUtc = EnsureUtc(utcNow, nameof(utcNow));
        string normalizedActor = NormalizeActor(actor, nameof(actor));

        RemovedAt = normalizedUtc;
        RemovedBy = normalizedActor;
        UpdatedAt = normalizedUtc;
        UpdatedBy = normalizedActor;
    }

    protected void EnsureNotRemoved()
    {
        if (RemovedAt is not null)
        {
            throw new InvalidOperationException("Cannot mutate a soft-deleted entity.");
        }
    }

    protected static DateTimeOffset EnsureUtc(DateTimeOffset value, string paramName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Timestamp must be UTC (offset +00:00).", paramName);
        }

        return value;
    }

    protected static string NormalizeActor(string actor, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor, paramName);
        string trimmed = actor.Trim();
        if (trimmed.Length > PersistenceConstants.MaxActorLength)
        {
            throw new ArgumentException(
                $"Actor identifier must be {PersistenceConstants.MaxActorLength} characters or fewer.",
                paramName);
        }

        return trimmed;
    }

    protected static string NormalizeRequiredText(string value, int maxLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        string trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new ArgumentException(
                $"Value must be {maxLength} characters or fewer.",
                paramName);
        }

        return trimmed;
    }
}
