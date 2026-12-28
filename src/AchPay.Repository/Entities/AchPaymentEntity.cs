using AchPay.Abstractions.Payments;
using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Repository.Entities;

internal sealed class AchPaymentEntity : AuditableEntity
{
    private AchPaymentEntity()
    {
    }

    public string IdempotencyKey { get; private set; } = string.Empty;

    public string RequestHash { get; private set; } = string.Empty;

    public Guid AchBatchHeaderTemplateId { get; private set; }

    public Guid AccountTokenId { get; private set; }

    public string Direction { get; private set; } = AchPaymentDirectionValues.Debit;

    public string EntryType { get; private set; } = AchEntryTypeValues.Live;

    public string TransactionCode { get; private set; } = string.Empty;

    public long AmountCents { get; private set; }

    public bool SameDay { get; private set; }

    public DateOnly EffectiveEntryDate { get; private set; }

    public string? IndividualIdentificationNumber { get; private set; }

    public string IndividualName { get; private set; } = string.Empty;

    public string? DiscretionaryData { get; private set; }

    public int AddendaCount { get; private set; }

    public string Status { get; private set; } = AchPaymentStatusValues.Pending;

    public int StateSequence { get; private set; } = 1;

    public DateTimeOffset? CanceledAt { get; private set; }

    public string? CancellationReason { get; private set; }

    public string? DuplicateFlag { get; private set; }

    public Guid? DuplicateOfPaymentId { get; private set; }

    public Guid? AchBatchId { get; private set; }

    public Guid? AchGeneratedFileId { get; private set; }

    public string? TraceNumber { get; private set; }

    public static AchPaymentEntity Create(
        Guid id,
        string idempotencyKey,
        string requestHash,
        Guid achBatchHeaderTemplateId,
        Guid accountTokenId,
        string direction,
        string entryType,
        string transactionCode,
        long amountCents,
        bool sameDay,
        DateOnly effectiveEntryDate,
        string? individualIdentificationNumber,
        string individualName,
        string? discretionaryData,
        int addendaCount,
        DateTimeOffset utcNow,
        string createdBy,
        string? duplicateFlag = null,
        Guid? duplicateOfPaymentId = null)
    {
        if (achBatchHeaderTemplateId == Guid.Empty)
        {
            throw new ArgumentException("Batch header template ID cannot be empty.", nameof(achBatchHeaderTemplateId));
        }

        if (accountTokenId == Guid.Empty)
        {
            throw new ArgumentException("Account token ID cannot be empty.", nameof(accountTokenId));
        }

        if (addendaCount < 0 || addendaCount > AchPaymentLimits.MaxAddendaCount)
        {
            throw new ArgumentOutOfRangeException(nameof(addendaCount), addendaCount, $"Addenda count must be between 0 and {AchPaymentLimits.MaxAddendaCount}.");
        }

        if ((duplicateFlag is null) != (duplicateOfPaymentId is null))
        {
            throw new ArgumentException("DuplicateFlag and DuplicateOfPaymentId must either both be null or both be set.");
        }

        if (duplicateFlag is not null
            && (!string.Equals(duplicateFlag, AchVelocityLimitConstants.DuplicateFlagValue, StringComparison.Ordinal)
                || duplicateOfPaymentId == Guid.Empty))
        {
            throw new ArgumentException($"DuplicateFlag must be '{AchVelocityLimitConstants.DuplicateFlagValue}' with a non-empty DuplicateOfPaymentId.");
        }

        AchPaymentEntity entity = new()
        {
            IdempotencyKey = NormalizeRequiredText(
                idempotencyKey,
                PersistenceConstants.MaxIdempotencyKeyLength,
                nameof(idempotencyKey)),
            RequestHash = ValidateExactLength(
                requestHash,
                PersistenceConstants.RequestHashLength,
                nameof(requestHash)),
            AchBatchHeaderTemplateId = achBatchHeaderTemplateId,
            AccountTokenId = accountTokenId,
            Direction = NormalizeRequiredText(
                direction,
                PersistenceConstants.MaxPaymentDirectionLength,
                nameof(direction)),
            EntryType = NormalizeRequiredText(
                entryType,
                PersistenceConstants.MaxEntryTypeLength,
                nameof(entryType)),
            TransactionCode = ValidateExactLength(
                transactionCode,
                PersistenceConstants.TransactionCodeLength,
                nameof(transactionCode)),
            AmountCents = amountCents,
            SameDay = sameDay,
            EffectiveEntryDate = effectiveEntryDate,
            // Preserve exact fixed-width NACHA character padding/spaces.
            IndividualIdentificationNumber = ValidateOptionalPreservingSpaces(
                individualIdentificationNumber,
                PersistenceConstants.MaxIndividualIdentificationNumberLength,
                nameof(individualIdentificationNumber)),
            IndividualName = ValidateRequiredPreservingSpaces(
                individualName,
                PersistenceConstants.MaxIndividualNameLength,
                nameof(individualName)),
            DiscretionaryData = ValidateOptionalPreservingSpaces(
                discretionaryData,
                PersistenceConstants.MaxDiscretionaryDataLength,
                nameof(discretionaryData)),
            AddendaCount = addendaCount,
            Status = AchPaymentStatusValues.Pending,
            StateSequence = 1,
            CanceledAt = null,
            CancellationReason = null,
            DuplicateFlag = duplicateFlag,
            DuplicateOfPaymentId = duplicateOfPaymentId
        };

        entity.InitializeAudit(id, createdBy, utcNow);
        return entity;
    }

