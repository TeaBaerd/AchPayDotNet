using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using AchPay.Abstractions.VelocityLimits;

namespace AchPay.Logic.Validation;

internal sealed class PreBatchValidationService : IPreBatchValidationService
{
    private readonly IAchPaymentRepository _paymentRepository;
    private readonly IAchBatchHeaderTemplateRepository _batchHeaderRepository;
    private readonly IAchFileHeaderTemplateRepository _fileHeaderRepository;
    private readonly IAccountTokenRepository _accountTokenRepository;
    private readonly IFederalReserveBankingCalendar _bankingCalendar;
    private readonly INachaBusinessRulesValidator _rulesValidator;
    private readonly IAccountComplianceHoldChecker _complianceHoldChecker;
    private readonly IAchVelocityLimitService _velocityLimitService;
    private readonly TimeProvider _timeProvider;

    public PreBatchValidationService(
        IAchPaymentRepository paymentRepository,
        IAchBatchHeaderTemplateRepository batchHeaderRepository,
        IAchFileHeaderTemplateRepository fileHeaderRepository,
        IAccountTokenRepository accountTokenRepository,
        IFederalReserveBankingCalendar bankingCalendar,
        INachaBusinessRulesValidator rulesValidator,
        IAccountComplianceHoldChecker complianceHoldChecker,
        IAchVelocityLimitService velocityLimitService,
        TimeProvider timeProvider)
    {
        _paymentRepository = paymentRepository ?? throw new ArgumentNullException(nameof(paymentRepository));
        _batchHeaderRepository = batchHeaderRepository ?? throw new ArgumentNullException(nameof(batchHeaderRepository));
        _fileHeaderRepository = fileHeaderRepository ?? throw new ArgumentNullException(nameof(fileHeaderRepository));
        _accountTokenRepository = accountTokenRepository ?? throw new ArgumentNullException(nameof(accountTokenRepository));
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
        _rulesValidator = rulesValidator ?? throw new ArgumentNullException(nameof(rulesValidator));
        _complianceHoldChecker = complianceHoldChecker ?? throw new ArgumentNullException(nameof(complianceHoldChecker));
        _velocityLimitService = velocityLimitService ?? throw new ArgumentNullException(nameof(velocityLimitService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<AchPaymentValidationResult> ValidatePaymentAsync(
        Guid paymentId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (paymentId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH payment was not found.");
        }

        AchPaymentRecord payment = await _paymentRepository
            .FindByIdAsync(paymentId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH payment was not found.");

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<BusinessRuleViolation> violations = [];
        List<BusinessRuleViolation> warnings = [];

        if (payment.Status != AchPaymentStatus.Pending)
        {
            violations.Add(new BusinessRuleViolation(
                "status",
                "PAYMENT_NOT_PENDING",
                "Only PENDING payments are eligible for batching validation."));
        }

        AchBatchHeaderTemplateRecord? batchTemplate = await _batchHeaderRepository
            .FindByIdAsync(payment.AchBatchHeaderTemplateId, clientId, cancellationToken)
            .ConfigureAwait(false);

        AchFileHeaderTemplateRecord? fileTemplate = null;
        if (batchTemplate is null)
        {
            violations.Add(new BusinessRuleViolation(
                "achBatchHeaderTemplateId",
                "INACTIVE_BATCH_HEADER_TEMPLATE",
                "The referenced batch header template is inactive or unavailable."));
        }
        else
        {
            fileTemplate = await _fileHeaderRepository
                .FindByIdAsync(batchTemplate.AchFileHeaderTemplateId, clientId, cancellationToken)
                .ConfigureAwait(false);

            if (fileTemplate is null)
            {
                violations.Add(new BusinessRuleViolation(
                    "achFileHeaderTemplateId",
                    "INACTIVE_FILE_HEADER_TEMPLATE",
                    "The referenced file header template is inactive or unavailable."));
            }
        }

        AccountTokenSummary? accountSummary = await _accountTokenRepository
            .FindSummaryAsync(payment.AccountTokenId, clientId, cancellationToken)
            .ConfigureAwait(false);

        if (accountSummary is null)
        {
            violations.Add(new BusinessRuleViolation(
                "accountTokenId",
                "INACTIVE_ACCOUNT_TOKEN",
                "The referenced account token is inactive or unavailable."));
        }
        else
        {
            IReadOnlyList<AccountComplianceHoldInfo> holds = await _complianceHoldChecker
                .GetActiveHoldsAsync(payment.AccountTokenId, clientId, cancellationToken)
                .ConfigureAwait(false);

            if (HasBlockingHold(holds, payment.Direction))
            {
                violations.Add(new BusinessRuleViolation(
                    "accountTokenId",
                    "ACCOUNT_COMPLIANCE_HOLD",
                    "Account token has an active compliance hold preventing payment origination."));
            }
        }

        if (batchTemplate is not null)
        {
            if (fileTemplate is not null)
            {
                AddDistinctViolations(violations, _rulesValidator.ValidateTemplateAsciiAndSec(batchTemplate, fileTemplate));
            }

            AchPaymentValidationCandidate candidate = ToCandidate(payment);
            AddDistinctViolations(violations, _rulesValidator.ValidatePaymentRules(candidate, batchTemplate));
        }

        AddDistinctViolations(
            violations,
            _bankingCalendar.ValidateEffectiveEntryDate(payment.EffectiveEntryDate, payment.SameDay, payment.AmountCents, now));

        AchVelocityLimitRecord limits = await _velocityLimitService
            .GetEffectiveAsync(clientId, cancellationToken)
            .ConfigureAwait(false);

        CheckSingleEntryVelocity(payment.Direction, payment.AmountCents, limits, violations);

        if (batchTemplate is not null)
        {
            (DateTimeOffset dayStartUtc, DateTimeOffset dayEndUtc) = _bankingCalendar.GetEasternDayUtcBounds(now);
            AchPaymentVelocityUsage usage = await _paymentRepository
                .GetVelocityUsageAsync(
                    clientId,
                    payment.AchBatchHeaderTemplateId,
                    payment.EffectiveEntryDate,
                    payment.Direction,
                    dayStartUtc,
                    dayEndUtc,
                    excludePaymentId: payment.Id,
                    cancellationToken)
                .ConfigureAwait(false);

            CheckAggregateVelocity(payment.Direction, payment.AmountCents, limits, usage, violations);
        }

        if (string.Equals(payment.DuplicateFlag, AchVelocityLimitConstants.DuplicateFlagValue, StringComparison.Ordinal))
        {
            warnings.Add(new BusinessRuleViolation(
                "duplicateFlag",
                AchVelocityLimitConstants.DuplicateFlagValue,
                "Payment was flagged as a potential duplicate."));
        }

        return new AchPaymentValidationResult(
            payment.Id,
            payment.Status,
            violations.Count == 0,
            now,
            violations,
            warnings);
    }

    public async Task<PreBatchValidationResult> ValidateBatchGroupAsync(
        PreBatchValidationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.ClientId);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AchPaymentRecord[] orderedCandidates = (request.CandidatePayments ?? [])
            .OrderBy(static p => p.CreatedAtUtc)
            .ThenBy(static p => p.Id)
            .ToArray();

        if (orderedCandidates.Length == 0)
        {
            return new PreBatchValidationResult([], [], [], 0L, 0L, 0, now);
        }

        List<BusinessRuleViolation> groupViolations = [];
        if (request.FileHeaderTemplate is null)
        {
            groupViolations.Add(new BusinessRuleViolation(
                "achFileHeaderTemplateId",
                "INACTIVE_FILE_HEADER_TEMPLATE",
                "The referenced file header template is inactive or unavailable."));
        }

        if (request.BatchHeaderTemplate is null)
        {
            groupViolations.Add(new BusinessRuleViolation(
                "achBatchHeaderTemplateId",
                "INACTIVE_BATCH_HEADER_TEMPLATE",
                "The referenced batch header template is inactive or unavailable."));
        }
        else
        {
            AddDistinctViolations(
                groupViolations,
                _rulesValidator.ValidateTemplateAsciiAndSec(request.BatchHeaderTemplate, request.FileHeaderTemplate));
        }

        if (groupViolations.Count > 0)
        {
            SkippedAchPaymentRecord[] allSkipped = orderedCandidates
                .Select(p => new SkippedAchPaymentRecord(p.Id, groupViolations.ToArray()))
                .ToArray();
            return new PreBatchValidationResult([], allSkipped, [], 0L, 0L, 0, now);
        }

        AchBatchHeaderTemplateRecord batchTemplate = request.BatchHeaderTemplate!;
        Guid[] distinctTokenIds = orderedCandidates
            .Select(static p => p.AccountTokenId)
            .Distinct()
            .ToArray();

        // Batched lookups avoid N+1 database queries across large candidate batches.
        IReadOnlyDictionary<Guid, AccountTokenSummary> summaries = await _accountTokenRepository
            .FindSummariesByIdsAsync(distinctTokenIds, request.ClientId, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>> holdsByToken = await _complianceHoldChecker
            .GetActiveHoldsByAccountTokensAsync(distinctTokenIds, request.ClientId, cancellationToken)
            .ConfigureAwait(false);

        AchVelocityLimitRecord limits = await _velocityLimitService
            .GetEffectiveAsync(request.ClientId, cancellationToken)
            .ConfigureAwait(false);

        List<AchPaymentRecord> eligible = [];
        List<SkippedAchPaymentRecord> skipped = [];
        List<AchPaymentValidationWarningRecord> warnings = [];

        long totalDebitCents = 0L;
        long totalCreditCents = 0L;
        int totalEntryAndAddendaCount = 0;

        foreach (AchPaymentRecord payment in orderedCandidates)
        {
            List<BusinessRuleViolation> paymentViolations = [];

            if (payment.Status != AchPaymentStatus.Pending)
            {
                paymentViolations.Add(new BusinessRuleViolation(
                    "status",
                    "PAYMENT_NOT_PENDING",
                    "Only PENDING payments are eligible for batching."));
            }

            if (payment.EffectiveEntryDate != request.EffectiveEntryDate)
            {
                paymentViolations.Add(new BusinessRuleViolation(
                    "effectiveEntryDate",
                    "EFFECTIVE_DATE_BATCH_MISMATCH",
                    "Payment effective entry date does not match the batch effective entry date."));
            }

            if (!summaries.ContainsKey(payment.AccountTokenId))
            {
                paymentViolations.Add(new BusinessRuleViolation(
                    "accountTokenId",
                    "INACTIVE_ACCOUNT_TOKEN",
                    "The referenced account token is inactive or unavailable."));
            }
            else if (holdsByToken.TryGetValue(payment.AccountTokenId, out IReadOnlyList<AccountComplianceHoldInfo>? holds)
                && HasBlockingHold(holds, payment.Direction))
            {
                paymentViolations.Add(new BusinessRuleViolation(
                    "accountTokenId",
                    "ACCOUNT_COMPLIANCE_HOLD",
                    "Account token has an active compliance hold preventing payment batching."));
            }

            AddDistinctViolations(paymentViolations, _rulesValidator.ValidatePaymentRules(ToCandidate(payment), batchTemplate));
            AddDistinctViolations(
                paymentViolations,
                _bankingCalendar.ValidateEffectiveEntryDate(payment.EffectiveEntryDate, payment.SameDay, payment.AmountCents, now));
            CheckSingleEntryVelocity(payment.Direction, payment.AmountCents, limits, paymentViolations);

            if (paymentViolations.Count > 0)
            {
                skipped.Add(new SkippedAchPaymentRecord(payment.Id, paymentViolations));
                continue;
            }

            List<BusinessRuleViolation> batchCapViolations = [];
            if (payment.Direction == AchPaymentDirection.Debit)
            {
                if (totalDebitCents > limits.MaxBatchDebitCents - payment.AmountCents)
                {
                    batchCapViolations.Add(new BusinessRuleViolation(
                        "amountCents",
                        "VELOCITY_BATCH_DEBIT_LIMIT_EXCEEDED",
                        "Adding this payment would exceed the configured per-batch debit velocity limit."));
                }

                if (totalDebitCents > AchVelocityLimitConstants.NachaMaxBatchControlTotalCents - payment.AmountCents)
                {
                    batchCapViolations.Add(new BusinessRuleViolation(
                        "amountCents",
                        "NACHA_BATCH_TOTAL_EXCEEDED",
                        "Adding this payment would exceed the NACHA 12-digit batch debit control total limit."));
                }
            }
            else
            {
                if (totalCreditCents > limits.MaxBatchCreditCents - payment.AmountCents)
                {
                    batchCapViolations.Add(new BusinessRuleViolation(
                        "amountCents",
                        "VELOCITY_BATCH_CREDIT_LIMIT_EXCEEDED",
                        "Adding this payment would exceed the configured per-batch credit velocity limit."));
                }

                if (totalCreditCents > AchVelocityLimitConstants.NachaMaxBatchControlTotalCents - payment.AmountCents)
                {
                    batchCapViolations.Add(new BusinessRuleViolation(
                        "amountCents",
                        "NACHA_BATCH_TOTAL_EXCEEDED",
                        "Adding this payment would exceed the NACHA 12-digit batch credit control total limit."));
                }
            }

            int entryAndAddendaIncrement = 1 + payment.AddendaCount;
            if (totalEntryAndAddendaCount > AchVelocityLimitConstants.NachaMaxBatchEntryAndAddendaCount - entryAndAddendaIncrement)
            {
                batchCapViolations.Add(new BusinessRuleViolation(
                    "addenda",
                    "NACHA_BATCH_ENTRY_COUNT_EXCEEDED",
                    "Adding this payment would exceed the NACHA 6-digit batch entry and addenda count limit."));
            }

            if (batchCapViolations.Count > 0)
            {
                skipped.Add(new SkippedAchPaymentRecord(payment.Id, batchCapViolations));
                continue;
            }

            if (payment.Direction == AchPaymentDirection.Debit)
            {
                totalDebitCents += payment.AmountCents;
            }
            else
            {
                totalCreditCents += payment.AmountCents;
            }

            totalEntryAndAddendaCount += entryAndAddendaIncrement;
            eligible.Add(payment);

            if (string.Equals(payment.DuplicateFlag, AchVelocityLimitConstants.DuplicateFlagValue, StringComparison.Ordinal))
            {
                warnings.Add(new AchPaymentValidationWarningRecord(
                    payment.Id,
                    [
                        new BusinessRuleViolation(
                            "duplicateFlag",
                            AchVelocityLimitConstants.DuplicateFlagValue,
                            "Payment was flagged as a potential duplicate.")
                    ]));
            }
        }

        return new PreBatchValidationResult(
            eligible,
            skipped,
            warnings,
            totalDebitCents,
            totalCreditCents,
            totalEntryAndAddendaCount,
            now);
    }

    internal static bool HasBlockingHold(
        IReadOnlyList<AccountComplianceHoldInfo> holds,
        AchPaymentDirection direction)
    {
        foreach (AccountComplianceHoldInfo hold in holds)
        {
            if (direction == AchPaymentDirection.Debit && hold.BlocksDebits)
            {
                return true;
            }

            if (direction == AchPaymentDirection.Credit && hold.BlocksCredits)
            {
                return true;
            }
        }

        return false;
    }

    internal static void CheckSingleEntryVelocity(
        AchPaymentDirection direction,
        long amountCents,
        AchVelocityLimitRecord limits,
        List<BusinessRuleViolation> violations)
    {
        if (direction == AchPaymentDirection.Debit && amountCents > limits.MaxSingleDebitCents)
        {
            violations.Add(new BusinessRuleViolation(
                "amountCents",
                "VELOCITY_SINGLE_DEBIT_LIMIT_EXCEEDED",
                "Payment amount exceeds the configured single-entry debit velocity limit."));
        }
        else if (direction == AchPaymentDirection.Credit && amountCents > limits.MaxSingleCreditCents)
        {
            violations.Add(new BusinessRuleViolation(
                "amountCents",
                "VELOCITY_SINGLE_CREDIT_LIMIT_EXCEEDED",
                "Payment amount exceeds the configured single-entry credit velocity limit."));
        }
    }

    internal static void CheckAggregateVelocity(
        AchPaymentDirection direction,
        long amountCents,
        AchVelocityLimitRecord limits,
        AchPaymentVelocityUsage usage,
        List<BusinessRuleViolation> violations)
    {
        if (direction == AchPaymentDirection.Debit)
        {
            if (usage.BatchPendingDirectionCents > limits.MaxBatchDebitCents - amountCents)
            {
                violations.Add(new BusinessRuleViolation(
                    "amountCents",
                    "VELOCITY_BATCH_DEBIT_LIMIT_EXCEEDED",
                    "Payment would exceed the configured per-batch debit velocity limit."));
            }

            if (usage.DailyDirectionTotalCents > limits.MaxDailyDebitCents - amountCents)
            {
                violations.Add(new BusinessRuleViolation(
                    "amountCents",
                    "VELOCITY_DAILY_DEBIT_LIMIT_EXCEEDED",
                    "Payment would exceed the configured daily debit velocity limit."));
            }
        }
        else
        {
            if (usage.BatchPendingDirectionCents > limits.MaxBatchCreditCents - amountCents)
            {
                violations.Add(new BusinessRuleViolation(
                    "amountCents",
                    "VELOCITY_BATCH_CREDIT_LIMIT_EXCEEDED",
                    "Payment would exceed the configured per-batch credit velocity limit."));
            }

            if (usage.DailyDirectionTotalCents > limits.MaxDailyCreditCents - amountCents)
            {
                violations.Add(new BusinessRuleViolation(
                    "amountCents",
                    "VELOCITY_DAILY_CREDIT_LIMIT_EXCEEDED",
                    "Payment would exceed the configured daily credit velocity limit."));
            }
        }

        if (usage.DailyPaymentCount >= limits.MaxDailyPaymentCount)
        {
            violations.Add(new BusinessRuleViolation(
                "amountCents",
                "VELOCITY_DAILY_COUNT_LIMIT_EXCEEDED",
                "Payment would exceed the configured daily payment count velocity limit."));
        }
    }

    private static AchPaymentValidationCandidate ToCandidate(AchPaymentRecord payment)
    {
        return new AchPaymentValidationCandidate(
            payment.Direction,
            payment.EntryType,
            payment.AmountCents,
            payment.SameDay,
            payment.EffectiveEntryDate,
            payment.IndividualIdentificationNumber,
            payment.IndividualName,
            payment.DiscretionaryData,
            payment.Addenda);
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
