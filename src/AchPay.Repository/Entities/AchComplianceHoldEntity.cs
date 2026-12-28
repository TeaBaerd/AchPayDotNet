using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Inbound;

namespace AchPay.Repository.Entities;

internal sealed class AchComplianceHoldEntity : AuditableEntity
{
    private AchComplianceHoldEntity()
    {
    }

    public Guid AccountTokenId { get; private set; }

    public string HoldType { get; private set; } = AchComplianceHoldTypeValues.UnauthorizedReturn;

    public string ReasonCode { get; private set; } = string.Empty;

    public bool BlocksDebits { get; private set; }

    public bool BlocksCredits { get; private set; }

    public string Status { get; private set; } = AchComplianceHoldStatusValues.Active;

    public Guid? SourceReturnId { get; private set; }

    public Guid? SourceNocId { get; private set; }

    public DateTimeOffset? ReleasedAt { get; private set; }

    public string? ReleasedBy { get; private set; }

    public string? ReleaseReason { get; private set; }

    public static AchComplianceHoldEntity Create(
        Guid id,
        Guid accountTokenId,
        AchComplianceHoldType holdType,
        string reasonCode,
        bool blocksDebits,
        bool blocksCredits,
        Guid? sourceReturnId,
        Guid? sourceNocId,
        DateTimeOffset utcNow,
        string createdBy)
    {
        if (accountTokenId == Guid.Empty)
        {
            throw new ArgumentException("Account token ID cannot be empty.", nameof(accountTokenId));
        }

        if (!blocksDebits && !blocksCredits)
        {
            throw new ArgumentException("A compliance hold must block debits, credits, or both.");
        }

        AchComplianceHoldEntity entity = new()
        {
            AccountTokenId = accountTokenId,
            HoldType = AchComplianceHoldTypeValues.ToStorageValue(holdType),
            ReasonCode = NormalizeRequiredText(reasonCode, PersistenceConstants.MaxErrorCodeLength, nameof(reasonCode)).ToUpperInvariant(),
            BlocksDebits = blocksDebits,
            BlocksCredits = blocksCredits,
            Status = AchComplianceHoldStatusValues.Active,
            SourceReturnId = sourceReturnId,
            SourceNocId = sourceNocId,
            ReleasedAt = null,
            ReleasedBy = null,
            ReleaseReason = null
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public void Release(string releaseReason, DateTimeOffset utcNow, string actor)
    {
        EnsureNotRemoved();
        if (!string.Equals(Status, AchComplianceHoldStatusValues.Active, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only ACTIVE compliance holds can be released.");
        }

        DateTimeOffset now = EnsureUtc(utcNow, nameof(utcNow));
        string normalizedActor = NormalizeActor(actor, nameof(actor));
        Status = AchComplianceHoldStatusValues.Released;
        ReleasedAt = now;
        ReleasedBy = normalizedActor;
        ReleaseReason = NormalizeRequiredText(releaseReason, PersistenceConstants.MaxResolutionNotesLength, nameof(releaseReason));
        MarkUpdated(normalizedActor, now);
    }

    public AchComplianceHoldRecord ToRecord()
    {
        return new AchComplianceHoldRecord(
            Id,
            AccountTokenId,
            AchComplianceHoldTypeValues.FromStorageValue(HoldType),
            ReasonCode,
            BlocksDebits,
            BlocksCredits,
            AchComplianceHoldStatusValues.FromStorageValue(Status),
            SourceReturnId,
            SourceNocId,
            ReleasedAt,
            ReleasedBy,
            ReleaseReason,
            CreatedAt,
            CreatedBy,
            UpdatedAt,
            UpdatedBy);
    }

    public AccountComplianceHoldInfo ToHoldInfo()
    {
        return new AccountComplianceHoldInfo(
            Id,
            AccountTokenId,
            HoldType,
            BlocksDebits,
            BlocksCredits,
            CreatedAt);
    }
}