    public void TransitionStatus(
        string expectedFromStatus,
        string toStatus,
        DateTimeOffset occurredAtUtc,
        string actor,
        string? cancellationReason)
    {
        EnsureNotRemoved();

        ArgumentException.ThrowIfNullOrWhiteSpace(expectedFromStatus);
        ArgumentException.ThrowIfNullOrWhiteSpace(toStatus);

        if (!string.Equals(Status, expectedFromStatus, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Current payment status does not match expected status.");
        }

        if (string.Equals(Status, toStatus, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Target payment status must differ from current status.");
        }

        DateTimeOffset now = EnsureUtc(occurredAtUtc, nameof(occurredAtUtc));
        Status = NormalizeRequiredText(toStatus, PersistenceConstants.MaxStatusLength, nameof(toStatus));
        StateSequence++;

        if (string.Equals(Status, AchPaymentStatusValues.Canceled, StringComparison.Ordinal))
        {
            CanceledAt = now;
            CancellationReason = ValidateOptionalPreservingSpaces(
                cancellationReason,
                PersistenceConstants.MaxCancellationReasonLength,
                nameof(cancellationReason));
        }

        MarkUpdated(actor, now);
    }

    public (int BatchedSequence, int FileGeneratedSequence) MarkBatchedAndFileGenerated(
        Guid achBatchId,
        Guid achGeneratedFileId,
        string traceNumber,
        DateTimeOffset occurredAtUtc,
        string actor)
    {
        EnsureNotRemoved();

        if (achBatchId == Guid.Empty)
        {
            throw new ArgumentException("Batch ID cannot be empty.", nameof(achBatchId));
        }

        if (achGeneratedFileId == Guid.Empty)
        {
            throw new ArgumentException("Generated file ID cannot be empty.", nameof(achGeneratedFileId));
        }

        if (string.IsNullOrEmpty(traceNumber)
            || traceNumber.Length != PersistenceConstants.TraceNumberLength
            || !traceNumber.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("Trace number must be exactly 15 ASCII digits.", nameof(traceNumber));
        }

        if (!string.Equals(Status, AchPaymentStatusValues.Pending, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only PENDING payments can be batched and file-generated.");
        }

        if (AchBatchId is not null || AchGeneratedFileId is not null || TraceNumber is not null)
        {
            throw new InvalidOperationException("Payment is already linked to an ACH batch or generated file.");
        }

        DateTimeOffset now = EnsureUtc(occurredAtUtc, nameof(occurredAtUtc));
        AchBatchId = achBatchId;
        AchGeneratedFileId = achGeneratedFileId;
        TraceNumber = traceNumber;

        int batchedSequence = StateSequence + 1;
        int fileGeneratedSequence = batchedSequence + 1;
        StateSequence = fileGeneratedSequence;
        Status = AchPaymentStatusValues.FileGenerated;

        MarkUpdated(actor, now);
        return (batchedSequence, fileGeneratedSequence);
    }

    private static string ValidateExactLength(string value, int expectedLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrEmpty(value, paramName);
        if (value.Length != expectedLength)
        {
            throw new ArgumentException($"Value length must be {expectedLength}.", paramName);
        }

        return value;
    }

    private static string ValidateRequiredPreservingSpaces(string value, int maxLength, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, paramName);
        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return value;
    }

    private static string? ValidateOptionalPreservingSpaces(string? value, int maxLength, string paramName)
    {
        if (value is null)
        {
            return null;
        }

        if (value.Length > maxLength)
        {
            throw new ArgumentException($"Value must be {maxLength} characters or fewer.", paramName);
        }

        return value;
    }
}
