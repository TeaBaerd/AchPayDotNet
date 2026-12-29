using System.Security.Cryptography;
using System.Text;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Pagination;
using AchPay.Logic.Validation;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Inbound;

internal sealed class AchInboundService : IAchInboundService
{
    private readonly IAchInboundRepository _repository;
    private readonly INachaInboundFileParser _parser;
    private readonly IAeadEncryptionService _encryptionService;
    private readonly IFederalReserveBankingCalendar _bankingCalendar;
    private readonly AchInboundOptions _options;
    private readonly TimeProvider _timeProvider;

    public AchInboundService(
        IAchInboundRepository repository,
        INachaInboundFileParser parser,
        IAeadEncryptionService encryptionService,
        IFederalReserveBankingCalendar bankingCalendar,
        IOptions<AchInboundOptions> options,
        TimeProvider timeProvider)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _parser = parser ?? throw new ArgumentNullException(nameof(parser));
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        AchInboundStartupValidator.Validate(_options);
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<IngestAchInboundFileResult> IngestFileAsync(
        IngestAchInboundFileInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        List<BusinessRuleViolation> inputViolations = [];
        string? fileName = ValidateOptionalAscii(
            input.FileName,
            AchInboundConstants.MaxFileNameLength,
            "fileName",
            "INVALID_FILE_NAME",
            inputViolations);

        if (string.IsNullOrEmpty(input.RawContent))
        {
            inputViolations.Add(new BusinessRuleViolation(
                "rawContent",
                "EMPTY_INBOUND_FILE",
                "Inbound NACHA content cannot be empty."));
        }

        if (inputViolations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid inbound file request.", inputViolations);
        }

        byte[] contentBytes = Encoding.UTF8.GetBytes(input.RawContent);
        string contentSha256;
        try
        {
            if (contentBytes.Length > _options.MaxRawFileBytes)
            {
                throw new BusinessRuleViolationException(
                    "Inbound NACHA file exceeds maximum allowed size.",
                    [
                        new BusinessRuleViolation(
                            "rawContent",
                            "INBOUND_FILE_TOO_LARGE",
                            $"Inbound file content exceeds the maximum size of {_options.MaxRawFileBytes} bytes.")
                    ]);
            }

            contentSha256 = Convert.ToHexStringLower(SHA256.HashData(contentBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(contentBytes);
        }

        AchInboundFileRecord? existing = await _repository
            .FindFileByContentSha256Async(clientId, contentSha256, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            if (existing.Status == AchInboundFileStatus.Processed)
            {
                IngestAchInboundFileResult? replay = await _repository
                    .GetReplayResultByFileIdAsync(existing.Id, clientId, cancellationToken)
                    .ConfigureAwait(false);

                if (replay is not null)
                {
                    return replay;
                }
            }
            else
            {
                throw new BusinessRuleViolationException(
                    "Inbound NACHA file previously failed validation.",
                    [
                        new BusinessRuleViolation(
                            "rawContent",
                            existing.ErrorCode ?? "INBOUND_PARSE_FAILED",
                            existing.ErrorMessage ?? "Inbound NACHA file failed validation.")
                    ]);
            }
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        NachaInboundParseResult parseResult = _parser.Parse(input.RawContent);

        if (!parseResult.IsValid || parseResult.FileHeader is null || parseResult.FileControl is null)
        {
            BusinessRuleViolation? firstError = parseResult.Errors.Count > 0 ? parseResult.Errors[0] : null;
            string errorCode = Truncate(firstError?.Code ?? "INBOUND_PARSE_FAILED", AchInboundConstants.MaxErrorCodeLength);
            string errorMessage = BuildSanitizedErrorSummary(parseResult.Errors);

            AchInboundFileRecord failedRecord = new(
                Guid.NewGuid(),
                fileName,
                contentSha256,
                AchInboundFileType.Unknown,
                AchInboundFileStatus.Failed,
                ImmediateDestination: null,
                ImmediateOrigin: null,
                FileCreationDate: null,
                FileCreationTime: null,
                FileIdModifier: null,
                BatchCount: 0,
                BlockCount: 0,
                EntryAddendaCount: 0,
                EntryHash: null,
                TotalDebitCents: 0L,
                TotalCreditCents: 0L,
                ReturnCount: 0,
                NocCount: 0,
                SettlementCount: 0,
                MatchedEntryCount: 0,
                UnmatchedEntryCount: 0,
                errorCode,
                errorMessage,
                nowUtc,
                nowUtc,
                clientId,
                nowUtc,
                clientId);

            await _repository.RecordFailedFileAsync(failedRecord, cancellationToken).ConfigureAwait(false);
            throw new BusinessRuleViolationException("Inbound NACHA file failed validation.", parseResult.Errors);
        }

        DateOnly currentEasternDate = _bankingCalendar.GetSchedule(nowUtc).CurrentEasternDate;
        DateOnly complianceDeadlineDate = _bankingCalendar.AddBankingDays(currentEasternDate, _options.NocComplianceBankingDays);

        List<PreparedInboundReturnCommand> preparedReturns = new(parseResult.Returns.Count);
        foreach (ParsedInboundReturnEntry ret in parseResult.Returns)
        {
            NachaInboundCatalog.TryGetReturnCodeInfo(
                ret.ReturnReasonCode,
                out AchReturnCategory category,
                out AchComplianceHoldType? holdType,
                out bool blocksDebits,
                out bool blocksCredits);

            preparedReturns.Add(new PreparedInboundReturnCommand(
                Guid.NewGuid(),
                ret.OriginalTraceNumber,
                ret.ReturnTraceNumber,
                ret.ReturnReasonCode,
                category,
                ret.TransactionCode,
                ret.PaymentDirection,
                ret.AmountCents,
                ret.DateOfDeath,
                ret.OriginalRdfiIdentification,
                ret.AddendaInformation,
                holdType,
                blocksDebits,
                blocksCredits));
        }

        List<PreparedInboundNocCommand> preparedNocs = new(parseResult.Nocs.Count);
        foreach (ParsedInboundNocEntry noc in parseResult.Nocs)
        {
            if (!NachaInboundCatalog.TryParseNocCorrectedData(
                    noc.ChangeCode,
                    noc.RawCorrectedData,
                    out ParsedNocCorrectedData? parsedData,
                    out string? nocErrorCode)
                || parsedData is null)
            {
                throw new BusinessRuleViolationException(
                    "Inbound NOC corrected data failed validation.",
                    [
                        new BusinessRuleViolation(
                            "noc.correctedData",
                            nocErrorCode ?? "INVALID_NOC_CORRECTED_DATA",
                            "NOC corrected data failed validation.")
                    ]);
            }

            Guid nocId = Guid.NewGuid();
            AeadContext aeadContext = new(AeadDomains.AchNocCorrectedData, nocId.ToString("D"));
            byte[] rawCorrectedBytes = Encoding.UTF8.GetBytes(noc.RawCorrectedData);
            EncryptedPayload encrypted;
            try
            {
                encrypted = await _encryptionService
                    .EncryptAsync(rawCorrectedBytes, aeadContext, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(rawCorrectedBytes);
            }

            preparedNocs.Add(new PreparedInboundNocCommand(
                nocId,
                noc.OriginalTraceNumber,
                noc.NocTraceNumber,
                noc.ChangeCode,
                noc.OriginalRdfiIdentification,
                encrypted.Ciphertext,
                encrypted.KeyVersion,
                parsedData.MaskedAccountNumber,
                parsedData.RoutingNumber,
                parsedData.AccountType,
                parsedData.TransactionCode,
                parsedData.MaskedSummary,
                complianceDeadlineDate,
                NachaInboundCatalog.IsHoldTriggeringNocCode(noc.ChangeCode)));
        }

        List<PreparedInboundSettlementCommand> preparedSettlements = new(parseResult.Settlements.Count);
        foreach (ParsedInboundSettlementEntry settlement in parseResult.Settlements)
        {
            preparedSettlements.Add(new PreparedInboundSettlementCommand(
                Guid.NewGuid(),
                settlement.TraceNumber,
                settlement.AmountCents,
                settlement.EffectiveEntryDate));
        }

        AchInboundFileRecord processedFile = new(
            Guid.NewGuid(),
            fileName,
            contentSha256,
            parseResult.FileType,
            AchInboundFileStatus.Processed,
            parseResult.FileHeader.ImmediateDestination,
            parseResult.FileHeader.ImmediateOrigin,
            parseResult.FileHeader.FileCreationDate,
            parseResult.FileHeader.FileCreationTime,
            parseResult.FileHeader.FileIdModifier,
            parseResult.FileControl.BatchCount,
            parseResult.FileControl.BlockCount,
            parseResult.FileControl.EntryAddendaCount,
            parseResult.FileControl.EntryHash,
            parseResult.FileControl.TotalDebitCents,
            parseResult.FileControl.TotalCreditCents,
            preparedReturns.Count,
            preparedNocs.Count,
            preparedSettlements.Count,
            MatchedEntryCount: 0,
            UnmatchedEntryCount: 0,
            ErrorCode: null,
            ErrorMessage: null,
            nowUtc,
            nowUtc,
            clientId,
            nowUtc,
            clientId);

        IngestAchInboundFilePackage package = new(
            processedFile,
            preparedReturns,
            preparedNocs,
            preparedSettlements,
            TimeSpan.FromSeconds(_options.AdvisoryLockTimeoutSeconds),
            nowUtc,
            clientId);

        return await _repository
            .IngestProcessedFileAtomicAsync(package, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<PagedResult<AchInboundFileRecord>> ListFilesAsync(
        string clientId,
        AchInboundFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _repository.ListFilesAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchInboundFileRecord> GetFileByIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _repository.FindFileByIdAsync(inboundFileId, clientId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH inbound file was not found.");
    }

    public async Task<ConfirmAchSettlementsResult> ConfirmSettlementsAsync(
        ConfirmAchSettlementsInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        List<BusinessRuleViolation> violations = [];
        int paymentCount = input.PaymentIds?.Count ?? 0;
        int traceCount = input.TraceNumbers?.Count ?? 0;
        bool hasFile = input.AchGeneratedFileId.HasValue;
        bool hasBatch = input.AchBatchId.HasValue;

        if (!hasFile && !hasBatch && paymentCount == 0 && traceCount == 0)
        {
            violations.Add(new BusinessRuleViolation(
                "targets",
                "MISSING_SETTLEMENT_TARGETS",
                "At least one of achGeneratedFileId, achBatchId, paymentIds, or traceNumbers must be specified."));
        }

        if (hasFile && input.AchGeneratedFileId == Guid.Empty)
        {
            violations.Add(new BusinessRuleViolation("achGeneratedFileId", "INVALID_FILE_ID", "Generated file ID must be a non-empty GUID."));
        }

        if (hasBatch && input.AchBatchId == Guid.Empty)
        {
            violations.Add(new BusinessRuleViolation("achBatchId", "INVALID_BATCH_ID", "Batch ID must be a non-empty GUID."));
        }

        if (paymentCount > AchInboundConstants.MaxConfirmTargetCount)
        {
            violations.Add(new BusinessRuleViolation(
                "paymentIds",
                "TOO_MANY_SETTLEMENT_TARGETS",
                $"At most {AchInboundConstants.MaxConfirmTargetCount} payment IDs may be confirmed per request."));
        }
        else if (input.PaymentIds is not null && input.PaymentIds.Any(static id => id == Guid.Empty))
        {
            violations.Add(new BusinessRuleViolation("paymentIds", "INVALID_PAYMENT_ID", "Payment IDs must be non-empty GUIDs."));
        }

        if (traceCount > AchInboundConstants.MaxConfirmTargetCount)
        {
            violations.Add(new BusinessRuleViolation(
                "traceNumbers",
                "TOO_MANY_SETTLEMENT_TARGETS",
                $"At most {AchInboundConstants.MaxConfirmTargetCount} trace numbers may be confirmed per request."));
        }
        else if (input.TraceNumbers is not null
            && input.TraceNumbers.Any(static t => string.IsNullOrEmpty(t) || t.Length != 15 || !t.All(char.IsAsciiDigit)))
        {
            violations.Add(new BusinessRuleViolation("traceNumbers", "INVALID_TRACE_NUMBER", "Trace numbers must be exactly 15 ASCII digits."));
        }

        string? odfiRef = ValidateOptionalAscii(
            input.OdfiReferenceId,
            AchInboundConstants.MaxOdfiReferenceIdLength,
            "odfiReferenceId",
            "INVALID_ODFI_REFERENCE_ID",
            violations);

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid settlement confirmation request.", violations);
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        DateOnly settlementDate = input.SettlementDate ?? _bankingCalendar.GetSchedule(nowUtc).CurrentEasternDate;

        ConfirmAchSettlementsInput normalizedInput = input with { OdfiReferenceId = odfiRef };
        return await _repository
            .ConfirmSettlementsAtomicAsync(
                clientId,
                normalizedInput,
                settlementDate,
                TimeSpan.FromSeconds(_options.AdvisoryLockTimeoutSeconds),
                nowUtc,
                cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<PagedResult<AchSettlementRecord>> ListSettlementsAsync(
        string clientId,
        AchSettlementListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _repository.ListSettlementsAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchSettlementRecord> GetSettlementByIdAsync(
        Guid settlementId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _repository.FindSettlementByIdAsync(settlementId, clientId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH settlement was not found.");
    }

    public Task<PagedResult<AchReturnRecord>> ListReturnsAsync(
        string clientId,
        AchReturnListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _repository.ListReturnsAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchReturnRecord> GetReturnByIdAsync(
        Guid returnId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _repository.FindReturnByIdAsync(returnId, clientId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH return was not found.");
    }

    public async Task<AchReturnRecord> ResolveReturnAsync(
        Guid returnId,
        string? resolutionNotes,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (returnId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH return was not found.");
        }

        List<BusinessRuleViolation> violations = [];
        string? normalizedNotes = ValidateOptionalAscii(
            resolutionNotes,
            AchInboundConstants.MaxNotesLength,
            "resolutionNotes",
            "INVALID_RESOLUTION_NOTES",
            violations);

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid return resolution request.", violations);
        }

        return await _repository
            .ResolveReturnAsync(returnId, normalizedNotes, clientId, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<PagedResult<AchNotificationOfChangeRecord>> ListNocsAsync(
        string clientId,
        AchNocListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _repository.ListNocsAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchNotificationOfChangeRecord> GetNocByIdAsync(
        Guid nocId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _repository.FindNocByIdAsync(nocId, clientId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested notification of change was not found.");
    }

    public async Task<ApplyAchNocResult> ApplyNocAsync(
        Guid nocId,
        string? resolutionNotes,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (nocId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested notification of change was not found.");
        }

        List<BusinessRuleViolation> violations = [];
        string? normalizedNotes = ValidateOptionalAscii(
            resolutionNotes,
            AchInboundConstants.MaxNotesLength,
            "resolutionNotes",
            "INVALID_RESOLUTION_NOTES",
            violations);

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid NOC apply request.", violations);
        }

        AchNotificationOfChangeEncryptedRecord noc = await _repository
            .FindEncryptedNocByIdAsync(nocId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested notification of change was not found.");

        if (noc.Status != AchNocStatus.Pending)
        {
            throw new DomainConflictException("Only PENDING notifications of change can be applied.");
        }

        AchNocTokenMutationCommand? tokenMutation = null;
        if (NachaInboundCatalog.IsHoldTriggeringNocCode(noc.ChangeCode))
        {
            if (!noc.AccountTokenId.HasValue)
            {
                throw new BusinessRuleViolationException(
                    "Unmatched NOC cannot be applied to an account token.",
                    [
                        new BusinessRuleViolation(
                            "nocId",
                            "UNMATCHED_NOC_CANNOT_APPLY",
                            "This notification of change is not matched to an active account token.")
                    ]);
            }

            AeadContext nocContext = new(AeadDomains.AchNocCorrectedData, noc.Id.ToString("D"));
            EncryptedPayload nocPayload = new(noc.CorrectedDataEncrypted, noc.EncryptionKeyVersion);
            byte[] decryptedBytes = await _encryptionService
                .DecryptAsync(nocPayload, nocContext, cancellationToken)
                .ConfigureAwait(false);

            ParsedNocCorrectedData? parsedData;
            string? nocErrorCode;
            try
            {
                string rawCorrectedData = Encoding.UTF8.GetString(decryptedBytes);
                if (!NachaInboundCatalog.TryParseNocCorrectedData(
                        noc.ChangeCode,
                        rawCorrectedData,
                        out parsedData,
                        out nocErrorCode)
                    || parsedData is null)
                {
                    throw new BusinessRuleViolationException(
                        "Stored NOC corrected data is invalid.",
                        [
                            new BusinessRuleViolation(
                                "correctedData",
                                nocErrorCode ?? "INVALID_NOC_CORRECTED_DATA",
                                "Unable to apply corrected data for this NOC change code.")
                        ]);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(decryptedBytes);
            }

            string? newAccountEncrypted = null;
            string? newKeyVersion = null;
            string? newLastFour = null;
            if (parsedData.AccountNumber is not null)
            {
                byte[] accountBytes = Encoding.UTF8.GetBytes(parsedData.AccountNumber);
                try
                {
                    AeadContext tokenContext = new(AeadDomains.AchAccountToken, noc.AccountTokenId.Value.ToString("D"));
                    EncryptedPayload reEncrypted = await _encryptionService
                        .EncryptAsync(accountBytes, tokenContext, cancellationToken)
                        .ConfigureAwait(false);
                    newAccountEncrypted = reEncrypted.Ciphertext;
                    newKeyVersion = reEncrypted.KeyVersion;
                    newLastFour = parsedData.AccountNumber.Length <= 4
                        ? parsedData.AccountNumber
                        : parsedData.AccountNumber[^4..];
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(accountBytes);
                }
            }

            tokenMutation = new AchNocTokenMutationCommand(
                noc.AccountTokenId.Value,
                newAccountEncrypted,
                newKeyVersion,
                newLastFour,
                parsedData.RoutingNumber,
                parsedData.AccountType,
                parsedData.AccountHolderName);
        }

        return await _repository
            .ApplyNocAtomicAsync(nocId, clientId, tokenMutation, normalizedNotes, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AchNotificationOfChangeRecord> DismissNocAsync(
        Guid nocId,
        string reason,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (nocId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested notification of change was not found.");
        }

        List<BusinessRuleViolation> violations = [];
        string normalizedReason = ValidateRequiredAscii(
            reason,
            AchInboundConstants.MaxNotesLength,
            "reason",
            "INVALID_DISMISSAL_REASON",
            violations);

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid NOC dismissal request.", violations);
        }

        return await _repository
            .DismissNocAsync(nocId, normalizedReason, clientId, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<PagedResult<AchComplianceHoldRecord>> ListHoldsAsync(
        string clientId,
        AchComplianceHoldListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        return _repository.ListHoldsAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<AchComplianceHoldRecord> GetHoldByIdAsync(
        Guid holdId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        return await _repository.FindHoldByIdAsync(holdId, clientId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested compliance hold was not found.");
    }

    public Task<PagedResult<AchComplianceHoldRecord>> SearchHoldsAsync(
        SearchAchComplianceHoldsInput input,
        string clientId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(pageRequest);

        if (input.AccountTokenId == Guid.Empty)
        {
            throw new BusinessRuleViolationException(
                "Invalid compliance hold search request.",
                [
                    new BusinessRuleViolation(
                        "accountTokenId",
                        "INVALID_TOKEN_ID",
                        "Account token ID must be a non-empty GUID.")
                ]);
        }

        return _repository.SearchHoldsByAccountTokenAsync(clientId, input, pageRequest, cancellationToken);
    }

    public async Task<AchComplianceHoldRecord> ReleaseHoldAsync(
        Guid holdId,
        string releaseReason,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        if (holdId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested compliance hold was not found.");
        }

        List<BusinessRuleViolation> violations = [];
        string normalizedReason = ValidateRequiredAscii(
            releaseReason,
            AchInboundConstants.MaxNotesLength,
            "releaseReason",
            "INVALID_RELEASE_REASON",
            violations);

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid compliance hold release request.", violations);
        }

        return await _repository
            .ReleaseHoldAsync(holdId, normalizedReason, clientId, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AchReturnRatesRecord> GetReturnRatesAsync(
        string clientId,
        int? windowDays,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        int effectiveWindowDays = windowDays ?? _options.ReturnRateWindowDays;
        if (effectiveWindowDays < AchInboundConstants.MinReturnRateWindowDays
            || effectiveWindowDays > AchInboundConstants.MaxReturnRateWindowDays)
        {
            throw new BusinessRuleViolationException(
                "Invalid return rate window.",
                [
                    new BusinessRuleViolation(
                        "windowDays",
                        "INVALID_WINDOW_DAYS",
                        $"Window days must be between {AchInboundConstants.MinReturnRateWindowDays} and {AchInboundConstants.MaxReturnRateWindowDays}.")
                ]);
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        DateTimeOffset windowStartUtc = nowUtc.AddDays(-effectiveWindowDays);

        AchReturnRateSnapshot snapshot = await _repository
            .GetDebitReturnRateSnapshotAsync(clientId, windowStartUtc, nowUtc, cancellationToken)
            .ConfigureAwait(false);

        decimal unauthorizedRate = ComputeRatePercent(snapshot.UnauthorizedReturnCount, snapshot.TotalDebitEntryCount);
        decimal administrativeRate = ComputeRatePercent(snapshot.AdministrativeReturnCount, snapshot.TotalDebitEntryCount);
        decimal overallRate = ComputeRatePercent(snapshot.OverallReturnCount, snapshot.TotalDebitEntryCount);

        bool unauthorizedExceeded = unauthorizedRate > _options.UnauthorizedReturnRateThresholdPercent;
        bool administrativeExceeded = administrativeRate > _options.AdministrativeReturnRateThresholdPercent;
        bool overallExceeded = overallRate > _options.OverallReturnRateThresholdPercent;

        return new AchReturnRatesRecord(
            clientId,
            effectiveWindowDays,
            windowStartUtc,
            nowUtc,
            nowUtc,
            snapshot.TotalDebitEntryCount,
            snapshot.TotalDebitAmountCents,
            snapshot.UnauthorizedReturnCount,
            snapshot.UnauthorizedReturnAmountCents,
            unauthorizedRate,
            _options.UnauthorizedReturnRateThresholdPercent,
            unauthorizedExceeded,
            snapshot.AdministrativeReturnCount,
            snapshot.AdministrativeReturnAmountCents,
            administrativeRate,
            _options.AdministrativeReturnRateThresholdPercent,
            administrativeExceeded,
            snapshot.OverallReturnCount,
            snapshot.OverallReturnAmountCents,
            overallRate,
            _options.OverallReturnRateThresholdPercent,
            overallExceeded,
            unauthorizedExceeded || administrativeExceeded || overallExceeded);
    }

    private static decimal ComputeRatePercent(int returnCount, int totalDebitCount)
    {
        if (totalDebitCount <= 0)
        {
            return returnCount <= 0 ? 0m : 100m;
        }

        return Math.Round(returnCount * 100m / totalDebitCount, 4, MidpointRounding.AwayFromZero);
    }

    private static string BuildSanitizedErrorSummary(IReadOnlyList<BusinessRuleViolation> errors)
    {
        if (errors.Count == 0)
        {
            return "Inbound NACHA file failed validation.";
        }

        string joined = string.Join(
            " ",
            errors.Take(3).Select(static e => $"{e.Code}: {e.Message}"));
        return Truncate(joined, AchInboundConstants.MaxErrorMessageLength);
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    private static string? ValidateOptionalAscii(
        string? value,
        int maxLength,
        string field,
        string code,
        List<BusinessRuleViolation> violations)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        if (trimmed.Length > maxLength || !NachaFieldValidator.IsPrintableAscii(trimmed))
        {
            violations.Add(new BusinessRuleViolation(
                field,
                code,
                $"Field '{field}' must be 1 to {maxLength} printable US-ASCII characters."));
            return null;
        }

        return trimmed;
    }

    private static string ValidateRequiredAscii(
        string? value,
        int maxLength,
        string field,
        string code,
        List<BusinessRuleViolation> violations)
    {
        string? trimmed = ValidateOptionalAscii(value, maxLength, field, code, violations);
        if (trimmed is null && !violations.Any(v => string.Equals(v.Field, field, StringComparison.Ordinal)))
        {
            violations.Add(new BusinessRuleViolation(
                field,
                code,
                $"Field '{field}' is required and must be 1 to {maxLength} printable US-ASCII characters."));
            return string.Empty;
        }

        return trimmed ?? string.Empty;
    }
}
