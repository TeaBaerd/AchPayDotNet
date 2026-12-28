using System.Globalization;
using System.Security.Cryptography;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Calendar;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Abstractions.Validation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Files;

internal sealed partial class AchFileGenerationService : IAchFileGenerationService
{
    private readonly IAchFileRepository _fileRepository;
    private readonly IAchFileHeaderTemplateRepository _fileHeaderRepository;
    private readonly IAccountTokenRepository _accountTokenRepository;
    private readonly IPreBatchValidationService _preBatchValidationService;
    private readonly IFederalReserveBankingCalendar _bankingCalendar;
    private readonly ITraceSequenceAllocator _traceSequenceAllocator;
    private readonly NachaFileGenerator _nachaFileGenerator;
    private readonly IAchFileContentStore _fileContentStore;
    private readonly AchFileGenerationOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AchFileGenerationService> _logger;

    public AchFileGenerationService(
        IAchFileRepository fileRepository,
        IAchFileHeaderTemplateRepository fileHeaderRepository,
        IAccountTokenRepository accountTokenRepository,
        IPreBatchValidationService preBatchValidationService,
        IFederalReserveBankingCalendar bankingCalendar,
        ITraceSequenceAllocator traceSequenceAllocator,
        IAeadEncryptionService encryptionService,
        IAchFileContentStore fileContentStore,
        IOptions<AchFileGenerationOptions> options,
        TimeProvider timeProvider,
        ILogger<AchFileGenerationService> logger)
    {
        _fileRepository = fileRepository ?? throw new ArgumentNullException(nameof(fileRepository));
        _fileHeaderRepository = fileHeaderRepository ?? throw new ArgumentNullException(nameof(fileHeaderRepository));
        _accountTokenRepository = accountTokenRepository ?? throw new ArgumentNullException(nameof(accountTokenRepository));
        _preBatchValidationService = preBatchValidationService ?? throw new ArgumentNullException(nameof(preBatchValidationService));
        _bankingCalendar = bankingCalendar ?? throw new ArgumentNullException(nameof(bankingCalendar));
        _traceSequenceAllocator = traceSequenceAllocator ?? throw new ArgumentNullException(nameof(traceSequenceAllocator));
        _nachaFileGenerator = new NachaFileGenerator(encryptionService ?? throw new ArgumentNullException(nameof(encryptionService)));
        _fileContentStore = fileContentStore ?? throw new ArgumentNullException(nameof(fileContentStore));
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value;
        AchFileGenerationStartupValidator.Validate(_options);
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<GenerateAchFilesResult> GenerateAsync(
        GenerateAchFilesInput input,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (input.AchFileHeaderTemplateId == Guid.Empty)
        {
            throw new BusinessRuleViolationException(
                "Invalid file generation request.",
                [
                    new BusinessRuleViolation(
                        "achFileHeaderTemplateId",
                        "INVALID_FILE_HEADER_TEMPLATE_ID",
                        "achFileHeaderTemplateId must be a non-empty GUID when provided.")
                ]);
        }

        if (input.AchFileHeaderTemplateId.HasValue)
        {
            AchFileHeaderTemplateRecord? template = await _fileHeaderRepository
                .FindByIdAsync(input.AchFileHeaderTemplateId.Value, clientId, cancellationToken)
                .ConfigureAwait(false);
            if (template is null)
            {
                throw new ResourceNotFoundException("The requested ACH file header template was not found.");
            }
        }

        DateTimeOffset nowUtc = _timeProvider.GetUtcNow();
        AchBankingSchedule schedule = _bankingCalendar.GetSchedule(nowUtc);
        DateOnly fileCreationDateEastern = schedule.CurrentEasternDate;
        string fileCreationTimeEastern = schedule.AsOfEastern.ToString("HHmm", CultureInfo.InvariantCulture);
        TimeSpan lockTimeout = TimeSpan.FromSeconds(Math.Max(1, _options.AdvisoryLockTimeoutSeconds));

        return await _fileRepository
            .GenerateAtomicAsync(
                clientId,
                fileCreationDateEastern,
                input.EffectiveEntryDate,
                input.SameDay,
                input.AchFileHeaderTemplateId,
                lockTimeout,
                (snapshot, ct) => BuildGenerationPlanAsync(
                    snapshot,
                    clientId,
                    fileCreationDateEastern,
                    fileCreationTimeEastern,
                    nowUtc,
                    ct),
                (files, ct) => CleanupStoredFilesBestEffortAsync(files, clientId, ct),
                cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AchGeneratedFileDetailRecord> GetFileByIdAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (fileId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH generated file was not found.");
        }

        return await _fileRepository
            .FindFileByIdAsync(fileId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH generated file was not found.");
    }

    public Task<PagedResult<AchGeneratedFileRecord>> ListFilesAsync(
        string clientId,
        AchFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        if (filter.FileCreationDateFrom.HasValue
            && filter.FileCreationDateTo.HasValue
            && filter.FileCreationDateFrom.Value > filter.FileCreationDateTo.Value)
        {
            throw new BusinessRuleViolationException(
                "Invalid file filter.",
                [
                    new BusinessRuleViolation(
                        "fileCreationDateFrom",
                        "INVALID_DATE_RANGE",
                        "fileCreationDateFrom cannot be later than fileCreationDateTo.")
                ]);
        }

        return _fileRepository.ListFilesAsync(clientId, filter, pageRequest, cancellationToken);
    }

    public async Task<PagedResult<AchFileTraceMappingRecord>> ListTraceMappingsAsync(
        Guid fileId,
        string clientId,
        AchFileTraceMappingListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        if (fileId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH generated file was not found.");
        }

        List<BusinessRuleViolation> violations = [];
        if (filter.BatchNumber.HasValue && filter.BatchNumber.Value <= 0)
        {
            violations.Add(new BusinessRuleViolation(
                "batchNumber",
                "INVALID_BATCH_NUMBER",
                "batchNumber must be a positive integer."));
        }

        if (!string.IsNullOrWhiteSpace(filter.TraceNumber))
        {
            string trace = filter.TraceNumber.Trim();
            if (trace.Length != AchFileGenerationConstants.TraceNumberLength || !trace.All(char.IsAsciiDigit))
            {
                violations.Add(new BusinessRuleViolation(
                    "traceNumber",
                    "INVALID_TRACE_NUMBER",
                    "traceNumber must be exactly 15 ASCII digits."));
            }
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid trace mapping filter.", violations);
        }

        return await _fileRepository
            .ListTraceMappingsAsync(fileId, clientId, filter, pageRequest, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH generated file was not found.");
    }

    public async Task<AchBatchRecord> GetBatchByIdAsync(
        Guid batchId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (batchId == Guid.Empty)
        {
            throw new ResourceNotFoundException("The requested ACH batch was not found.");
        }

        return await _fileRepository
            .FindBatchByIdAsync(batchId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested ACH batch was not found.");
    }

    public Task<PagedResult<AchBatchRecord>> ListBatchesAsync(
        string clientId,
        AchBatchListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        List<BusinessRuleViolation> violations = [];
        if (filter.EffectiveEntryDateFrom.HasValue
            && filter.EffectiveEntryDateTo.HasValue
            && filter.EffectiveEntryDateFrom.Value > filter.EffectiveEntryDateTo.Value)
        {
            violations.Add(new BusinessRuleViolation(
                "effectiveEntryDateFrom",
                "INVALID_DATE_RANGE",
                "effectiveEntryDateFrom cannot be later than effectiveEntryDateTo."));
        }

        if (!string.IsNullOrWhiteSpace(filter.StandardEntryClassCode))
        {
            string sec = filter.StandardEntryClassCode.Trim();
            if (sec.Length != 3 || !sec.All(char.IsAsciiLetter))
            {
                violations.Add(new BusinessRuleViolation(
                    "standardEntryClassCode",
                    "INVALID_SEC_CODE",
                    "standardEntryClassCode must be exactly 3 ASCII letters."));
            }
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("Invalid batch filter.", violations);
        }

        return _fileRepository.ListBatchesAsync(clientId, filter, pageRequest, cancellationToken);
    }

    private async Task<AchFileGenerationPlan> BuildGenerationPlanAsync(
        AchFileGenerationSnapshot snapshot,
        string clientId,
        DateOnly fileCreationDateEastern,
        string fileCreationTimeEastern,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        if (snapshot.PendingPayments.Count == 0)
        {
            return new AchFileGenerationPlan([], [], [], nowUtc);
        }

        List<SkippedAchPaymentRecord> skippedPayments = [];
        List<AchPaymentValidationWarningRecord> warnings = [];

        // Partition orphan payments (missing/soft-deleted batch header template) so valid batches still proceed.
        List<AchPaymentRecord> orphanPayments = [];
        Dictionary<Guid, Dictionary<(DateOnly EffectiveEntryDate, Guid BatchHeaderTemplateId), List<AchPaymentRecord>>> groupedByFileTemplate = [];

        foreach (AchPaymentRecord payment in snapshot.PendingPayments)
        {
            if (!snapshot.ActiveBatchTemplates.TryGetValue(payment.AchBatchHeaderTemplateId, out AchBatchHeaderTemplateRecord? batchTemplate))
            {
                orphanPayments.Add(payment);
                continue;
            }

            if (!groupedByFileTemplate.TryGetValue(batchTemplate.AchFileHeaderTemplateId, out Dictionary<(DateOnly, Guid), List<AchPaymentRecord>>? batchGroups))
            {
                batchGroups = [];
                groupedByFileTemplate[batchTemplate.AchFileHeaderTemplateId] = batchGroups;
            }

            (DateOnly, Guid) batchKey = (payment.EffectiveEntryDate, batchTemplate.Id);
            if (!batchGroups.TryGetValue(batchKey, out List<AchPaymentRecord>? paymentsInBatch))
            {
                paymentsInBatch = [];
                batchGroups[batchKey] = paymentsInBatch;
            }

            paymentsInBatch.Add(payment);
        }

        if (orphanPayments.Count > 0)
        {
            foreach (IGrouping<(DateOnly EffectiveEntryDate, Guid BatchTemplateId), AchPaymentRecord> orphanGroup in orphanPayments
                .GroupBy(static p => (p.EffectiveEntryDate, p.AchBatchHeaderTemplateId))
                .OrderBy(static g => g.Key.EffectiveEntryDate)
                .ThenBy(static g => g.Key.AchBatchHeaderTemplateId))
            {
                PreBatchValidationResult orphanValidation = await _preBatchValidationService
                    .ValidateBatchGroupAsync(
                        new PreBatchValidationRequest(
                            clientId,
                            FileHeaderTemplate: null,
                            BatchHeaderTemplate: null,
                            orphanGroup.Key.EffectiveEntryDate,
                            orphanGroup.ToArray()),
                        cancellationToken)
                    .ConfigureAwait(false);

                skippedPayments.AddRange(orphanValidation.SkippedPayments);
                warnings.AddRange(orphanValidation.Warnings);
            }
        }

        List<NewAchGeneratedFilePackage> generatedPackages = [];
        List<AchGeneratedFileRecord> storedForCleanup = [];

        try
        {
            foreach (Guid fileTemplateId in groupedByFileTemplate.Keys.OrderBy(static id => id))
            {
                snapshot.ActiveFileTemplates.TryGetValue(fileTemplateId, out AchFileHeaderTemplateRecord? fileTemplate);
                Dictionary<(DateOnly EffectiveEntryDate, Guid BatchHeaderTemplateId), List<AchPaymentRecord>> batchGroups = groupedByFileTemplate[fileTemplateId];

                List<ValidatedBatchGroup> validatedBatches = [];
                foreach (KeyValuePair<(DateOnly EffectiveEntryDate, Guid BatchHeaderTemplateId), List<AchPaymentRecord>> entry in batchGroups
                    .OrderBy(static kv => kv.Key.EffectiveEntryDate)
                    .ThenBy(static kv => kv.Key.BatchHeaderTemplateId))
                {
                    AchBatchHeaderTemplateRecord batchTemplate = snapshot.ActiveBatchTemplates[entry.Key.BatchHeaderTemplateId];
                    PreBatchValidationResult validation = await _preBatchValidationService
                        .ValidateBatchGroupAsync(
                            new PreBatchValidationRequest(
                                clientId,
                                fileTemplate,
                                batchTemplate,
                                entry.Key.EffectiveEntryDate,
                                entry.Value),
                            cancellationToken)
                        .ConfigureAwait(false);

                    skippedPayments.AddRange(validation.SkippedPayments);
                    warnings.AddRange(validation.Warnings);

                    if (validation.EligiblePayments.Count > 0)
                    {
                        validatedBatches.Add(new ValidatedBatchGroup(
                            batchTemplate,
                            entry.Key.EffectiveEntryDate,
                            validation.EligiblePayments.ToList(),
                            validation.TotalDebitCents,
                            validation.TotalCreditCents,
                            validation.TotalEntryAndAddendaCount));
                    }
                }

                if (validatedBatches.Count == 0 || fileTemplate is null)
                {
                    continue;
                }

                Guid[] tokenIds = validatedBatches
                    .SelectMany(static b => b.Payments)
                    .Select(static p => p.AccountTokenId)
                    .Distinct()
                    .ToArray();

                // Batch-load encrypted account tokens once per file to avoid N+1 database queries.
                IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord> encryptedTokens = await _accountTokenRepository
                    .FindEncryptedByIdsAsync(tokenIds, clientId, cancellationToken)
                    .ConfigureAwait(false);

                List<ValidatedBatchGroup> tokenReadyBatches = [];
                foreach (ValidatedBatchGroup batch in validatedBatches)
                {
                    List<AchPaymentRecord> availablePayments = [];
                    long debitCents = 0L;
                    long creditCents = 0L;
                    int entryAddendaCount = 0;

                    foreach (AchPaymentRecord payment in batch.Payments)
                    {
                        if (!encryptedTokens.ContainsKey(payment.AccountTokenId))
                        {
                            skippedPayments.Add(new SkippedAchPaymentRecord(
                                payment.Id,
                                [
                                    new BusinessRuleViolation(
                                        "accountTokenId",
                                        "INACTIVE_ACCOUNT_TOKEN",
                                        "The referenced account token is inactive or unavailable.")
                                ]));
                            continue;
                        }

                        availablePayments.Add(payment);
                        entryAddendaCount += 1 + payment.Addenda.Count;
                        if (payment.Direction == AchPaymentDirection.Debit)
                        {
                            debitCents += payment.AmountCents;
                        }
                        else
                        {
                            creditCents += payment.AmountCents;
                        }
                    }

                    if (availablePayments.Count > 0)
                    {
                        tokenReadyBatches.Add(new ValidatedBatchGroup(
                            batch.BatchTemplate,
                            batch.EffectiveEntryDate,
                            availablePayments,
                            debitCents,
                            creditCents,
                            entryAddendaCount));
                    }
                }

                if (tokenReadyBatches.Count == 0)
                {
                    continue;
                }

                List<List<ValidatedBatchGroup>> fileChunks = SplitIntoFileChunks(tokenReadyBatches);
                HashSet<char> usedModifiers = snapshot.UsedFileIdModifiersByTemplate.TryGetValue(fileTemplateId, out IReadOnlySet<char>? existingModifiers)
                    ? [.. existingModifiers]
                    : [];

                foreach (List<ValidatedBatchGroup> chunk in fileChunks)
                {
                    char modifierChar = SelectNextModifier(usedModifiers);
                    usedModifiers.Add(modifierChar);
                    string modifier = modifierChar.ToString();

                    Guid fileId = Guid.NewGuid();
                    List<NachaBatchGenerationInput> nachaBatches = new(chunk.Count);
                    List<AchFileTraceMappingRecord> traceMappings = [];
                    List<(Guid BatchId, ValidatedBatchGroup Group, int BatchNumber)> batchMeta = new(chunk.Count);

                    int batchNumber = 1;
                    foreach (ValidatedBatchGroup batchGroup in chunk)
                    {
                        Guid batchId = Guid.NewGuid();
                        IReadOnlyList<string> traceNumbers = await AllocateTraceNumbersAsync(
                            batchGroup.BatchTemplate.OriginatingDfiIdentification,
                            batchGroup.Payments.Count,
                            cancellationToken).ConfigureAwait(false);

                        List<NachaEntryGenerationInput> entries = new(batchGroup.Payments.Count);
                        for (int i = 0; i < batchGroup.Payments.Count; i++)
                        {
                            AchPaymentRecord payment = batchGroup.Payments[i];
                            string traceNumber = traceNumbers[i];
                            entries.Add(new NachaEntryGenerationInput(payment, traceNumber));

                            traceMappings.Add(new AchFileTraceMappingRecord(
                                Guid.NewGuid(),
                                fileId,
                                batchId,
                                payment.Id,
                                traceNumber,
                                batchNumber,
                                EntrySequenceNumber: i + 1,
                                payment.TransactionCode,
                                payment.Direction,
                                payment.AmountCents,
                                payment.EffectiveEntryDate,
                                payment.Addenda.Count,
                                nowUtc,
                                clientId));
                        }

                        nachaBatches.Add(new NachaBatchGenerationInput(
                            batchId,
                            batchNumber,
                            batchGroup.BatchTemplate,
                            batchGroup.EffectiveEntryDate,
                            entries));

                        batchMeta.Add((batchId, batchGroup, batchNumber));
                        batchNumber++;
                    }

                    NachaGeneratedFileOutput generatedOutput = await _nachaFileGenerator
                        .GenerateAsync(
                            new NachaFileGenerationRequest(
                                fileTemplate,
                                fileCreationDateEastern,
                                fileCreationTimeEastern,
                                modifier,
                                nachaBatches,
                                encryptedTokens),
                            cancellationToken)
                        .ConfigureAwait(false);

                    StoredAchFileContentMetadata storedMetadata;
                    try
                    {
                        storedMetadata = await _fileContentStore
                            .StoreAsync(fileId, generatedOutput.ContentBytes, clientId, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(generatedOutput.ContentBytes);
                    }

                    string fileName = $"ACH_{fileCreationDateEastern:yyyyMMdd}_{fileCreationTimeEastern}_{modifier}_{fileId:N}.ach";
                    AchGeneratedFileRecord fileRecord = new(
                        fileId,
                        fileTemplate.Id,
                        fileName,
                        fileTemplate.ImmediateDestination,
                        fileTemplate.ImmediateOrigin,
                        fileTemplate.ImmediateDestinationName,
                        fileTemplate.ImmediateOriginName,
                        fileTemplate.ReferenceCode,
                        fileCreationDateEastern,
                        fileCreationTimeEastern,
                        modifier,
                        generatedOutput.BatchCount,
                        generatedOutput.BlockCount,
                        generatedOutput.EntryAddendaCount,
                        generatedOutput.EntryHash,
                        generatedOutput.TotalDebitCents,
                        generatedOutput.TotalCreditCents,
                        generatedOutput.TotalLineCount,
                        AchFileStatus.Generated,
                        storedMetadata.StorageProvider,
                        storedMetadata.StorageReference,
                        storedMetadata.EncryptionKeyVersion,
                        storedMetadata.ContentSha256,
                        storedMetadata.PlaintextByteLength,
                        nowUtc,
                        nowUtc,
                        clientId,
                        nowUtc,
                        clientId);

                    storedForCleanup.Add(fileRecord);

                    Dictionary<Guid, NachaBatchControlSummary> summaryByBatchId = generatedOutput.BatchSummaries
                        .ToDictionary(static s => s.BatchId);

                    List<AchBatchRecord> batchRecords = new(batchMeta.Count);
                    foreach ((Guid batchId, ValidatedBatchGroup group, int number) in batchMeta)
                    {
                        NachaBatchControlSummary summary = summaryByBatchId[batchId];
                        AchBatchHeaderTemplateRecord tpl = group.BatchTemplate;

                        batchRecords.Add(new AchBatchRecord(
                            batchId,
                            fileId,
                            tpl.Id,
                            number,
                            tpl.ServiceClassCode,
                            tpl.CompanyName,
                            tpl.CompanyDiscretionaryData,
                            tpl.CompanyIdentification,
                            tpl.StandardEntryClassCode,
                            tpl.CompanyEntryDescription,
                            tpl.CompanyDescriptiveDate,
                            group.EffectiveEntryDate,
                            tpl.OriginatingDfiIdentification,
                            summary.PaymentCount,
                            summary.EntryAddendaCount,
                            summary.EntryHash,
                            summary.TotalDebitCents,
                            summary.TotalCreditCents,
                            AchBatchStatus.FileGenerated,
                            nowUtc,
                            clientId,
                            nowUtc,
                            clientId));
                    }

                    List<AchOutboxEventDraft> outboxEvents = new(1 + traceMappings.Count)
                    {
                        new AchOutboxEventDraft(
                            Guid.NewGuid(),
                            clientId,
                            AchOutboxEventTypes.AchFileGenerated,
                            AchOutboxAggregateTypes.AchGeneratedFile,
                            fileId,
                            $"ach-file-generated:{fileId:D}",
                            AchFileOutboxPayloadSerializer.SerializeAchFileGenerated(fileRecord),
                            nowUtc,
                            clientId)
                    };

                    foreach (AchFileTraceMappingRecord mapping in traceMappings)
                    {
                        outboxEvents.Add(new AchOutboxEventDraft(
                            Guid.NewGuid(),
                            clientId,
                            AchOutboxEventTypes.PaymentFileGenerated,
                            AchOutboxAggregateTypes.AchPayment,
                            mapping.AchPaymentId,
                            $"payment-file-generated:{mapping.AchPaymentId:D}",
                            AchFileOutboxPayloadSerializer.SerializePaymentFileGenerated(
                                mapping.AchPaymentId,
                                clientId,
                                fileId,
                                mapping.AchBatchId,
                                mapping.TraceNumber,
                                nowUtc),
                            nowUtc,
                            clientId));
                    }

                    generatedPackages.Add(new NewAchGeneratedFilePackage(
                        fileRecord,
                        batchRecords,
                        traceMappings,
                        outboxEvents));
                }
            }

            return new AchFileGenerationPlan(generatedPackages, skippedPayments, warnings, nowUtc);
        }
        catch
        {
            if (storedForCleanup.Count > 0)
            {
                await CleanupStoredFilesBestEffortAsync(storedForCleanup, clientId, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    private async Task<IReadOnlyList<string>> AllocateTraceNumbersAsync(
        string odfiIdentification,
        int count,
        CancellationToken cancellationToken)
    {
        if (count <= AchFileGenerationConstants.TraceSequenceChunkSize)
        {
            return await _traceSequenceAllocator
                .NextTraceNumberRangeAsync(odfiIdentification, count, cancellationToken)
                .ConfigureAwait(false);
        }

        List<string> results = new(count);
        int remaining = count;
        while (remaining > 0)
        {
            int chunkSize = Math.Min(remaining, AchFileGenerationConstants.TraceSequenceChunkSize);
            IReadOnlyList<string> chunk = await _traceSequenceAllocator
                .NextTraceNumberRangeAsync(odfiIdentification, chunkSize, cancellationToken)
                .ConfigureAwait(false);
            results.AddRange(chunk);
            remaining -= chunkSize;
        }

        return results;
    }

    private static List<List<ValidatedBatchGroup>> SplitIntoFileChunks(List<ValidatedBatchGroup> batches)
    {
        List<List<ValidatedBatchGroup>> chunks = [];
        List<ValidatedBatchGroup> current = [];

        int currentUnpaddedLines = 2; // File Header (1) + File Control (9)
        int currentEntryAddendaCount = 0;
        long currentDebitCents = 0L;
        long currentCreditCents = 0L;

        foreach (ValidatedBatchGroup batch in batches)
        {
            int batchLines = 2 + batch.EntryAddendaCount;
            int projectedUnpaddedLines = currentUnpaddedLines + batchLines;
            int projectedBlocks = (projectedUnpaddedLines + AchFileGenerationConstants.NachaBlockingFactor - 1)
                / AchFileGenerationConstants.NachaBlockingFactor;

            bool exceedsLimit = current.Count > 0
                && (current.Count >= AchFileGenerationConstants.MaxBatchCountPerFile
                    || projectedBlocks > AchFileGenerationConstants.MaxBlockCountPerFile
                    || currentEntryAddendaCount > AchFileGenerationConstants.MaxFileEntryAddendaCount - batch.EntryAddendaCount
                    || currentDebitCents > AchFileGenerationConstants.MaxFileControlTotalCents - batch.TotalDebitCents
                    || currentCreditCents > AchFileGenerationConstants.MaxFileControlTotalCents - batch.TotalCreditCents);

            if (exceedsLimit)
            {
                chunks.Add(current);
                current = [];
                currentUnpaddedLines = 2;
                currentEntryAddendaCount = 0;
                currentDebitCents = 0L;
                currentCreditCents = 0L;
            }

            current.Add(batch);
            currentUnpaddedLines += batchLines;
            currentEntryAddendaCount += batch.EntryAddendaCount;
            currentDebitCents += batch.TotalDebitCents;
            currentCreditCents += batch.TotalCreditCents;
        }

        if (current.Count > 0)
        {
            chunks.Add(current);
        }

        return chunks;
    }

    private static char SelectNextModifier(HashSet<char> usedModifiers)
    {
        foreach (char candidate in AchFileGenerationConstants.FileIdModifiers)
        {
            if (!usedModifiers.Contains(candidate))
            {
                return candidate;
            }
        }

        throw new DomainConflictException(
            "All 36 daily File ID modifiers (A-Z, 0-9) have been exhausted for this file header template.");
    }

    private async Task CleanupStoredFilesBestEffortAsync(
        IReadOnlyList<AchGeneratedFileRecord> storedFiles,
        string clientId,
        CancellationToken cancellationToken)
    {
        foreach (AchGeneratedFileRecord file in storedFiles)
        {
#pragma warning disable CA1031
            try
            {
                await _fileContentStore
                    .DeleteAsync(file.Id, file.StorageReference, clientId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogRollbackCleanupFailed(_logger, file.Id, ex.GetType().Name);
            }
#pragma warning restore CA1031
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Best-effort cleanup of encrypted ACH file content failed during rollback (fileId={FileId}, exceptionType={ExceptionType}).")]
    private static partial void LogRollbackCleanupFailed(ILogger logger, Guid fileId, string exceptionType);

    private sealed record ValidatedBatchGroup(
        AchBatchHeaderTemplateRecord BatchTemplate,
        DateOnly EffectiveEntryDate,
        List<AchPaymentRecord> Payments,
        long TotalDebitCents,
        long TotalCreditCents,
        int EntryAddendaCount);
}
