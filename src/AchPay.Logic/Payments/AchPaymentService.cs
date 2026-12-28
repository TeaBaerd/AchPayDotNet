using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Security;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;
using AchPay.Logic.Validation;
using AchPay.Logic.VelocityLimits;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Payments;

internal sealed class AchPaymentService : IAchPaymentService
{
    private readonly IAchPaymentRepository _paymentRepository;
    private readonly IAchBatchHeaderTemplateRepository _batchHeaderRepository;
    private readonly IAchFileHeaderTemplateRepository _fileHeaderRepository;
    private readonly IAccountTokenRepository _accountTokenRepository;
    private readonly IAchPaymentStateMachine _stateMachine;
    private readonly IFederalReserveBankingCalendar _bankingCalendar;
    private readonly INachaBusinessRulesValidator _rulesValidator;
    private readonly IAccountComplianceHoldChecker _complianceHoldChecker;
    private readonly AchVelocityLimitOptions _velocityLimitOptions;
    private readonly TimeProvider _timeProvider;

    public AchPaymentService(
        IAchPaymentRepository paymentRepository,
        IAchBatchHeaderTemplateRepository batchHeaderRepository,
        IAchFileHeaderTemplateRepository fileHeaderRepository,
        IAccountTokenRepository accountTokenRepository,
        IAchPaymentStateMachine stateMachine,
        IFederalReserveBankingCalendar bankingCalendar,
        INachaBusinessRulesValidator rulesValidator,
        IAccountComplianceHoldChecker complianceHoldChecker,
        IOptions<AchVelocityLimitOptions> velocityLimitOptions,
        TimeProvider timeProvider)
    {
        _paymentRepository = paymentRepository ?? throw new ArgumentNullException(nameof(paymentRepository));
        _batchHeaderRepository = batchHeaderRepository ?? throw new ArgumentNullException(nameof(batchHeaderRepository));
        _fileHeaderRepository = fileHeaderRepository ?? throw new ArgumentNullException(nameof(fileHeaderRepository));
        _accountTokenRepository = accountTokenRepository ?? throw new ArgumentNullException(nameof(accountTokenRepository));
        _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
        _rulesValidator = rulesValidator ?? throw new ArgumentNullException(nameof(rulesValidator));
        _complianceHoldChecker = complianceHoldChecker ?? throw new ArgumentNullException(nameof(complianceHoldChecker));
        ArgumentNullException.ThrowIfNull(velocityLimitOptions);
        _velocityLimitOptions = velocityLimitOptions.Value;
        AchVelocityLimitStartupValidator.Validate(_velocityLimitOptions);
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<CreateAchPaymentResult> CreateAsync(
        CreateAchPaymentInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        List<BusinessRuleViolation> violations = [];

        string idempotencyKey = input.IdempotencyKey?.Trim() ?? string.Empty;
        if (idempotencyKey.Length == 0
            || idempotencyKey.Length > AchPaymentLimits.MaxIdempotencyKeyLength
            || !NachaFieldValidator.IsPrintableAscii(idempotencyKey))
        {
            violations.Add(new BusinessRuleViolation(
                "idempotencyKey",
                "INVALID_IDEMPOTENCY_KEY",
                $"Idempotency key must be 1 to {AchPaymentLimits.MaxIdempotencyKeyLength} printable US-ASCII characters."));
        }

        if (input.AchBatchHeaderTemplateId == Guid.Empty)
        {
            violations.Add(new BusinessRuleViolation(
                "achBatchHeaderTemplateId",
                "INVALID_BATCH_HEADER_TEMPLATE_ID",
                "Batch header template ID must be a non-empty GUID."));
        }

        if (input.AccountTokenId == Guid.Empty)
        {
            violations.Add(new BusinessRuleViolation(
                "accountTokenId",
                "INVALID_ACCOUNT_TOKEN_ID",
                "Account token ID must be a non-empty GUID."));
        }

        bool directionValid = TryParseDirection(input.Direction, out AchPaymentDirection direction);
        if (!directionValid)
        {
            violations.Add(new BusinessRuleViolation(
                "direction",
                "INVALID_PAYMENT_DIRECTION",
                "Direction must be DEBIT or CREDIT."));
        }

        bool entryTypeValid = TryParseEntryType(input.EntryType, out AchEntryType entryType);
        if (!entryTypeValid)
        {
            violations.Add(new BusinessRuleViolation(
                "entryType",
                "INVALID_ENTRY_TYPE",
                "Entry type must be LIVE or PRENOTE."));
        }

        if (entryTypeValid)
        {
            if (entryType == AchEntryType.Prenote && input.AmountCents != AchPaymentLimits.PrenoteAmountCents)
            {
                violations.Add(new BusinessRuleViolation(
                    "amountCents",
                    "INVALID_AMOUNT_CENTS",
                    "PRENOTE entries must have amountCents equal to 0."));
            }
            else if (entryType == AchEntryType.Live
                && (input.AmountCents < AchPaymentLimits.MinLiveAmountCents
                    || input.AmountCents > AchPaymentLimits.MaxLiveAmountCents))
            {
                violations.Add(new BusinessRuleViolation(
                    "amountCents",
                    "INVALID_AMOUNT_CENTS",
                    $"LIVE entries must have amountCents between {AchPaymentLimits.MinLiveAmountCents} and {AchPaymentLimits.MaxLiveAmountCents}."));
            }
        }

        if (input.EffectiveEntryDate == default
            || input.EffectiveEntryDate.Year < AchPaymentLimits.MinEffectiveEntryYear
            || input.EffectiveEntryDate.Year > AchPaymentLimits.MaxEffectiveEntryYear)
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDate",
                "INVALID_EFFECTIVE_ENTRY_DATE",
                $"Effective entry date must be between year {AchPaymentLimits.MinEffectiveEntryYear} and {AchPaymentLimits.MaxEffectiveEntryYear}."));
        }

        string? individualIdNumber = string.IsNullOrEmpty(input.IndividualIdentificationNumber)
            ? null
            : input.IndividualIdentificationNumber;
        if (individualIdNumber is not null)
        {
            if (individualIdNumber.Length > AchPaymentLimits.MaxIndividualIdentificationNumberLength)
            {
                violations.Add(new BusinessRuleViolation(
                    "individualIdentificationNumber",
                    "INVALID_INDIVIDUAL_IDENTIFICATION_NUMBER",
                    $"Individual identification number must be {AchPaymentLimits.MaxIndividualIdentificationNumberLength} printable US-ASCII characters or fewer."));
            }
            else if (!NachaFieldValidator.IsPrintableAscii(individualIdNumber))
            {
                violations.Add(new BusinessRuleViolation(
                    "individualIdentificationNumber",
                    "NON_ASCII_CHARACTER",
                    "Field 'individualIdentificationNumber' must contain only printable US-ASCII characters (0x20-0x7E)."));
            }
        }

        if (string.IsNullOrWhiteSpace(input.IndividualName)
            || input.IndividualName.Length > AchPaymentLimits.MaxIndividualNameLength)
        {
            violations.Add(new BusinessRuleViolation(
                "individualName",
                "INVALID_INDIVIDUAL_NAME",
                $"Individual name must be 1 to {AchPaymentLimits.MaxIndividualNameLength} printable US-ASCII characters."));
        }
        else if (!NachaFieldValidator.IsPrintableAscii(input.IndividualName))
        {
            violations.Add(new BusinessRuleViolation(
                "individualName",
                "NON_ASCII_CHARACTER",
                "Field 'individualName' must contain only printable US-ASCII characters (0x20-0x7E)."));
        }

        string? discretionaryData = string.IsNullOrEmpty(input.DiscretionaryData)
            ? null
            : input.DiscretionaryData;
        if (discretionaryData is not null)
        {
            if (discretionaryData.Length > AchPaymentLimits.MaxDiscretionaryDataLength)
            {
                violations.Add(new BusinessRuleViolation(
                    "discretionaryData",
                    "INVALID_DISCRETIONARY_DATA",
                    $"Discretionary data must be {AchPaymentLimits.MaxDiscretionaryDataLength} printable US-ASCII characters or fewer."));
            }
            else if (!NachaFieldValidator.IsPrintableAscii(discretionaryData))
            {
                violations.Add(new BusinessRuleViolation(
                    "discretionaryData",
                    "NON_ASCII_CHARACTER",
                    "Field 'discretionaryData' must contain only printable US-ASCII characters (0x20-0x7E)."));
            }
        }

        List<AchPaymentAddendaRecord> normalizedAddenda = NormalizeAndValidateAddenda(input.Addenda, violations);

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("One or more ACH payment rules were violated.", violations);
        }

        string requestHash = AchPaymentRequestHasher.ComputeHash(
            input.AchBatchHeaderTemplateId,
            input.AccountTokenId,
            direction,
            entryType,
            input.AmountCents,
            input.SameDay,
            input.EffectiveEntryDate,
            individualIdNumber,
            input.IndividualName,
            discretionaryData,
            normalizedAddenda);

        AchPaymentRecord? existing = await _paymentRepository
            .FindByIdempotencyKeyAsync(clientId, idempotencyKey, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return ResolveExistingIdempotency(existing, requestHash);
        }

        AchBatchHeaderTemplateRecord batchTemplate = await _batchHeaderRepository
            .FindByIdAsync(input.AchBatchHeaderTemplateId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The referenced batch header template was not found.");

        AchFileHeaderTemplateRecord fileTemplate = await _fileHeaderRepository
            .FindByIdAsync(batchTemplate.AchFileHeaderTemplateId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The referenced file header template was not found.");

        // Projected summary lookup strictly avoids reading encrypted account columns.
        AccountTokenSummary accountSummary = await _accountTokenRepository
            .FindSummaryAsync(input.AccountTokenId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The referenced account token was not found.");

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<BusinessRuleViolation> ruleViolations = [];

        AddDistinctViolations(ruleViolations, _rulesValidator.ValidateTemplateAsciiAndSec(batchTemplate, fileTemplate));

        AchPaymentValidationCandidate candidate = new(
            direction,
            entryType,
            input.AmountCents,
            input.SameDay,
            input.EffectiveEntryDate,
            individualIdNumber,
            input.IndividualName,
            discretionaryData,
            normalizedAddenda);
        AddDistinctViolations(ruleViolations, _rulesValidator.ValidatePaymentRules(candidate, batchTemplate));

        AddDistinctViolations(
            ruleViolations,
            _bankingCalendar.ValidateEffectiveEntryDate(input.EffectiveEntryDate, input.SameDay, input.AmountCents, now));

        IReadOnlyList<AccountComplianceHoldInfo> holds = await _complianceHoldChecker
            .GetActiveHoldsAsync(input.AccountTokenId, clientId, cancellationToken)
            .ConfigureAwait(false);
        if (PreBatchValidationService.HasBlockingHold(holds, direction))
        {
            ruleViolations.Add(new BusinessRuleViolation(
                "accountTokenId",
                "ACCOUNT_COMPLIANCE_HOLD",
                "Account token has an active compliance hold preventing payment origination."));
        }

        if (ruleViolations.Count > 0)
        {
            throw new BusinessRuleViolationException("One or more ACH payment rules were violated.", ruleViolations);
        }

        string transactionCode = AchPaymentTransactionCodeResolver.DeriveTransactionCode(
            accountSummary.AccountType,
            direction,
            entryType);

        (DateTimeOffset dayStartUtc, DateTimeOffset dayEndUtc) = _bankingCalendar.GetEasternDayUtcBounds(now);
        AchPaymentOriginationRequest originationRequest = new(
            clientId,
            idempotencyKey,
            requestHash,
            input.AchBatchHeaderTemplateId,
            input.AccountTokenId,
            direction,
            entryType,
            input.AmountCents,
            input.EffectiveEntryDate,
            now,
            dayStartUtc,
            dayEndUtc,
            _velocityLimitOptions.DefaultDuplicateWindowHours,
            TimeSpan.FromSeconds(_velocityLimitOptions.AdvisoryLockTimeoutSeconds));

        AchPaymentCreationResult creationResult = await _paymentRepository
            .CreateAtomicWithVelocityCheckAsync(
                originationRequest,
                snapshot =>
                {
                    AchVelocityLimitRecord effectiveLimits = snapshot.CustomLimit
                        ?? AchVelocityLimitService.BuildDefaultRecord(clientId, _velocityLimitOptions);

                    AchPaymentVelocityUsage usage = new(
                        snapshot.BatchPendingDirectionCents,
                        snapshot.DailyDirectionTotalCents,
                        snapshot.DailyPaymentCount);

                    List<BusinessRuleViolation> velocityViolations = [];
                    PreBatchValidationService.CheckSingleEntryVelocity(direction, input.AmountCents, effectiveLimits, velocityViolations);
                    PreBatchValidationService.CheckAggregateVelocity(direction, input.AmountCents, effectiveLimits, usage, velocityViolations);

                    if (velocityViolations.Count > 0)
                    {
                        return new AchPaymentOriginationDecision(
                            AchPaymentOriginationDecisionKind.RejectVelocity,
                            null,
                            velocityViolations,
                            null);
                    }

                    string? duplicateFlag = null;
                    Guid? duplicateOfPaymentId = null;
                    string historyReason = "Payment originated.";

                    if (snapshot.DuplicateOfPaymentId.HasValue)
                    {
                        if (effectiveLimits.DuplicateAction == DuplicatePaymentAction.Reject)
                        {
                            return new AchPaymentOriginationDecision(
                                AchPaymentOriginationDecisionKind.RejectDuplicate,
                                null,
                                null,
                                snapshot.DuplicateOfPaymentId.Value);
                        }

                        duplicateFlag = AchVelocityLimitConstants.DuplicateFlagValue;
                        duplicateOfPaymentId = snapshot.DuplicateOfPaymentId.Value;
                        historyReason = $"Payment originated ({AchVelocityLimitConstants.DuplicateFlagValue}).";
                    }

                    Guid paymentId = Guid.NewGuid();
                    AchPaymentRecord payment = new(
                        paymentId,
                        idempotencyKey,
                        requestHash,
                        input.AchBatchHeaderTemplateId,
                        input.AccountTokenId,
                        direction,
                        entryType,
                        transactionCode,
                        input.AmountCents,
                        input.SameDay,
                        input.EffectiveEntryDate,
                        individualIdNumber,
                        input.IndividualName,
                        discretionaryData,
                        normalizedAddenda.Count,
                        AchPaymentStatus.Pending,
                        StateSequence: 1,
                        CanceledAtUtc: null,
                        CancellationReason: null,
                        CreatedAtUtc: now,
                        CreatedBy: clientId,
                        UpdatedAtUtc: now,
                        UpdatedBy: clientId,
                        Addenda: normalizedAddenda,
                        DuplicateFlag: duplicateFlag,
                        DuplicateOfPaymentId: duplicateOfPaymentId);

                    AchPaymentStateHistoryRecord initialHistory = new(
                        Guid.NewGuid(),
                        paymentId,
                        SequenceNumber: 1,
                        FromStatus: null,
                        ToStatus: AchPaymentStatus.Pending,
                        Reason: historyReason,
                        OccurredAtUtc: now,
                        Actor: clientId);

                    string outboxPayloadJson = AchPaymentOutboxPayloadSerializer.SerializePaymentSubmitted(payment);
                    AchOutboxEventDraft outboxEvent = new(
                        Guid.NewGuid(),
                        clientId,
                        AchOutboxEventTypes.PaymentSubmitted,
                        AchOutboxAggregateTypes.AchPayment,
                        paymentId,
                        $"payment:{paymentId:D}:submitted",
                        outboxPayloadJson,
                        now,
                        clientId);

                    return new AchPaymentOriginationDecision(
                        AchPaymentOriginationDecisionKind.Accept,
                        new NewAchPaymentCommand(payment, initialHistory, outboxEvent),
                        null,
                        null);
                },
                cancellationToken)
            .ConfigureAwait(false);

        return creationResult.Outcome switch
        {
            AchPaymentCreationOutcome.Created => new CreateAchPaymentResult(
                CreateAchPaymentOutcome.Created,
                creationResult.Payment ?? throw new InvalidOperationException("Payment creation returned no payment.")),
            AchPaymentCreationOutcome.IdempotentReplay => new CreateAchPaymentResult(
                CreateAchPaymentOutcome.IdempotentReplay,
                creationResult.Payment ?? throw new InvalidOperationException("Idempotent replay returned no payment.")),
            AchPaymentCreationOutcome.IdempotencyConflict => throw new DomainConflictException(
                "Idempotency key has already been used with a different payment payload."),
            AchPaymentCreationOutcome.DuplicateRejected => throw new DomainConflictException(
                "A matching payment was already submitted within the configured duplicate detection window."),
            AchPaymentCreationOutcome.VelocityViolation => throw new BusinessRuleViolationException(
                "One or more velocity limits were exceeded.",
                creationResult.Violations ?? []),
            _ => throw new InvalidOperationException("Unsupported payment creation outcome.")
        };
    }

    public async Task<AchPaymentRecord> GetByIdAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (paymentId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH payment was not found.");
        }

        AchPaymentRecord? payment = await _paymentRepository
            .FindByIdAsync(paymentId, clientId, cancellationToken)
            .ConfigureAwait(false);

        return payment ?? throw new ResourceNotFoundException("The requested ACH payment was not found.");
    }

    public Task<PagedResult<AchPaymentSummaryRecord>> ListAsync(
        string clientId,
        AchPaymentListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        if (filter.EffectiveEntryDateFrom.HasValue
            && filter.EffectiveEntryDateTo.HasValue
            && filter.EffectiveEntryDateFrom.Value > filter.EffectiveEntryDateTo.Value)
        {
            throw new BusinessRuleViolationException(
                "Invalid payment filter.",
                [
                    new BusinessRuleViolation(
                        "effectiveEntryDateFrom",
                        "INVALID_DATE_RANGE",
                        "effectiveEntryDateFrom cannot be later than effectiveEntryDateTo.")
                ]);
        }

        return _paymentRepository.ListAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<IReadOnlyList<AchPaymentStateHistoryRecord>> GetHistoryAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (paymentId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH payment was not found.");
        }

        IReadOnlyList<AchPaymentStateHistoryRecord>? history = await _paymentRepository
            .GetHistoryAsync(paymentId, clientId, cancellationToken)
            .ConfigureAwait(false);

        return history ?? throw new ResourceNotFoundException("The requested ACH payment was not found.");
    }

    public async Task<AchPaymentRecord> CancelAsync(
        Guid paymentId,
        string? reason,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (paymentId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH payment was not found.");
        }

        string? normalizedReason = ValidateOptionalReason(reason);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        string payloadJson = AchPaymentOutboxPayloadSerializer.SerializePaymentCanceled(
            paymentId,
            clientId,
            normalizedReason,
            now);

        AchOutboxEventDraft outboxEvent = new(
            Guid.NewGuid(),
            clientId,
            AchOutboxEventTypes.PaymentCanceled,
            AchOutboxAggregateTypes.AchPayment,
            paymentId,
            $"payment:{paymentId:D}:canceled",
            payloadJson,
            now,
            clientId);

        AchPaymentTransitionResult result = await _paymentRepository
            .TryTransitionStatusAsync(
                new AchPaymentTransitionRequest(
                    paymentId,
                    clientId,
                    AchPaymentStatus.Pending,
                    AchPaymentStatus.Canceled,
                    clientId,
                    now,
                    normalizedReason,
                    outboxEvent),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome switch
        {
            AchPaymentTransitionOutcome.Transitioned => result.Payment
                ?? throw new InvalidOperationException("Transition succeeded without returning the updated payment."),
            AchPaymentTransitionOutcome.NotFound => throw new ResourceNotFoundException(
                "The requested ACH payment was not found."),
            AchPaymentTransitionOutcome.StatusMismatch => throw new DomainConflictException(
                "Only PENDING payments can be canceled."),
            AchPaymentTransitionOutcome.ConcurrencyConflict => throw new DomainConflictException(
                "Payment state changed concurrently. Retry the request."),
            _ => throw new InvalidOperationException("Unsupported payment transition outcome.")
        };
    }

    public async Task<AchPaymentRecord> TransitionStatusAsync(
        Guid paymentId,
        AchPaymentStatus expectedFromStatus,
        AchPaymentStatus toStatus,
        string actor,
        string? reason = null,
        AchOutboxEventDraft? outboxEvent = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (paymentId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH payment was not found.");
        }

        string trimmedActor = actor.Trim();
        if (trimmedActor.Length > SecurityConstants.MaxClientIdLength)
        {
            throw new BusinessRuleViolationException(
                "Invalid payment transition request.",
                [
                    new BusinessRuleViolation(
                        "actor",
                        "INVALID_ACTOR",
                        $"Actor must be {SecurityConstants.MaxClientIdLength} characters or fewer.")
                ]);
        }

        if (!_stateMachine.CanTransition(expectedFromStatus, toStatus))
        {
            throw new DomainConflictException(
                $"Cannot transition payment from {expectedFromStatus} to {toStatus}.");
        }

        string? normalizedReason = ValidateOptionalReason(reason);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        AchPaymentTransitionResult result = await _paymentRepository
            .TryTransitionStatusAsync(
                new AchPaymentTransitionRequest(
                    paymentId,
                    RequiredClientId: null,
                    expectedFromStatus,
                    toStatus,
                    trimmedActor,
                    now,
                    normalizedReason,
                    outboxEvent),
                cancellationToken)
            .ConfigureAwait(false);

        return result.Outcome switch
        {
            AchPaymentTransitionOutcome.Transitioned => result.Payment
                ?? throw new InvalidOperationException("Transition succeeded without returning the updated payment."),
            AchPaymentTransitionOutcome.NotFound => throw new ResourceNotFoundException(
                "The requested ACH payment was not found."),
            AchPaymentTransitionOutcome.StatusMismatch => throw new DomainConflictException(
                $"Payment status mismatch: expected {expectedFromStatus} but found {result.ActualStatus}."),
            AchPaymentTransitionOutcome.ConcurrencyConflict => throw new DomainConflictException(
                "Payment state changed concurrently. Retry the request."),
            _ => throw new InvalidOperationException("Unsupported payment transition outcome.")
        };
    }

    private static List<AchPaymentAddendaRecord> NormalizeAndValidateAddenda(
        IReadOnlyList<CreateAchPaymentAddendaInput>? rawAddenda,
        List<BusinessRuleViolation> violations)
    {
        if (rawAddenda is null || rawAddenda.Count == 0)
        {
            return [];
        }

        if (rawAddenda.Count > AchPaymentLimits.MaxAddendaCount)
        {
            violations.Add(new BusinessRuleViolation(
                "addenda",
                "MAX_ADDENDA_EXCEEDED",
                $"A maximum of {AchPaymentLimits.MaxAddendaCount} addenda records is allowed per payment."));
            return [];
        }

        bool anyExplicitSequence = rawAddenda.Any(static item => item?.SequenceNumber.HasValue == true);
        HashSet<int> seenSequences = [];
        bool sequenceErrorAdded = false;
        List<AchPaymentAddendaRecord> normalized = new(rawAddenda.Count);

        for (int i = 0; i < rawAddenda.Count; i++)
        {
            CreateAchPaymentAddendaInput? item = rawAddenda[i];
            string prefix = $"addenda[{i}]";

            if (item is null)
            {
                violations.Add(new BusinessRuleViolation(prefix, "REQUIRED", "Addenda entry is required."));
                continue;
            }

            int sequenceNumber;
            if (!anyExplicitSequence)
            {
                sequenceNumber = i + 1;
            }
            else if (!item.SequenceNumber.HasValue
                || item.SequenceNumber.Value < AchPaymentLimits.MinAddendaSequenceNumber
                || item.SequenceNumber.Value > rawAddenda.Count
                || !seenSequences.Add(item.SequenceNumber.Value))
            {
                sequenceNumber = i + 1;
                if (!sequenceErrorAdded)
                {
                    violations.Add(new BusinessRuleViolation(
                        "addenda",
                        "INVALID_ADDENDA_SEQUENCE_NUMBER",
                        "When provided, addenda sequence numbers must be unique and contiguous starting at 1."));
                    sequenceErrorAdded = true;
                }
            }
            else
            {
                sequenceNumber = item.SequenceNumber.Value;
            }

            string addendaTypeCode = string.IsNullOrEmpty(item.AddendaTypeCode)
                ? AchPaymentLimits.DefaultAddendaTypeCode
                : item.AddendaTypeCode;
            if (!string.Equals(addendaTypeCode, AchPaymentLimits.DefaultAddendaTypeCode, StringComparison.Ordinal))
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.addendaTypeCode",
                    "INVALID_ADDENDA_TYPE_CODE",
                    $"Addenda type code must be '{AchPaymentLimits.DefaultAddendaTypeCode}'."));
            }

            if (string.IsNullOrWhiteSpace(item.PaymentRelatedInformation)
                || item.PaymentRelatedInformation.Length > AchPaymentLimits.MaxPaymentRelatedInformationLength)
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.paymentRelatedInformation",
                    "INVALID_PAYMENT_RELATED_INFORMATION",
                    $"Payment-related information must be 1 to {AchPaymentLimits.MaxPaymentRelatedInformationLength} printable US-ASCII characters."));
            }
            else if (!NachaFieldValidator.IsPrintableAscii(item.PaymentRelatedInformation))
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.paymentRelatedInformation",
                    "NON_ASCII_CHARACTER",
                    $"Field '{prefix}.paymentRelatedInformation' must contain only printable US-ASCII characters (0x20-0x7E)."));
            }

            normalized.Add(new AchPaymentAddendaRecord(
                Guid.NewGuid(),
                sequenceNumber,
                addendaTypeCode,
                item.PaymentRelatedInformation));
        }

        normalized.Sort(static (left, right) => left.SequenceNumber.CompareTo(right.SequenceNumber));
        return normalized;
    }

    private static string? ValidateOptionalReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        string trimmed = reason.Trim();
        if (trimmed.Length > AchPaymentLimits.MaxCancellationReasonLength
            || !NachaFieldValidator.IsPrintableAscii(trimmed))
        {
            throw new BusinessRuleViolationException(
                "Invalid reason.",
                [
                    new BusinessRuleViolation(
                        "reason",
                        "INVALID_CANCELLATION_REASON",
                        $"Reason must be {AchPaymentLimits.MaxCancellationReasonLength} printable US-ASCII characters or fewer.")
                ]);
        }

        return trimmed;
    }

    private static CreateAchPaymentResult ResolveExistingIdempotency(
        AchPaymentRecord existing,
        string requestedHash)
    {
        if (string.Equals(existing.RequestHash, requestedHash, StringComparison.Ordinal))
        {
            return new CreateAchPaymentResult(CreateAchPaymentOutcome.IdempotentReplay, existing);
        }

        throw new DomainConflictException(
            "Idempotency key has already been used with a different payment payload.");
    }

    private static bool TryParseDirection(string? value, out AchPaymentDirection direction)
    {
        if (string.Equals(value?.Trim(), "DEBIT", StringComparison.OrdinalIgnoreCase))
        {
            direction = AchPaymentDirection.Debit;
            return true;
        }

        if (string.Equals(value?.Trim(), "CREDIT", StringComparison.OrdinalIgnoreCase))
        {
            direction = AchPaymentDirection.Credit;
            return true;
        }

        direction = default;
        return false;
    }

    private static bool TryParseEntryType(string? value, out AchEntryType entryType)
    {
        if (string.Equals(value?.Trim(), "LIVE", StringComparison.OrdinalIgnoreCase))
        {
            entryType = AchEntryType.Live;
            return true;
        }

        if (string.Equals(value?.Trim(), "PRENOTE", StringComparison.OrdinalIgnoreCase))
        {
            entryType = AchEntryType.Prenote;
            return true;
        }

        entryType = default;
        return false;
    }

    private static void AddDistinctViolations(
        List<BusinessRuleViolation> target,
        IReadOnlyList<BusinessRuleViolation> source)
    {
        foreach (BusinessRuleViolation violation in source)
        {
            if (!target.Any(existing =>
                    string.Equals(existing.Field, violation.Field, StringComparison.Ordinal)
                    && string.Equals(existing.Code, violation.Code, StringComparison.Ordinal)))
            {
                target.Add(violation);
            }
        }
    }
}
