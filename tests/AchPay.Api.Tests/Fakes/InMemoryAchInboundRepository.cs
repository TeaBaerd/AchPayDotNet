using System.Globalization;
using System.Text.Json;
using AchPay.Abstractions.Compliance;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Inbound;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAchInboundRepository : IAchInboundRepository
{
    private static readonly HashSet<string> HoldTriggeringNocCodes = new(StringComparer.Ordinal)
    {
        "C01", "C02", "C03", "C04", "C05", "C06", "C07"
    };

    private readonly Lock _sync = new();
    private readonly Dictionary<Guid, AchInboundFileRecord> _files = [];
    private readonly Dictionary<Guid, AchReturnRecord> _returns = [];
    private readonly Dictionary<Guid, (AchNotificationOfChangeRecord Public, AchNotificationOfChangeEncryptedRecord Encrypted)> _nocs = [];
    private readonly Dictionary<Guid, AchSettlementRecord> _settlements = [];
    private readonly Dictionary<Guid, AchComplianceHoldRecord> _holds = [];

    private readonly InMemoryAccountTokenRepository _tokenRepository;
    private readonly InMemoryAchPaymentRepository _paymentRepository;
    private readonly InMemoryAchFileRepository _fileRepository;
    private readonly IKeysetCursorCodec _cursorCodec;

    public InMemoryAchInboundRepository(
        InMemoryAccountTokenRepository tokenRepository,
        InMemoryAchPaymentRepository paymentRepository,
        InMemoryAchFileRepository fileRepository,
        IKeysetCursorCodec cursorCodec)
    {
        _tokenRepository = tokenRepository;
        _paymentRepository = paymentRepository;
        _fileRepository = fileRepository;
        _cursorCodec = cursorCodec;
    }

    public Task<AchInboundFileRecord?> FindFileByContentSha256Async(
        string clientId,
        string contentSha256,
        CancellationToken cancellationToken = default)
    {
        string normalized = contentSha256.Trim().ToLowerInvariant();
        lock (_sync)
        {
            AchInboundFileRecord? file = _files.Values.SingleOrDefault(f =>
                string.Equals(f.CreatedBy, clientId, StringComparison.Ordinal)
                && string.Equals(f.ContentSha256, normalized, StringComparison.Ordinal));
            return Task.FromResult(file);
        }
    }

    public Task<AchInboundFileRecord> RecordFailedFileAsync(
        AchInboundFileRecord failedFile,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AchInboundFileRecord? existing = _files.Values.SingleOrDefault(f =>
                string.Equals(f.CreatedBy, failedFile.CreatedBy, StringComparison.Ordinal)
                && string.Equals(f.ContentSha256, failedFile.ContentSha256, StringComparison.Ordinal));
            if (existing is not null)
            {
                return Task.FromResult(existing);
            }

            _files[failedFile.Id] = failedFile;
            return Task.FromResult(failedFile);
        }
    }

    public Task<IngestAchInboundFileResult?> GetReplayResultByFileIdAsync(
        Guid inboundFileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_files.TryGetValue(inboundFileId, out AchInboundFileRecord? file)
                || !string.Equals(file.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<IngestAchInboundFileResult?>(null);
            }

            return Task.FromResult<IngestAchInboundFileResult?>(BuildReplayLocked(file, clientId));
        }
    }

    public Task<IngestAchInboundFileResult> IngestProcessedFileAtomicAsync(
        IngestAchInboundFilePackage package,
        CancellationToken cancellationToken = default)
    {
        string clientId = package.File.CreatedBy;
        lock (_sync)
        {
            AchInboundFileRecord? existing = _files.Values.SingleOrDefault(f =>
                string.Equals(f.CreatedBy, clientId, StringComparison.Ordinal)
                && string.Equals(f.ContentSha256, package.File.ContentSha256, StringComparison.Ordinal));
            if (existing is not null)
            {
                return Task.FromResult(BuildReplayLocked(existing, clientId));
            }

            int matched = 0;
            int unmatched = 0;
            int holdsCreated = 0;
            HashSet<Guid> affectedBatchIds = [];
            List<AchReturnRecord> newReturns = [];
            List<AchNotificationOfChangeRecord> newNocs = [];
            List<AchSettlementRecord> newSettlements = [];
            List<AchOutboxEventDraft> outbox = [];

            foreach (PreparedInboundReturnCommand ret in package.Returns)
            {
                AchPaymentRecord? payment = _paymentRepository.GetClientPaymentByTraceNumber(clientId, ret.OriginalTraceNumber);
                AchInboundMatchStatus matchStatus;
                if (payment is not null)
                {
                    if (payment.Status is AchPaymentStatus.Transmitted or AchPaymentStatus.Settled)
                    {
                        _paymentRepository.TransitionPaymentInbound(
                            payment.Id,
                            payment.Status,
                            AchPaymentStatus.Returned,
                            $"Inbound return {ret.ReturnReasonCode} (trace {ret.OriginalTraceNumber}).",
                            package.ProcessedAtUtc,
                            package.Actor);
                        matchStatus = AchInboundMatchStatus.Matched;
                        matched++;
                        if (payment.AchBatchId.HasValue)
                        {
                            affectedBatchIds.Add(payment.AchBatchId.Value);
                        }

                        outbox.Add(new AchOutboxEventDraft(
                            Guid.NewGuid(),
                            clientId,
                            AchOutboxEventTypes.PaymentReturned,
                            AchOutboxAggregateTypes.AchPayment,
                            payment.Id,
                            $"payment-returned:{ret.Id:D}",
                            JsonSerializer.Serialize(new
                            {
                                paymentId = payment.Id.ToString("D"),
                                returnId = ret.Id.ToString("D"),
                                clientId,
                                status = "RETURNED",
                                returnReasonCode = ret.ReturnReasonCode,
                                amountCents = ret.AmountCents,
                                originalTraceNumber = ret.OriginalTraceNumber,
                                occurredAtUtc = package.ProcessedAtUtc.ToString("O", CultureInfo.InvariantCulture)
                            }),
                            package.ProcessedAtUtc,
                        package.Actor));
                    }
                    else if (payment.Status == AchPaymentStatus.Returned)
                    {
                        matchStatus = AchInboundMatchStatus.AlreadyProcessed;
                        unmatched++;
                    }
                    else
                    {
                        matchStatus = AchInboundMatchStatus.InvalidPaymentState;
                        unmatched++;
                    }
                }
                else
                {
                    matchStatus = AchInboundMatchStatus.Unmatched;
                    unmatched++;
                }

                AchReturnRecord record = new(
                    ret.Id,
                    package.File.Id,
                    payment?.Id,
                    payment?.AccountTokenId,
                    payment?.AchBatchId,
                    payment?.AchGeneratedFileId,
                    ret.OriginalTraceNumber,
                    ret.ReturnTraceNumber,
                    ret.ReturnReasonCode,
                    ret.ReturnCategory,
                    ret.TransactionCode,
                    ret.PaymentDirection,
                    ret.AmountCents,
                    ret.DateOfDeath,
                    ret.OriginalRdfiIdentification,
                    ret.AddendaInformation,
                    matchStatus,
                    AchReturnStatus.Open,
                    null,
                    null,
                    null,
                    package.ProcessedAtUtc,
                    clientId,
                    package.ProcessedAtUtc,
                    clientId);
                _returns[record.Id] = record;
                newReturns.Add(record);

                if (matchStatus == AchInboundMatchStatus.Matched
                    && payment is not null
                    && ret.HoldType.HasValue
                    && TryAddHoldLocked(
                        payment.AccountTokenId,
                        ret.HoldType.Value,
                        ret.ReturnReasonCode,
                        ret.HoldBlocksDebits,
                        ret.HoldBlocksCredits,
                        sourceReturnId: record.Id,
                        sourceNocId: null,
                        package.ProcessedAtUtc,
                        clientId))
                {
                    holdsCreated++;
                }
            }

            foreach (PreparedInboundNocCommand noc in package.Nocs)
            {
                AchPaymentRecord? payment = _paymentRepository.GetClientPaymentByTraceNumber(clientId, noc.OriginalTraceNumber);
                AchInboundMatchStatus matchStatus = payment is not null ? AchInboundMatchStatus.Matched : AchInboundMatchStatus.Unmatched;
                if (matchStatus == AchInboundMatchStatus.Matched && payment is not null)
                {
                    matched++;
                    outbox.Add(new AchOutboxEventDraft(
                        Guid.NewGuid(),
                        clientId,
                        AchOutboxEventTypes.AccountNocReceived,
                        AchOutboxAggregateTypes.AchNotificationOfChange,
                        noc.Id,
                        $"account-noc-received:{noc.Id:D}",
                        JsonSerializer.Serialize(new
                        {
                            nocId = noc.Id.ToString("D"),
                            paymentId = payment.Id.ToString("D"),
                            clientId,
                            changeCode = noc.ChangeCode,
                            complianceDeadlineDate = noc.ComplianceDeadlineDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            originalTraceNumber = noc.OriginalTraceNumber,
                            occurredAtUtc = package.ProcessedAtUtc.ToString("O", CultureInfo.InvariantCulture)
                        }),
                        package.ProcessedAtUtc,
                        package.Actor));
                }
                else
                {
                    unmatched++;
                }

                AchNotificationOfChangeRecord publicRec = new(
                    noc.Id,
                    package.File.Id,
                    payment?.Id,
                    payment?.AccountTokenId,
                    noc.OriginalTraceNumber,
                    noc.NocTraceNumber,
                    noc.ChangeCode,
                    noc.OriginalRdfiIdentification,
                    noc.MaskedCorrectedAccountNumber,
                    noc.CorrectedRoutingNumber,
                    noc.CorrectedAccountType,
                    noc.CorrectedTransactionCode,
                    noc.MaskedCorrectedDataSummary,
                    noc.ComplianceDeadlineDate,
                    matchStatus,
                    AchNocStatus.Pending,
                    null,
                    null,
                    null,
                    null,
                    null,
                    package.ProcessedAtUtc,
                    clientId,
                    package.ProcessedAtUtc,
                    clientId);

                AchNotificationOfChangeEncryptedRecord encRec = new(
                    noc.Id,
                    package.File.Id,
                    payment?.Id,
                    payment?.AccountTokenId,
                    noc.ChangeCode,
                    noc.CorrectedDataEncrypted,
                    noc.EncryptionKeyVersion,
                    matchStatus,
                    AchNocStatus.Pending,
                    clientId);

                _nocs[noc.Id] = (publicRec, encRec);
                newNocs.Add(publicRec);

                if (matchStatus == AchInboundMatchStatus.Matched
                    && payment is not null
                    && noc.TriggersComplianceHold
                    && TryAddHoldLocked(
                        payment.AccountTokenId,
                        AchComplianceHoldType.NocCorrectionRequired,
                        noc.ChangeCode,
                        blocksDebits: true,
                        blocksCredits: true,
                        sourceReturnId: null,
                        sourceNocId: noc.Id,
                        package.ProcessedAtUtc,
                        clientId))
                {
                    holdsCreated++;
                }
            }

            foreach (PreparedInboundSettlementCommand settlement in package.Settlements)
            {
                AchPaymentRecord? payment = _paymentRepository.GetClientPaymentByTraceNumber(clientId, settlement.TraceNumber);
                AchInboundMatchStatus matchStatus;
                if (payment is not null)
                {
                    if (payment.Status == AchPaymentStatus.Transmitted)
                    {
                        _paymentRepository.TransitionPaymentInbound(
                            payment.Id,
                            AchPaymentStatus.Transmitted,
                            AchPaymentStatus.Settled,
                            $"Settled via inbound file (trace {settlement.TraceNumber}).",
                            package.ProcessedAtUtc,
                            package.Actor);
                        matchStatus = AchInboundMatchStatus.Matched;
                        matched++;
                        if (payment.AchBatchId.HasValue)
                        {
                            affectedBatchIds.Add(payment.AchBatchId.Value);
                        }

                        outbox.Add(new AchOutboxEventDraft(
                            Guid.NewGuid(),
                            clientId,
                            AchOutboxEventTypes.PaymentSettled,
                            AchOutboxAggregateTypes.AchPayment,
                            payment.Id,
                            $"payment-settled:{payment.Id:D}",
                            JsonSerializer.Serialize(new
                            {
                                paymentId = payment.Id.ToString("D"),
                                settlementId = settlement.Id.ToString("D"),
                                clientId,
                                status = "SETTLED",
                                amountCents = settlement.AmountCents,
                                settlementDate = settlement.SettlementDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                                traceNumber = settlement.TraceNumber,
                                source = "INBOUND_FILE",
                                occurredAtUtc = package.ProcessedAtUtc.ToString("O", CultureInfo.InvariantCulture)
                            }),
                            package.ProcessedAtUtc,
                        package.Actor));
                    }
                    else if (payment.Status == AchPaymentStatus.Settled)
                    {
                        matchStatus = AchInboundMatchStatus.AlreadyProcessed;
                        unmatched++;
                    }
                    else
                    {
                        matchStatus = AchInboundMatchStatus.InvalidPaymentState;
                        unmatched++;
                    }
                }
                else
                {
                    matchStatus = AchInboundMatchStatus.Unmatched;
                    unmatched++;
                }

                AchSettlementRecord record = new(
                    settlement.Id,
                    package.File.Id,
                    payment?.Id,
                    payment?.AchBatchId,
                    payment?.AchGeneratedFileId,
                    settlement.TraceNumber,
                    settlement.AmountCents,
                    settlement.SettlementDate,
                    AchSettlementSource.InboundFile,
                    null,
                    matchStatus,
                    package.ProcessedAtUtc,
                    clientId,
                    package.ProcessedAtUtc,
                    clientId);
                _settlements[record.Id] = record;
                newSettlements.Add(record);
            }

            AchInboundFileRecord savedFile = package.File with
            {
                MatchedEntryCount = matched,
                UnmatchedEntryCount = unmatched
            };
            _files[savedFile.Id] = savedFile;

            if (outbox.Count > 0)
            {
                _paymentRepository.AddOutboxEvents(outbox);
            }

            IReadOnlyList<Guid> settledBatchIds = RollupSettledBatches(clientId, affectedBatchIds, package.ProcessedAtUtc, package.Actor);

            return Task.FromResult(new IngestAchInboundFileResult(
                savedFile,
                IsReplay: false,
                newReturns,
                newNocs,
                newSettlements,
                holdsCreated,
                settledBatchIds));
        }
    }

    public Task<ConfirmAchSettlementsResult> ConfirmSettlementsAtomicAsync(
        string clientId,
        ConfirmAchSettlementsInput input,
        DateOnly settlementDate,
        TimeSpan advisoryLockTimeout,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (input.AchGeneratedFileId.HasValue
                && _fileRepository.GetFileForTransmission(input.AchGeneratedFileId.Value, clientId) is null)
            {
                throw new ResourceNotFoundException("The requested ACH generated file was not found.");
            }

            if (input.AchBatchId.HasValue)
            {
                AchPay.Abstractions.Files.AchBatchRecord batch = _fileRepository.GetBatchForClient(input.AchBatchId.Value, clientId)
                    ?? throw new ResourceNotFoundException("The requested ACH batch was not found.");

                if (input.AchGeneratedFileId.HasValue && batch.AchGeneratedFileId != input.AchGeneratedFileId.Value)
                {
                    throw new BusinessRuleViolationException(
                        "Invalid settlement confirmation target.",
                        [
                            new BusinessRuleViolation(
                                "achBatchId",
                                "BATCH_FILE_MISMATCH",
                                "The specified batch does not belong to the specified generated file.")
                        ]);
                }
            }

            HashSet<Guid> targetIds = [];
            if (input.PaymentIds is { Count: > 0 })
            {
                Guid[] distinct = input.PaymentIds.Distinct().ToArray();
                IReadOnlyList<AchPaymentRecord> found = _paymentRepository.GetClientPaymentsByIds(clientId, distinct);
                if (found.Count != distinct.Length)
                {
                    throw new ResourceNotFoundException("One or more specified ACH payments were not found.");
                }

                foreach (AchPaymentRecord p in found)
                {
                    targetIds.Add(p.Id);
                }
            }

            if (input.TraceNumbers is { Count: > 0 })
            {
                foreach (string trace in input.TraceNumbers.Distinct(StringComparer.Ordinal))
                {
                    AchPay.Abstractions.Files.AchFileTraceMappingRecord mapping = _fileRepository.FindTraceMapping(clientId, trace)
                        ?? throw new ResourceNotFoundException("One or more specified trace numbers were not found.");
                    targetIds.Add(mapping.AchPaymentId);
                }
            }

            if (input.AchBatchId.HasValue)
            {
                foreach (AchPaymentRecord p in _paymentRepository.GetClientPaymentsByBatchId(clientId, input.AchBatchId.Value))
                {
                    targetIds.Add(p.Id);
                }
            }
            else if (input.AchGeneratedFileId.HasValue)
            {
                foreach (AchPaymentRecord p in _paymentRepository.GetClientPaymentsByFileId(clientId, input.AchGeneratedFileId.Value))
                {
                    targetIds.Add(p.Id);
                }
            }

            if (targetIds.Count == 0)
            {
                throw new DomainConflictException("No transmitted payments are eligible for settlement confirmation.");
            }

            int settled = 0;
            int alreadySettled = 0;
            int skipped = 0;
            HashSet<Guid> affectedBatchIds = [];
            List<AchSettlementRecord> newSettlements = [];
            List<AchOutboxEventDraft> outbox = [];

            foreach (AchPaymentRecord payment in _paymentRepository.GetClientPaymentsByIds(clientId, targetIds))
            {
                if (payment.Status == AchPaymentStatus.Transmitted)
                {
                    _paymentRepository.TransitionPaymentInbound(
                        payment.Id,
                        AchPaymentStatus.Transmitted,
                        AchPaymentStatus.Settled,
                        "Settled via manual ODFI settlement confirmation.",
                        utcNow,
                        clientId);

                    AchSettlementRecord rec = new(
                        Guid.NewGuid(),
                        null,
                        payment.Id,
                        payment.AchBatchId,
                        payment.AchGeneratedFileId,
                        payment.TraceNumber!,
                        payment.AmountCents,
                        settlementDate,
                        AchSettlementSource.ManualConfirmation,
                        input.OdfiReferenceId,
                        AchInboundMatchStatus.Matched,
                        utcNow,
                        clientId,
                        utcNow,
                        clientId);
                    _settlements[rec.Id] = rec;
                    newSettlements.Add(rec);

                    outbox.Add(new AchOutboxEventDraft(
                        Guid.NewGuid(),
                        clientId,
                        AchOutboxEventTypes.PaymentSettled,
                        AchOutboxAggregateTypes.AchPayment,
                        payment.Id,
                        $"payment-settled:{payment.Id:D}",
                        JsonSerializer.Serialize(new
                        {
                            paymentId = payment.Id.ToString("D"),
                            settlementId = rec.Id.ToString("D"),
                            clientId,
                            status = "SETTLED",
                            amountCents = payment.AmountCents,
                            settlementDate = settlementDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                            traceNumber = payment.TraceNumber,
                            source = "MANUAL_CONFIRMATION",
                            occurredAtUtc = utcNow.ToString("O", CultureInfo.InvariantCulture)
                        }),
                        utcNow,
                        clientId));

                    if (payment.AchBatchId.HasValue)
                    {
                        affectedBatchIds.Add(payment.AchBatchId.Value);
                    }

                    settled++;
                }
                else if (payment.Status == AchPaymentStatus.Settled)
                {
                    alreadySettled++;
                    if (payment.AchBatchId.HasValue)
                    {
                        affectedBatchIds.Add(payment.AchBatchId.Value);
                    }
                }
                else
                {
                    skipped++;
                }
            }

            if (settled == 0 && alreadySettled == 0)
            {
                throw new DomainConflictException("No transmitted payments are eligible for settlement confirmation.");
            }

            if (outbox.Count > 0)
            {
                _paymentRepository.AddOutboxEvents(outbox);
            }

            IReadOnlyList<Guid> settledBatchIds = RollupSettledBatches(clientId, affectedBatchIds, utcNow, clientId);
            return Task.FromResult(new ConfirmAchSettlementsResult(settled, alreadySettled, skipped, settledBatchIds, newSettlements));
        }
    }

    public Task<AchInboundFileRecord?> FindFileByIdAsync(Guid inboundFileId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_files.TryGetValue(inboundFileId, out AchInboundFileRecord? f)
                && string.Equals(f.CreatedBy, clientId, StringComparison.Ordinal) ? f : null);
        }
    }

    public Task<PagedResult<AchInboundFileRecord>> ListFilesAsync(
        string clientId,
        AchInboundFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchInboundFileRecord> query = _files.Values
                .Where(f => string.Equals(f.CreatedBy, clientId, StringComparison.Ordinal));
            if (filter.Status.HasValue)
            {
                query = query.Where(f => f.Status == filter.Status.Value);
            }

            if (filter.FileType.HasValue)
            {
                query = query.Where(f => f.FileType == filter.FileType.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static f => new KeysetCursor(f.CreatedAtUtc, f.Id)));
        }
    }

    public Task<AchSettlementRecord?> FindSettlementByIdAsync(Guid settlementId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_settlements.TryGetValue(settlementId, out AchSettlementRecord? s)
                && string.Equals(s.CreatedBy, clientId, StringComparison.Ordinal) ? s : null);
        }
    }

    public Task<PagedResult<AchSettlementRecord>> ListSettlementsAsync(
        string clientId,
        AchSettlementListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchSettlementRecord> query = _settlements.Values
                .Where(s => string.Equals(s.CreatedBy, clientId, StringComparison.Ordinal));
            if (filter.AchInboundFileId.HasValue)
            {
                query = query.Where(s => s.AchInboundFileId == filter.AchInboundFileId.Value);
            }

            if (filter.AchGeneratedFileId.HasValue)
            {
                query = query.Where(s => s.AchGeneratedFileId == filter.AchGeneratedFileId.Value);
            }

            if (filter.AchBatchId.HasValue)
            {
                query = query.Where(s => s.AchBatchId == filter.AchBatchId.Value);
            }

            if (filter.AchPaymentId.HasValue)
            {
                query = query.Where(s => s.AchPaymentId == filter.AchPaymentId.Value);
            }

            if (filter.MatchStatus.HasValue)
            {
                query = query.Where(s => s.MatchStatus == filter.MatchStatus.Value);
            }

            if (filter.SettlementDateFrom.HasValue)
            {
                query = query.Where(s => s.SettlementDate >= filter.SettlementDateFrom.Value);
            }

            if (filter.SettlementDateTo.HasValue)
            {
                query = query.Where(s => s.SettlementDate <= filter.SettlementDateTo.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static s => new KeysetCursor(s.CreatedAtUtc, s.Id)));
        }
    }

    public Task<AchReturnRecord?> FindReturnByIdAsync(Guid returnId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_returns.TryGetValue(returnId, out AchReturnRecord? r)
                && string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal) ? r : null);
        }
    }

    public Task<PagedResult<AchReturnRecord>> ListReturnsAsync(
        string clientId,
        AchReturnListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchReturnRecord> query = _returns.Values
                .Where(r => string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal));
            if (filter.AchInboundFileId.HasValue)
            {
                query = query.Where(r => r.AchInboundFileId == filter.AchInboundFileId.Value);
            }

            if (filter.AchPaymentId.HasValue)
            {
                query = query.Where(r => r.AchPaymentId == filter.AchPaymentId.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.ReturnReasonCode))
            {
                string code = filter.ReturnReasonCode.Trim().ToUpperInvariant();
                query = query.Where(r => string.Equals(r.ReturnReasonCode, code, StringComparison.Ordinal));
            }

            if (filter.ReturnCategory.HasValue)
            {
                query = query.Where(r => r.ReturnCategory == filter.ReturnCategory.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(r => r.Status == filter.Status.Value);
            }

            if (filter.MatchStatus.HasValue)
            {
                query = query.Where(r => r.MatchStatus == filter.MatchStatus.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static r => new KeysetCursor(r.CreatedAtUtc, r.Id)));
        }
    }

    public Task<AchReturnRecord> ResolveReturnAsync(
        Guid returnId,
        string? resolutionNotes,
        string clientId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_returns.TryGetValue(returnId, out AchReturnRecord? r)
                || !string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal))
            {
                throw new ResourceNotFoundException("The requested ACH return was not found.");
            }

            if (r.Status != AchReturnStatus.Open)
            {
                throw new DomainConflictException("Only OPEN returns can be resolved.");
            }

            AchReturnRecord updated = r with
            {
                Status = AchReturnStatus.Resolved,
                ResolvedAtUtc = resolvedAtUtc,
                ResolvedBy = clientId,
                ResolutionNotes = resolutionNotes,
                UpdatedAtUtc = resolvedAtUtc,
                UpdatedBy = clientId
            };
            _returns[returnId] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<AchNotificationOfChangeRecord?> FindNocByIdAsync(Guid nocId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_nocs.TryGetValue(nocId, out var pair)
                && string.Equals(pair.Public.CreatedBy, clientId, StringComparison.Ordinal) ? pair.Public : null);
        }
    }

    public Task<AchNotificationOfChangeEncryptedRecord?> FindEncryptedNocByIdAsync(Guid nocId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_nocs.TryGetValue(nocId, out var pair)
                && string.Equals(pair.Encrypted.CreatedBy, clientId, StringComparison.Ordinal) ? pair.Encrypted : null);
        }
    }

    public Task<PagedResult<AchNotificationOfChangeRecord>> ListNocsAsync(
        string clientId,
        AchNocListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchNotificationOfChangeRecord> query = _nocs.Values
                .Select(static pair => pair.Public)
                .Where(n => string.Equals(n.CreatedBy, clientId, StringComparison.Ordinal));
            if (filter.AchInboundFileId.HasValue)
            {
                query = query.Where(n => n.AchInboundFileId == filter.AchInboundFileId.Value);
            }

            if (filter.AchPaymentId.HasValue)
            {
                query = query.Where(n => n.AchPaymentId == filter.AchPaymentId.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.ChangeCode))
            {
                string code = filter.ChangeCode.Trim().ToUpperInvariant();
                query = query.Where(n => string.Equals(n.ChangeCode, code, StringComparison.Ordinal));
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(n => n.Status == filter.Status.Value);
            }

            if (filter.MatchStatus.HasValue)
            {
                query = query.Where(n => n.MatchStatus == filter.MatchStatus.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static n => new KeysetCursor(n.CreatedAtUtc, n.Id)));
        }
    }

    public Task<ApplyAchNocResult> ApplyNocAtomicAsync(
        Guid nocId,
        string clientId,
        AchNocTokenMutationCommand? tokenMutation,
        string? resolutionNotes,
        DateTimeOffset appliedAtUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_nocs.TryGetValue(nocId, out var pair)
                || !string.Equals(pair.Public.CreatedBy, clientId, StringComparison.Ordinal))
            {
                throw new ResourceNotFoundException("The requested notification of change was not found.");
            }

            if (pair.Public.Status != AchNocStatus.Pending)
            {
                throw new DomainConflictException("Only PENDING notifications of change can be applied.");
            }

            bool tokenUpdated = false;
            if (tokenMutation is not null)
            {
                tokenUpdated = _tokenRepository.TryApplyNocCorrection(
                    tokenMutation.AccountTokenId,
                    clientId,
                    tokenMutation.NewAccountNumberEncrypted,
                    tokenMutation.NewEncryptionKeyVersion,
                    tokenMutation.NewAccountNumberLastFour,
                    tokenMutation.NewRoutingNumber,
                    tokenMutation.NewAccountType,
                    tokenMutation.NewAccountHolderName);
                if (!tokenUpdated)
                {
                    throw new DomainConflictException("The associated account token is no longer active.");
                }
            }

            AchNotificationOfChangeRecord updatedPublic = pair.Public with
            {
                Status = AchNocStatus.Applied,
                AppliedAtUtc = appliedAtUtc,
                AppliedBy = clientId,
                ResolutionNotes = resolutionNotes,
                UpdatedAtUtc = appliedAtUtc,
                UpdatedBy = clientId
            };
            AchNotificationOfChangeEncryptedRecord updatedEnc = pair.Encrypted with { Status = AchNocStatus.Applied };
            _nocs[nocId] = (updatedPublic, updatedEnc);

            List<Guid> releasedHoldIds = [];
            if (updatedPublic.AccountTokenId.HasValue && HoldTriggeringNocCodes.Contains(updatedPublic.ChangeCode))
            {
                bool othersPending = _nocs.Values.Any(other =>
                    other.Public.Id != nocId
                    && string.Equals(other.Public.CreatedBy, clientId, StringComparison.Ordinal)
                    && other.Public.AccountTokenId == updatedPublic.AccountTokenId.Value
                    && other.Public.Status == AchNocStatus.Pending
                    && HoldTriggeringNocCodes.Contains(other.Public.ChangeCode));

                if (!othersPending)
                {
                    foreach (Guid holdId in _holds.Keys.ToArray())
                    {
                        AchComplianceHoldRecord h = _holds[holdId];
                        if (string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal)
                            && h.AccountTokenId == updatedPublic.AccountTokenId.Value
                            && h.HoldType == AchComplianceHoldType.NocCorrectionRequired
                            && h.Status == AchComplianceHoldStatus.Active)
                        {
                            _holds[holdId] = h with
                            {
                                Status = AchComplianceHoldStatus.Released,
                                ReleasedAtUtc = appliedAtUtc,
                                ReleasedBy = clientId,
                                ReleaseReason = "Automatically released upon applying NOC correction.",
                                UpdatedAtUtc = appliedAtUtc,
                                UpdatedBy = clientId
                            };
                            releasedHoldIds.Add(holdId);
                        }
                    }
                }
            }

            return Task.FromResult(new ApplyAchNocResult(updatedPublic, tokenUpdated, releasedHoldIds));
        }
    }

    public Task<AchNotificationOfChangeRecord> DismissNocAsync(
        Guid nocId,
        string reason,
        string clientId,
        DateTimeOffset dismissedAtUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_nocs.TryGetValue(nocId, out var pair)
                || !string.Equals(pair.Public.CreatedBy, clientId, StringComparison.Ordinal))
            {
                throw new ResourceNotFoundException("The requested notification of change was not found.");
            }

            if (pair.Public.Status != AchNocStatus.Pending)
            {
                throw new DomainConflictException("Only PENDING notifications of change can be dismissed.");
            }

            AchNotificationOfChangeRecord updatedPublic = pair.Public with
            {
                Status = AchNocStatus.Dismissed,
                DismissedAtUtc = dismissedAtUtc,
                DismissedBy = clientId,
                ResolutionNotes = reason,
                UpdatedAtUtc = dismissedAtUtc,
                UpdatedBy = clientId
            };
            _nocs[nocId] = (updatedPublic, pair.Encrypted with { Status = AchNocStatus.Dismissed });
            return Task.FromResult(updatedPublic);
        }
    }

    public Task<AchComplianceHoldRecord?> FindHoldByIdAsync(Guid holdId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            return Task.FromResult(_holds.TryGetValue(holdId, out AchComplianceHoldRecord? h)
                && string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal) ? h : null);
        }
    }

    public Task<PagedResult<AchComplianceHoldRecord>> ListHoldsAsync(
        string clientId,
        AchComplianceHoldListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchComplianceHoldRecord> query = _holds.Values
                .Where(h => string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal));
            if (filter.HoldType.HasValue)
            {
                query = query.Where(h => h.HoldType == filter.HoldType.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(h => h.Status == filter.Status.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static h => new KeysetCursor(h.CreatedAtUtc, h.Id)));
        }
    }

    public Task<PagedResult<AchComplianceHoldRecord>> SearchHoldsByAccountTokenAsync(
        string clientId,
        SearchAchComplianceHoldsInput input,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchComplianceHoldRecord> query = _holds.Values
                .Where(h => string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal)
                    && h.AccountTokenId == input.AccountTokenId);
            if (input.HoldType.HasValue)
            {
                query = query.Where(h => h.HoldType == input.HoldType.Value);
            }

            if (input.Status.HasValue)
            {
                query = query.Where(h => h.Status == input.Status.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static h => new KeysetCursor(h.CreatedAtUtc, h.Id)));
        }
    }

    public Task<AchComplianceHoldRecord> ReleaseHoldAsync(
        Guid holdId,
        string releaseReason,
        string clientId,
        DateTimeOffset releasedAtUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_holds.TryGetValue(holdId, out AchComplianceHoldRecord? h)
                || !string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal))
            {
                throw new ResourceNotFoundException("The requested compliance hold was not found.");
            }

            if (h.Status != AchComplianceHoldStatus.Active)
            {
                throw new DomainConflictException("Only ACTIVE compliance holds can be released.");
            }

            AchComplianceHoldRecord updated = h with
            {
                Status = AchComplianceHoldStatus.Released,
                ReleasedAtUtc = releasedAtUtc,
                ReleasedBy = clientId,
                ReleaseReason = releaseReason,
                UpdatedAtUtc = releasedAtUtc,
                UpdatedBy = clientId
            };
            _holds[holdId] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<IReadOnlyList<AccountComplianceHoldInfo>> GetActiveHoldsAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            AccountComplianceHoldInfo[] holds = _holds.Values
                .Where(h => string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal)
                    && h.AccountTokenId == accountTokenId
                    && h.Status == AchComplianceHoldStatus.Active)
                .Select(MapHoldInfo)
                .ToArray();
            return Task.FromResult<IReadOnlyList<AccountComplianceHoldInfo>>(holds);
        }
    }

    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>> GetActiveHoldsByAccountTokensAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            HashSet<Guid> ids = accountTokenIds.ToHashSet();
            Dictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>> map = _holds.Values
                .Where(h => string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal)
                    && h.Status == AchComplianceHoldStatus.Active
                    && ids.Contains(h.AccountTokenId))
                .GroupBy(static h => h.AccountTokenId)
                .ToDictionary(
                    static g => g.Key,
                    static g => (IReadOnlyList<AccountComplianceHoldInfo>)g.Select(MapHoldInfo).ToArray());
            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<AccountComplianceHoldInfo>>>(map);
        }
    }

    public Task<AchReturnRateSnapshot> GetDebitReturnRateSnapshotAsync(
        string clientId,
        DateTimeOffset windowStartUtc,
        DateTimeOffset windowEndUtc,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            (int debitCount, long debitAmount) = _paymentRepository.GetOriginatedDebitTotals(clientId, windowStartUtc, windowEndUtc);
            AchReturnRecord[] returns = _returns.Values
                .Where(r => string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal)
                    && r.PaymentDirection == AchPaymentDirection.Debit
                    && r.MatchStatus == AchInboundMatchStatus.Matched
                    && r.CreatedAtUtc >= windowStartUtc
                    && r.CreatedAtUtc <= windowEndUtc)
                .ToArray();

            AchReturnRecord[] unauth = returns.Where(static r => r.ReturnCategory == AchReturnCategory.Unauthorized).ToArray();
            AchReturnRecord[] admin = returns.Where(static r => r.ReturnCategory == AchReturnCategory.Administrative).ToArray();

            return Task.FromResult(new AchReturnRateSnapshot(
                debitCount,
                debitAmount,
                unauth.Length,
                unauth.Sum(static r => r.AmountCents),
                admin.Length,
                admin.Sum(static r => r.AmountCents),
                returns.Length,
                returns.Sum(static r => r.AmountCents)));
        }
    }

    private IngestAchInboundFileResult BuildReplayLocked(AchInboundFileRecord file, string clientId)
    {
        AchReturnRecord[] returns = _returns.Values
            .Where(r => r.AchInboundFileId == file.Id && string.Equals(r.CreatedBy, clientId, StringComparison.Ordinal))
            .OrderBy(static r => r.CreatedAtUtc).ThenBy(static r => r.Id).ToArray();
        AchNotificationOfChangeRecord[] nocs = _nocs.Values
            .Select(static p => p.Public)
            .Where(n => n.AchInboundFileId == file.Id && string.Equals(n.CreatedBy, clientId, StringComparison.Ordinal))
            .OrderBy(static n => n.CreatedAtUtc).ThenBy(static n => n.Id).ToArray();
        AchSettlementRecord[] settlements = _settlements.Values
            .Where(s => s.AchInboundFileId == file.Id && string.Equals(s.CreatedBy, clientId, StringComparison.Ordinal))
            .OrderBy(static s => s.CreatedAtUtc).ThenBy(static s => s.Id).ToArray();

        return new IngestAchInboundFileResult(file, IsReplay: true, returns, nocs, settlements, HoldsCreatedCount: 0, SettledBatchIds: []);
    }

    private bool TryAddHoldLocked(
        Guid tokenId,
        AchComplianceHoldType holdType,
        string reasonCode,
        bool blocksDebits,
        bool blocksCredits,
        Guid? sourceReturnId,
        Guid? sourceNocId,
        DateTimeOffset utcNow,
        string clientId)
    {
        if (_holds.Values.Any(h =>
                string.Equals(h.CreatedBy, clientId, StringComparison.Ordinal)
                && h.AccountTokenId == tokenId
                && h.HoldType == holdType
                && h.Status == AchComplianceHoldStatus.Active))
        {
            return false;
        }

        Guid id = Guid.NewGuid();
        _holds[id] = new AchComplianceHoldRecord(
            id,
            tokenId,
            holdType,
            reasonCode,
            blocksDebits,
            blocksCredits,
            AchComplianceHoldStatus.Active,
            sourceReturnId,
            sourceNocId,
            null,
            null,
            null,
            utcNow,
            clientId,
            utcNow,
            clientId);
        return true;
    }

    private List<Guid> RollupSettledBatches(string clientId, HashSet<Guid> affectedBatchIds, DateTimeOffset utcNow, string actor)
    {
        List<Guid> settledBatches = [];
        foreach (Guid batchId in affectedBatchIds)
        {
            IReadOnlyList<AchPaymentRecord> payments = _paymentRepository.GetClientPaymentsByBatchId(clientId, batchId);
            if (payments.Count > 0
                && payments.Any(static p => p.Status == AchPaymentStatus.Settled)
                && payments.All(static p => p.Status is AchPaymentStatus.Settled or AchPaymentStatus.Returned)
                && _fileRepository.TryMarkBatchSettled(batchId, clientId, utcNow, actor))
            {
                settledBatches.Add(batchId);
            }
        }

        return settledBatches;
    }

    private static AccountComplianceHoldInfo MapHoldInfo(AchComplianceHoldRecord h)
    {
        string type = h.HoldType switch
        {
            AchComplianceHoldType.UnauthorizedReturn => AchInboundConstants.HoldTypeUnauthorizedReturn,
            AchComplianceHoldType.StopPayment => AchInboundConstants.HoldTypeStopPayment,
            AchComplianceHoldType.ReinitiationBlocked => AchInboundConstants.HoldTypeReinitiationBlocked,
            _ => AchInboundConstants.HoldTypeNocCorrectionRequired
        };
        return new AccountComplianceHoldInfo(h.Id, h.AccountTokenId, type, h.BlocksDebits, h.BlocksCredits, h.CreatedAtUtc);
    }
}
