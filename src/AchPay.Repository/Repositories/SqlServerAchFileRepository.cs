using AchPay.Abstractions.Exceptions;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Outbox;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Persistence;
using AchPay.Abstractions.Templates;
using AchPay.Repository.Entities;
using AchPay.Repository.Pagination;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AchPay.Repository.Repositories;

internal sealed class SqlServerAchFileRepository : IAchFileRepository
{
    private readonly AchPayDbContext _dbContext;
    private readonly IKeysetCursorCodec _cursorCodec;
    private readonly IAdvisoryLockProvider _advisoryLockProvider;

    public SqlServerAchFileRepository(
        AchPayDbContext dbContext,
        IKeysetCursorCodec cursorCodec,
        IAdvisoryLockProvider advisoryLockProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _cursorCodec = cursorCodec ?? throw new ArgumentNullException(nameof(cursorCodec));
        _advisoryLockProvider = advisoryLockProvider ?? throw new ArgumentNullException(nameof(advisoryLockProvider));
    }

    public async Task<GenerateAchFilesResult> GenerateAtomicAsync(
        string clientId,
        DateOnly fileCreationDateEastern,
        DateOnly? effectiveEntryDateFilter,
        bool? sameDayFilter,
        Guid? achFileHeaderTemplateIdFilter,
        TimeSpan advisoryLockTimeout,
        Func<AchFileGenerationSnapshot, CancellationToken, Task<AchFileGenerationPlan>> planBuilder,
        Func<IReadOnlyList<AchGeneratedFileRecord>, CancellationToken, Task> onRollbackCleanupAsync,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(planBuilder);
        ArgumentNullException.ThrowIfNull(onRollbackCleanupAsync);

        string lockResource = $"{AchFileGenerationConstants.FileGenAdvisoryLockPrefix}{clientId}";

        IExecutionStrategy executionStrategy = _dbContext.Database.CreateExecutionStrategy();
        return await executionStrategy.ExecuteAsync(async () =>
        {
            await using IDbContextTransaction transaction = await _dbContext.Database
                .BeginTransactionAsync(cancellationToken)
                .ConfigureAwait(false);

            AchGeneratedFileRecord[] storedFiles = [];
            try
            {
                await _advisoryLockProvider
                    .AcquireTransactionLockAsync(lockResource, advisoryLockTimeout, cancellationToken)
                    .ConfigureAwait(false);

                AchFileGenerationSnapshot snapshot = await LoadSnapshotAsync(
                    clientId,
                    fileCreationDateEastern,
                    effectiveEntryDateFilter,
                    sameDayFilter,
                    achFileHeaderTemplateIdFilter,
                    cancellationToken).ConfigureAwait(false);

                AchFileGenerationPlan plan = await planBuilder(snapshot, cancellationToken).ConfigureAwait(false);
                storedFiles = plan.Files.Select(static f => f.File).ToArray();

                if (plan.Files.Count == 0)
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    return new GenerateAchFilesResult(
                        [],
                        plan.SkippedPayments,
                        plan.Warnings,
                        0,
                        plan.SkippedPayments.Count,
                        plan.GeneratedAtUtc);
                }

                Dictionary<Guid, AchFileTraceMappingRecord> mappingByPaymentId = [];
                foreach (NewAchGeneratedFilePackage package in plan.Files)
                {
                    foreach (AchFileTraceMappingRecord mapping in package.TraceMappings)
                    {
                        if (!mappingByPaymentId.TryAdd(mapping.AchPaymentId, mapping))
                        {
                            throw new InvalidOperationException("A payment cannot appear in more than one trace mapping in a generation run.");
                        }
                    }
                }

                Guid[] includedPaymentIds = mappingByPaymentId.Keys.ToArray();
                List<AchPaymentEntity> trackedPayments = await _dbContext.Payments
                    .AsTracking()
                    .Where(p => p.CreatedBy == clientId && includedPaymentIds.Contains(p.Id))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (trackedPayments.Count != includedPaymentIds.Length
                    || trackedPayments.Any(static p =>
                        !string.Equals(p.Status, AchPaymentStatusValues.Pending, StringComparison.Ordinal)
                        || p.AchBatchId is not null
                        || p.AchGeneratedFileId is not null
                        || p.TraceNumber is not null))
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    await onRollbackCleanupAsync(storedFiles, CancellationToken.None).ConfigureAwait(false);
                    storedFiles = [];
                    throw new DomainConflictException("One or more payments changed state concurrently during ACH file generation.");
                }

                List<AchGeneratedFileEntity> fileEntities = new(plan.Files.Count);
                List<AchBatchEntity> batchEntities = [];
                List<AchFileTraceMappingEntity> mappingEntities = [];
                List<AchOutboxEventEntity> outboxEntities = [];
                List<AchGeneratedFileDetailRecord> detailResults = new(plan.Files.Count);

                foreach (NewAchGeneratedFilePackage package in plan.Files)
                {
                    fileEntities.Add(AchGeneratedFileEntity.Create(package.File));

                    foreach (AchBatchRecord batch in package.Batches)
                    {
                        batchEntities.Add(AchBatchEntity.Create(batch));
                    }

                    foreach (AchFileTraceMappingRecord mapping in package.TraceMappings)
                    {
                        mappingEntities.Add(AchFileTraceMappingEntity.Create(mapping));
                    }

                    foreach (AchOutboxEventDraft outboxEvent in package.OutboxEvents)
                    {
                        outboxEntities.Add(AchOutboxEventEntity.Create(
                            outboxEvent.Id,
                            outboxEvent.ClientId,
                            outboxEvent.EventType,
                            outboxEvent.AggregateType,
                            outboxEvent.AggregateId,
                            outboxEvent.IdempotencyKey,
                            outboxEvent.PayloadJson,
                            outboxEvent.CreatedAtUtc,
                            outboxEvent.CreatedBy));
                    }

                    detailResults.Add(new AchGeneratedFileDetailRecord(package.File, package.Batches));
                }

                await _dbContext.GeneratedFiles.AddRangeAsync(fileEntities, cancellationToken).ConfigureAwait(false);
                await _dbContext.Batches.AddRangeAsync(batchEntities, cancellationToken).ConfigureAwait(false);
                await _dbContext.FileTraceMappings.AddRangeAsync(mappingEntities, cancellationToken).ConfigureAwait(false);

                List<AchPaymentStateHistoryEntity> historyEntities = new(trackedPayments.Count * 2);
                foreach (AchPaymentEntity payment in trackedPayments)
                {
                    AchFileTraceMappingRecord mapping = mappingByPaymentId[payment.Id];
                    (int batchedSeq, int fileGeneratedSeq) = payment.MarkBatchedAndFileGenerated(
                        mapping.AchBatchId,
                        mapping.AchGeneratedFileId,
                        mapping.TraceNumber,
                        plan.GeneratedAtUtc,
                        clientId);

                    historyEntities.Add(AchPaymentStateHistoryEntity.Create(
                        Guid.NewGuid(),
                        payment.Id,
                        batchedSeq,
                        AchPaymentStatusValues.Pending,
                        AchPaymentStatusValues.Batched,
                        "Included in ACH batch.",
                        plan.GeneratedAtUtc,
                        clientId,
                        clientId));

                    historyEntities.Add(AchPaymentStateHistoryEntity.Create(
                        Guid.NewGuid(),
                        payment.Id,
                        fileGeneratedSeq,
                        AchPaymentStatusValues.Batched,
                        AchPaymentStatusValues.FileGenerated,
                        "Generated NACHA file.",
                        plan.GeneratedAtUtc,
                        clientId,
                        clientId));
                }

                await _dbContext.PaymentStateHistory.AddRangeAsync(historyEntities, cancellationToken).ConfigureAwait(false);
                await _dbContext.OutboxEvents.AddRangeAsync(outboxEntities, cancellationToken).ConfigureAwait(false);

                try
                {
                    await _dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();

                    return new GenerateAchFilesResult(
                        detailResults,
                        plan.SkippedPayments,
                        plan.Warnings,
                        includedPaymentIds.Length,
                        plan.SkippedPayments.Count,
                        plan.GeneratedAtUtc);
                }
                catch (DbUpdateConcurrencyException)
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    await onRollbackCleanupAsync(storedFiles, CancellationToken.None).ConfigureAwait(false);
                    storedFiles = [];
                    throw new DomainConflictException("A concurrent modification occurred while generating ACH files.");
                }
                catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
                {
                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                    _dbContext.ChangeTracker.Clear();
                    await onRollbackCleanupAsync(storedFiles, CancellationToken.None).ConfigureAwait(false);
                    storedFiles = [];
                    throw new DomainConflictException("A unique constraint conflict occurred while generating ACH files.");
                }
            }
            catch
            {
                _dbContext.ChangeTracker.Clear();
                if (storedFiles.Length > 0)
                {
                    await TryRollbackQuietlyAsync(transaction, CancellationToken.None).ConfigureAwait(false);
                    await onRollbackCleanupAsync(storedFiles, CancellationToken.None).ConfigureAwait(false);
                    storedFiles = [];
                }

                throw;
            }
        }).ConfigureAwait(false);
    }

    public async Task<AchGeneratedFileDetailRecord?> FindFileByIdAsync(
        Guid fileId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchGeneratedFileEntity? fileEntity = await _dbContext.GeneratedFiles
            .AsNoTracking()
            .SingleOrDefaultAsync(f => f.Id == fileId && f.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        if (fileEntity is null)
        {
            return null;
        }

        List<AchBatchEntity> batchEntities = await _dbContext.Batches
            .AsNoTracking()
            .Where(b => b.AchGeneratedFileId == fileId && b.CreatedBy == clientId)
            .OrderBy(b => b.BatchNumber)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        AchBatchRecord[] batches = batchEntities.Select(MapBatch).ToArray();
        return new AchGeneratedFileDetailRecord(MapFile(fileEntity), batches);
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

        IQueryable<AchGeneratedFileEntity> query = _dbContext.GeneratedFiles
            .AsNoTracking()
            .Where(f => f.CreatedBy == clientId);

        if (filter.Status.HasValue)
        {
            string statusValue = AchFileStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(f => f.Status == statusValue);
        }

        if (filter.AchFileHeaderTemplateId.HasValue)
        {
            Guid templateId = filter.AchFileHeaderTemplateId.Value;
            query = query.Where(f => f.AchFileHeaderTemplateId == templateId);
        }

        if (filter.FileCreationDateFrom.HasValue)
        {
            DateOnly from = filter.FileCreationDateFrom.Value;
            query = query.Where(f => f.FileCreationDate >= from);
        }

        if (filter.FileCreationDateTo.HasValue)
        {
            DateOnly to = filter.FileCreationDateTo.Value;
            query = query.Where(f => f.FileCreationDate <= to);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            f => new AchGeneratedFileRecord(
                f.Id,
                f.AchFileHeaderTemplateId,
                f.FileName,
                f.ImmediateDestination,
                f.ImmediateOrigin,
                f.ImmediateDestinationName,
                f.ImmediateOriginName,
                f.ReferenceCode,
                f.FileCreationDate,
                f.FileCreationTime,
                f.FileIdModifier,
                f.BatchCount,
                f.BlockCount,
                f.EntryAddendaCount,
                f.EntryHash,
                f.TotalDebitCents,
                f.TotalCreditCents,
                f.TotalLineCount,
                AchFileStatusValues.FromStorageValue(f.Status),
                f.StorageProvider,
                f.StorageReference,
                f.EncryptionKeyVersion,
                f.ContentSha256,
                f.ContentByteLength,
                f.GeneratedAt,
                f.CreatedAt,
                f.CreatedBy,
                f.UpdatedAt,
                f.UpdatedBy),
            static item => new KeysetCursor(item.CreatedAtUtc, item.Id),
            cancellationToken);
    }

    public async Task<PagedResult<AchFileTraceMappingRecord>?> ListTraceMappingsAsync(
        Guid fileId,
        string clientId,
        AchFileTraceMappingListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(pageRequest);

        bool fileExists = await _dbContext.GeneratedFiles
            .AsNoTracking()
            .AnyAsync(f => f.Id == fileId && f.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        if (!fileExists)
        {
            return null;
        }

        IQueryable<AchFileTraceMappingEntity> query = _dbContext.FileTraceMappings
            .AsNoTracking()
            .Where(m => m.AchGeneratedFileId == fileId && m.CreatedBy == clientId);

        if (filter.AchBatchId.HasValue)
        {
            Guid batchId = filter.AchBatchId.Value;
            query = query.Where(m => m.AchBatchId == batchId);
        }

        if (filter.BatchNumber.HasValue)
        {
            int batchNumber = filter.BatchNumber.Value;
            query = query.Where(m => m.BatchNumber == batchNumber);
        }

        if (!string.IsNullOrWhiteSpace(filter.TraceNumber))
        {
            string traceNumber = filter.TraceNumber.Trim();
            query = query.Where(m => m.TraceNumber == traceNumber);
        }

        return await query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            m => new AchFileTraceMappingRecord(
                m.Id,
                m.AchGeneratedFileId,
                m.AchBatchId,
                m.AchPaymentId,
                m.TraceNumber,
                m.BatchNumber,
                m.EntrySequenceNumber,
                m.TransactionCode,
                AchPaymentDirectionValues.FromStorageValue(m.Direction),
                m.AmountCents,
                m.EffectiveEntryDate,
                m.AddendaCount,
                m.CreatedAt,
                m.CreatedBy),
            static item => new KeysetCursor(item.CreatedAtUtc, item.Id),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<AchBatchRecord?> FindBatchByIdAsync(
        Guid batchId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        AchBatchEntity? entity = await _dbContext.Batches
            .AsNoTracking()
            .SingleOrDefaultAsync(b => b.Id == batchId && b.CreatedBy == clientId, cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : MapBatch(entity);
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

        IQueryable<AchBatchEntity> query = _dbContext.Batches
            .AsNoTracking()
            .Where(b => b.CreatedBy == clientId);

        if (filter.AchGeneratedFileId.HasValue)
        {
            Guid fileId = filter.AchGeneratedFileId.Value;
            query = query.Where(b => b.AchGeneratedFileId == fileId);
        }

        if (filter.AchBatchHeaderTemplateId.HasValue)
        {
            Guid batchTemplateId = filter.AchBatchHeaderTemplateId.Value;
            query = query.Where(b => b.AchBatchHeaderTemplateId == batchTemplateId);
        }

        if (filter.Status.HasValue)
        {
            string statusValue = AchBatchStatusValues.ToStorageValue(filter.Status.Value);
            query = query.Where(b => b.Status == statusValue);
        }

        if (!string.IsNullOrWhiteSpace(filter.StandardEntryClassCode))
        {
            string sec = filter.StandardEntryClassCode.Trim().ToUpperInvariant();
            query = query.Where(b => b.StandardEntryClassCode == sec);
        }

        if (filter.EffectiveEntryDateFrom.HasValue)
        {
            DateOnly from = filter.EffectiveEntryDateFrom.Value;
            query = query.Where(b => b.EffectiveEntryDate >= from);
        }

        if (filter.EffectiveEntryDateTo.HasValue)
        {
            DateOnly to = filter.EffectiveEntryDateTo.Value;
            query = query.Where(b => b.EffectiveEntryDate <= to);
        }

        return query.ToPagedResultAsync(
            pageRequest,
            _cursorCodec,
            b => new AchBatchRecord(
                b.Id,
                b.AchGeneratedFileId,
                b.AchBatchHeaderTemplateId,
                b.BatchNumber,
                b.ServiceClassCode,
                b.CompanyName,
                b.CompanyDiscretionaryData,
                b.CompanyIdentification,
                b.StandardEntryClassCode,
                b.CompanyEntryDescription,
                b.CompanyDescriptiveDate,
                b.EffectiveEntryDate,
                b.OriginatingDfiIdentification,
                b.PaymentCount,
                b.EntryAddendaCount,
                b.EntryHash,
                b.TotalDebitCents,
                b.TotalCreditCents,
                AchBatchStatusValues.FromStorageValue(b.Status),
                b.CreatedAt,
                b.CreatedBy,
                b.UpdatedAt,
                b.UpdatedBy),
            static item => new KeysetCursor(item.CreatedAtUtc, item.Id),
            cancellationToken);
    }

    private async Task<AchFileGenerationSnapshot> LoadSnapshotAsync(
        string clientId,
        DateOnly fileCreationDateEastern,
        DateOnly? effectiveEntryDateFilter,
        bool? sameDayFilter,
        Guid? achFileHeaderTemplateIdFilter,
        CancellationToken cancellationToken)
    {
        IQueryable<AchPaymentEntity> paymentQuery = _dbContext.Payments
            .AsNoTracking()
            .Where(p => p.CreatedBy == clientId
                && p.Status == AchPaymentStatusValues.Pending
                && p.AchBatchId == null);

        if (effectiveEntryDateFilter.HasValue)
        {
            DateOnly effDate = effectiveEntryDateFilter.Value;
            paymentQuery = paymentQuery.Where(p => p.EffectiveEntryDate == effDate);
        }

        if (sameDayFilter.HasValue)
        {
            bool sameDay = sameDayFilter.Value;
            paymentQuery = paymentQuery.Where(p => p.SameDay == sameDay);
        }

        if (achFileHeaderTemplateIdFilter.HasValue)
        {
            Guid fileTemplateId = achFileHeaderTemplateIdFilter.Value;
            Guid[] matchingBatchTemplateIds = await _dbContext.BatchHeaderTemplates
                .AsNoTracking()
                .Where(b => b.CreatedBy == clientId && b.AchFileHeaderTemplateId == fileTemplateId)
                .Select(b => b.Id)
                .ToArrayAsync(cancellationToken)
                .ConfigureAwait(false);

            if (matchingBatchTemplateIds.Length == 0)
            {
                return new AchFileGenerationSnapshot(
                    [],
                    new Dictionary<Guid, AchBatchHeaderTemplateRecord>(),
                    new Dictionary<Guid, AchFileHeaderTemplateRecord>(),
                    new Dictionary<Guid, IReadOnlySet<char>>());
            }

            paymentQuery = paymentQuery.Where(p => matchingBatchTemplateIds.Contains(p.AchBatchHeaderTemplateId));
        }

        List<AchPaymentEntity> paymentEntities = await paymentQuery
            .OrderBy(p => p.CreatedAt)
            .ThenBy(p => p.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (paymentEntities.Count == 0)
        {
            return new AchFileGenerationSnapshot(
                [],
                new Dictionary<Guid, AchBatchHeaderTemplateRecord>(),
                new Dictionary<Guid, AchFileHeaderTemplateRecord>(),
                new Dictionary<Guid, IReadOnlySet<char>>());
        }

        Guid[] paymentIdsWithAddenda = paymentEntities
            .Where(static p => p.AddendaCount > 0)
            .Select(static p => p.Id)
            .ToArray();

        Dictionary<Guid, List<AchPaymentAddendaRecord>> addendaByPayment = [];
        if (paymentIdsWithAddenda.Length > 0)
        {
            List<AchPaymentAddendaEntity> addendaRows = await _dbContext.PaymentAddenda
                .AsNoTracking()
                .Where(a => paymentIdsWithAddenda.Contains(a.AchPaymentId))
                .OrderBy(a => a.AchPaymentId)
                .ThenBy(a => a.SequenceNumber)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (AchPaymentAddendaEntity row in addendaRows)
            {
                if (!addendaByPayment.TryGetValue(row.AchPaymentId, out List<AchPaymentAddendaRecord>? list))
                {
                    list = [];
                    addendaByPayment[row.AchPaymentId] = list;
                }

                list.Add(new AchPaymentAddendaRecord(
                    row.Id,
                    row.SequenceNumber,
                    row.AddendaTypeCode,
                    row.PaymentRelatedInformation));
            }
        }

        AchPaymentRecord[] paymentRecords = paymentEntities
            .Select(p =>
            {
                IReadOnlyList<AchPaymentAddendaRecord> addenda = addendaByPayment.TryGetValue(p.Id, out List<AchPaymentAddendaRecord>? list)
                    ? list
                    : [];
                return new AchPaymentRecord(
                    p.Id,
                    p.IdempotencyKey,
                    p.RequestHash,
                    p.AchBatchHeaderTemplateId,
                    p.AccountTokenId,
                    AchPaymentDirectionValues.FromStorageValue(p.Direction),
                    AchEntryTypeValues.FromStorageValue(p.EntryType),
                    p.TransactionCode,
                    p.AmountCents,
                    p.SameDay,
                    p.EffectiveEntryDate,
                    p.IndividualIdentificationNumber,
                    p.IndividualName,
                    p.DiscretionaryData,
                    p.AddendaCount,
                    AchPaymentStatusValues.FromStorageValue(p.Status),
                    p.StateSequence,
                    p.CanceledAt,
                    p.CancellationReason,
                    p.CreatedAt,
                    p.CreatedBy,
                    p.UpdatedAt,
                    p.UpdatedBy,
                    addenda,
                    p.DuplicateFlag,
                    p.DuplicateOfPaymentId,
                    p.AchBatchId,
                    p.AchGeneratedFileId,
                    p.TraceNumber);
            })
            .ToArray();

        Guid[] batchTemplateIds = paymentEntities
            .Select(static p => p.AchBatchHeaderTemplateId)
            .Distinct()
            .ToArray();

        List<AchBatchHeaderTemplateEntity> batchTemplateEntities = await _dbContext.BatchHeaderTemplates
            .AsNoTracking()
            .Where(b => b.CreatedBy == clientId && batchTemplateIds.Contains(b.Id))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, AchBatchHeaderTemplateRecord> activeBatchTemplates = new(batchTemplateEntities.Count);
        foreach (AchBatchHeaderTemplateEntity entity in batchTemplateEntities)
        {
            activeBatchTemplates[entity.Id] = new AchBatchHeaderTemplateRecord(
                entity.Id,
                entity.AchFileHeaderTemplateId,
                entity.ServiceClassCode,
                entity.CompanyName,
                entity.CompanyDiscretionaryData,
                entity.CompanyIdentification,
                entity.StandardEntryClassCode,
                entity.CompanyEntryDescription,
                entity.CompanyDescriptiveDate,
                entity.OriginatingDfiIdentification,
                entity.CreatedAt,
                entity.CreatedBy);
        }

        Guid[] fileTemplateIds = batchTemplateEntities
            .Select(static b => b.AchFileHeaderTemplateId)
            .Distinct()
            .ToArray();

        Dictionary<Guid, AchFileHeaderTemplateRecord> activeFileTemplates = [];
        Dictionary<Guid, IReadOnlySet<char>> usedModifiersByTemplate = [];

        if (fileTemplateIds.Length > 0)
        {
            List<AchFileHeaderTemplateEntity> fileTemplateEntities = await _dbContext.FileHeaderTemplates
                .AsNoTracking()
                .Where(f => f.CreatedBy == clientId && fileTemplateIds.Contains(f.Id))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            foreach (AchFileHeaderTemplateEntity entity in fileTemplateEntities)
            {
                activeFileTemplates[entity.Id] = new AchFileHeaderTemplateRecord(
                    entity.Id,
                    entity.ImmediateDestination,
                    entity.ImmediateOrigin,
                    entity.ImmediateDestinationName,
                    entity.ImmediateOriginName,
                    entity.ReferenceCode,
                    entity.CreatedAt,
                    entity.CreatedBy);
            }

            // Retain soft-deleted daily FileIdModifier values so modifiers are never reused on the same Eastern date.
            var usedModifierRows = await _dbContext.GeneratedFiles
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(f => fileTemplateIds.Contains(f.AchFileHeaderTemplateId) && f.FileCreationDate == fileCreationDateEastern)
                .Select(f => new { f.AchFileHeaderTemplateId, f.FileIdModifier })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            Dictionary<Guid, HashSet<char>> mutableModifiers = [];
            foreach (var row in usedModifierRows)
            {
                if (!mutableModifiers.TryGetValue(row.AchFileHeaderTemplateId, out HashSet<char>? set))
                {
                    set = [];
                    mutableModifiers[row.AchFileHeaderTemplateId] = set;
                }

                if (!string.IsNullOrEmpty(row.FileIdModifier))
                {
                    set.Add(row.FileIdModifier[0]);
                }
            }

            foreach (KeyValuePair<Guid, HashSet<char>> pair in mutableModifiers)
            {
                usedModifiersByTemplate[pair.Key] = pair.Value;
            }
        }

        return new AchFileGenerationSnapshot(
            paymentRecords,
            activeBatchTemplates,
            activeFileTemplates,
            usedModifiersByTemplate);
    }

    private static async Task TryRollbackQuietlyAsync(
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Transaction was already rolled back or completed.
        }
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        return exception.InnerException is SqlException { Number: 2601 or 2627 };
    }

    private static AchGeneratedFileRecord MapFile(AchGeneratedFileEntity entity)
    {
        return new AchGeneratedFileRecord(
            entity.Id,
            entity.AchFileHeaderTemplateId,
            entity.FileName,
            entity.ImmediateDestination,
            entity.ImmediateOrigin,
            entity.ImmediateDestinationName,
            entity.ImmediateOriginName,
            entity.ReferenceCode,
            entity.FileCreationDate,
            entity.FileCreationTime,
            entity.FileIdModifier,
            entity.BatchCount,
            entity.BlockCount,
            entity.EntryAddendaCount,
            entity.EntryHash,
            entity.TotalDebitCents,
            entity.TotalCreditCents,
            entity.TotalLineCount,
            AchFileStatusValues.FromStorageValue(entity.Status),
            entity.StorageProvider,
            entity.StorageReference,
            entity.EncryptionKeyVersion,
            entity.ContentSha256,
            entity.ContentByteLength,
            entity.GeneratedAt,
            entity.CreatedAt,
            entity.CreatedBy,
            entity.UpdatedAt,
            entity.UpdatedBy);
    }

    private static AchBatchRecord MapBatch(AchBatchEntity entity)
    {
        return new AchBatchRecord(
            entity.Id,
            entity.AchGeneratedFileId,
            entity.AchBatchHeaderTemplateId,
            entity.BatchNumber,
            entity.ServiceClassCode,
            entity.CompanyName,
            entity.CompanyDiscretionaryData,
            entity.CompanyIdentification,
            entity.StandardEntryClassCode,
            entity.CompanyEntryDescription,
            entity.CompanyDescriptiveDate,
            entity.EffectiveEntryDate,
            entity.OriginatingDfiIdentification,
            entity.PaymentCount,
            entity.EntryAddendaCount,
            entity.EntryHash,
            entity.TotalDebitCents,
            entity.TotalCreditCents,
            AchBatchStatusValues.FromStorageValue(entity.Status),
            entity.CreatedAt,
            entity.CreatedBy,
            entity.UpdatedAt,
            entity.UpdatedBy);
    }
}
