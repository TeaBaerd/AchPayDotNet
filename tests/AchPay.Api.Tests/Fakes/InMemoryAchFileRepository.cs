using System.Collections.Concurrent;
using AchPay.Abstractions.Files;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Payments;
using AchPay.Abstractions.Templates;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAchFileRepository : IAchFileRepository
{
    private readonly Lock _sync = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _clientLocks = new(StringComparer.Ordinal);
    private readonly Dictionary<Guid, (AchGeneratedFileRecord Record, bool IsRemoved)> _files = [];
    private readonly Dictionary<Guid, AchBatchRecord> _batches = [];
    private readonly List<AchFileTraceMappingRecord> _traceMappings = [];

    private readonly InMemoryAchPaymentRepository _paymentRepository;
    private readonly InMemoryAchBatchHeaderTemplateRepository _batchTemplateRepository;
    private readonly InMemoryAchFileHeaderTemplateRepository _fileTemplateRepository;
    private readonly IKeysetCursorCodec _cursorCodec;

    public InMemoryAchFileRepository(
        InMemoryAchPaymentRepository paymentRepository,
        InMemoryAchBatchHeaderTemplateRepository batchTemplateRepository,
        InMemoryAchFileHeaderTemplateRepository fileTemplateRepository,
        IKeysetCursorCodec cursorCodec)
    {
        _paymentRepository = paymentRepository;
        _batchTemplateRepository = batchTemplateRepository;
        _fileTemplateRepository = fileTemplateRepository;
        _cursorCodec = cursorCodec;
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
        SemaphoreSlim gate = _clientLocks.GetOrAdd(clientId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            IReadOnlySet<Guid>? allowedBatchIds = achFileHeaderTemplateIdFilter.HasValue
                ? _batchTemplateRepository.GetActiveIdsForFileHeaderTemplate(achFileHeaderTemplateIdFilter.Value, clientId)
                : null;

            IReadOnlyList<AchPaymentRecord> pending = allowedBatchIds is { Count: 0 }
                ? []
                : _paymentRepository.GetPendingUnbatchedPayments(clientId, effectiveEntryDateFilter, sameDayFilter, allowedBatchIds);

            IReadOnlyDictionary<Guid, AchBatchHeaderTemplateRecord> batchTemplates = _batchTemplateRepository
                .GetActiveByIdsForClient(pending.Select(static p => p.AchBatchHeaderTemplateId).ToArray(), clientId);

            Guid[] fileTemplateIds = batchTemplates.Values.Select(static b => b.AchFileHeaderTemplateId).Distinct().ToArray();
            IReadOnlyDictionary<Guid, AchFileHeaderTemplateRecord> fileTemplates = _fileTemplateRepository
                .GetActiveByIdsForClient(fileTemplateIds, clientId);

            Dictionary<Guid, IReadOnlySet<char>> usedModifiers = [];
            lock (_sync)
            {
                foreach ((AchGeneratedFileRecord file, _) in _files.Values)
                {
                    if (fileTemplateIds.Contains(file.AchFileHeaderTemplateId) && file.FileCreationDate == fileCreationDateEastern)
                    {
                        if (!usedModifiers.TryGetValue(file.AchFileHeaderTemplateId, out IReadOnlySet<char>? existing))
                        {
                            usedModifiers[file.AchFileHeaderTemplateId] = new HashSet<char> { file.FileIdModifier[0] };
                        }
                        else
                        {
                            ((HashSet<char>)existing).Add(file.FileIdModifier[0]);
                        }
                    }
                }
            }

            AchFileGenerationSnapshot snapshot = new(pending, batchTemplates, fileTemplates, usedModifiers);
            AchFileGenerationPlan plan = await planBuilder(snapshot, cancellationToken).ConfigureAwait(false);

            if (plan.Files.Count == 0)
            {
                return new GenerateAchFilesResult([], plan.SkippedPayments, plan.Warnings, 0, plan.SkippedPayments.Count, plan.GeneratedAtUtc);
            }

            AchGeneratedFileRecord[] storedFiles = plan.Files.Select(static f => f.File).ToArray();
            try
            {
                AchFileTraceMappingRecord[] allMappings = plan.Files.SelectMany(static f => f.TraceMappings).ToArray();
                var allOutbox = plan.Files.SelectMany(static f => f.OutboxEvents).ToArray();
                _paymentRepository.ApplyFileGeneration(clientId, allMappings, allOutbox, plan.GeneratedAtUtc);

                List<AchGeneratedFileDetailRecord> details = new(plan.Files.Count);
                lock (_sync)
                {
                    foreach (NewAchGeneratedFilePackage pkg in plan.Files)
                    {
                        _files[pkg.File.Id] = (pkg.File, false);
                        foreach (AchBatchRecord batch in pkg.Batches)
                        {
                            _batches[batch.Id] = batch;
                        }

                        _traceMappings.AddRange(pkg.TraceMappings);
                        details.Add(new AchGeneratedFileDetailRecord(pkg.File, pkg.Batches));
                    }
                }

                return new GenerateAchFilesResult(
                    details,
                    plan.SkippedPayments,
                    plan.Warnings,
                    allMappings.Length,
                    plan.SkippedPayments.Count,
                    plan.GeneratedAtUtc);
            }
            catch
            {
                await onRollbackCleanupAsync(storedFiles, CancellationToken.None).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<AchGeneratedFileDetailRecord?> FindFileByIdAsync(Guid fileId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_files.TryGetValue(fileId, out var entry)
                || entry.IsRemoved
                || !string.Equals(entry.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchGeneratedFileDetailRecord?>(null);
            }

            AchBatchRecord[] batches = _batches.Values
                .Where(b => b.AchGeneratedFileId == fileId && string.Equals(b.CreatedBy, clientId, StringComparison.Ordinal))
                .OrderBy(b => b.BatchNumber)
                .ToArray();

            return Task.FromResult<AchGeneratedFileDetailRecord?>(new AchGeneratedFileDetailRecord(entry.Record, batches));
        }
    }

    public Task<PagedResult<AchGeneratedFileRecord>> ListFilesAsync(
        string clientId,
        AchFileListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchGeneratedFileRecord> query = _files.Values
                .Where(e => !e.IsRemoved && string.Equals(e.Record.CreatedBy, clientId, StringComparison.Ordinal))
                .Select(static e => e.Record);

            if (filter.Status.HasValue)
            {
                query = query.Where(f => f.Status == filter.Status.Value);
            }

            if (filter.AchFileHeaderTemplateId.HasValue)
            {
                query = query.Where(f => f.AchFileHeaderTemplateId == filter.AchFileHeaderTemplateId.Value);
            }

            if (filter.FileCreationDateFrom.HasValue)
            {
                query = query.Where(f => f.FileCreationDate >= filter.FileCreationDateFrom.Value);
            }

            if (filter.FileCreationDateTo.HasValue)
            {
                query = query.Where(f => f.FileCreationDate <= filter.FileCreationDateTo.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static f => new KeysetCursor(f.CreatedAtUtc, f.Id)));
        }
    }

    public Task<PagedResult<AchFileTraceMappingRecord>?> ListTraceMappingsAsync(
        Guid fileId,
        string clientId,
        AchFileTraceMappingListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_files.TryGetValue(fileId, out var entry)
                || entry.IsRemoved
                || !string.Equals(entry.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<PagedResult<AchFileTraceMappingRecord>?>(null);
            }

            IEnumerable<AchFileTraceMappingRecord> query = _traceMappings
                .Where(m => m.AchGeneratedFileId == fileId && string.Equals(m.CreatedBy, clientId, StringComparison.Ordinal));

            if (filter.AchBatchId.HasValue)
            {
                query = query.Where(m => m.AchBatchId == filter.AchBatchId.Value);
            }

            if (filter.BatchNumber.HasValue)
            {
                query = query.Where(m => m.BatchNumber == filter.BatchNumber.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.TraceNumber))
            {
                query = query.Where(m => string.Equals(m.TraceNumber, filter.TraceNumber.Trim(), StringComparison.Ordinal));
            }

            return Task.FromResult<PagedResult<AchFileTraceMappingRecord>?>(
                InMemoryAchFileHeaderTemplateRepository.Paginate(
                    query,
                    pageRequest,
                    _cursorCodec,
                    static m => new KeysetCursor(m.CreatedAtUtc, m.Id)));
        }
    }

    public Task<AchBatchRecord?> FindBatchByIdAsync(Guid batchId, string clientId, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            if (!_batches.TryGetValue(batchId, out AchBatchRecord? batch)
                || !string.Equals(batch.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AchBatchRecord?>(null);
            }

            return Task.FromResult<AchBatchRecord?>(batch);
        }
    }

    public Task<PagedResult<AchBatchRecord>> ListBatchesAsync(
        string clientId,
        AchBatchListFilter filter,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            IEnumerable<AchBatchRecord> query = _batches.Values
                .Where(b => string.Equals(b.CreatedBy, clientId, StringComparison.Ordinal));

            if (filter.AchGeneratedFileId.HasValue)
            {
                query = query.Where(b => b.AchGeneratedFileId == filter.AchGeneratedFileId.Value);
            }

            if (filter.AchBatchHeaderTemplateId.HasValue)
            {
                query = query.Where(b => b.AchBatchHeaderTemplateId == filter.AchBatchHeaderTemplateId.Value);
            }

            if (filter.Status.HasValue)
            {
                query = query.Where(b => b.Status == filter.Status.Value);
            }

            if (!string.IsNullOrWhiteSpace(filter.StandardEntryClassCode))
            {
                string sec = filter.StandardEntryClassCode.Trim().ToUpperInvariant();
                query = query.Where(b => string.Equals(b.StandardEntryClassCode, sec, StringComparison.Ordinal));
            }

            if (filter.EffectiveEntryDateFrom.HasValue)
            {
                query = query.Where(b => b.EffectiveEntryDate >= filter.EffectiveEntryDateFrom.Value);
            }

            if (filter.EffectiveEntryDateTo.HasValue)
            {
                query = query.Where(b => b.EffectiveEntryDate <= filter.EffectiveEntryDateTo.Value);
            }

            return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
                query,
                pageRequest,
                _cursorCodec,
                static b => new KeysetCursor(b.CreatedAtUtc, b.Id)));
        }
    }

    internal AchGeneratedFileRecord? GetFileForTransmission(Guid fileId, string? requiredClientId)
    {
        lock (_sync)
        {
            if (!_files.TryGetValue(fileId, out var entry) || entry.IsRemoved)
            {
                return null;
            }

            if (requiredClientId is not null && !string.Equals(entry.Record.CreatedBy, requiredClientId, StringComparison.Ordinal))
            {
                return null;
            }

            return entry.Record;
        }
    }

    internal IReadOnlyList<Guid> ListGeneratedFileIds(
        string? clientIdFilter,
        Guid? fileHeaderTemplateIdFilter,
        DateOnly? maxEffectiveEntryDateInclusive)
    {
        lock (_sync)
        {
            IEnumerable<AchGeneratedFileRecord> query = _files.Values
                .Where(static e => !e.IsRemoved && e.Record.Status == AchFileStatus.Generated)
                .Select(static e => e.Record);

            if (!string.IsNullOrWhiteSpace(clientIdFilter))
            {
                query = query.Where(f => string.Equals(f.CreatedBy, clientIdFilter, StringComparison.Ordinal));
            }

            if (fileHeaderTemplateIdFilter.HasValue)
            {
                query = query.Where(f => f.AchFileHeaderTemplateId == fileHeaderTemplateIdFilter.Value);
            }

            if (maxEffectiveEntryDateInclusive.HasValue)
            {
                DateOnly maxDate = maxEffectiveEntryDateInclusive.Value;
                query = query.Where(f => _batches.Values.Any(b => b.AchGeneratedFileId == f.Id && b.EffectiveEntryDate <= maxDate));
            }

            return query.OrderBy(static f => f.CreatedAtUtc).ThenBy(static f => f.Id).Select(static f => f.Id).ToArray();
        }
    }

    internal void UpdateFileStatus(Guid fileId, AchFileStatus status, DateTimeOffset updatedAtUtc, string actor)
    {
        lock (_sync)
        {
            if (_files.TryGetValue(fileId, out var entry))
            {
                _files[fileId] = (entry.Record with { Status = status, UpdatedAtUtc = updatedAtUtc, UpdatedBy = actor }, entry.IsRemoved);
            }
        }
    }

    internal void CascadeBatchesStatus(Guid fileId, AchBatchStatus targetStatus, DateTimeOffset updatedAtUtc, string actor)
    {
        lock (_sync)
        {
            foreach (Guid batchId in _batches.Keys.ToArray())
            {
                AchBatchRecord batch = _batches[batchId];
                if (batch.AchGeneratedFileId != fileId)
                {
                    continue;
                }

                bool transition = targetStatus == AchBatchStatus.Transmitted
                    ? batch.Status == AchBatchStatus.FileGenerated
                    : batch.Status is AchBatchStatus.FileGenerated or AchBatchStatus.Transmitted;
                if (transition)
                {
                    _batches[batchId] = batch with { Status = targetStatus, UpdatedAtUtc = updatedAtUtc, UpdatedBy = actor };
                }
            }
        }
    }

    internal AchBatchRecord? GetBatchForClient(Guid batchId, string clientId)
    {
        lock (_sync)
        {
            return _batches.TryGetValue(batchId, out AchBatchRecord? batch)
                && string.Equals(batch.CreatedBy, clientId, StringComparison.Ordinal)
                ? batch
                : null;
        }
    }

    internal bool TryMarkBatchSettled(Guid batchId, string clientId, DateTimeOffset updatedAtUtc, string actor)
    {
        lock (_sync)
        {
            if (!_batches.TryGetValue(batchId, out AchBatchRecord? batch)
                || !string.Equals(batch.CreatedBy, clientId, StringComparison.Ordinal)
                || batch.Status != AchBatchStatus.Transmitted)
            {
                return false;
            }

            _batches[batchId] = batch with { Status = AchBatchStatus.Settled, UpdatedAtUtc = updatedAtUtc, UpdatedBy = actor };
            return true;
        }
    }

    internal AchFileTraceMappingRecord? FindTraceMapping(string clientId, string traceNumber)
    {
        lock (_sync)
        {
            return _traceMappings.SingleOrDefault(m =>
                string.Equals(m.CreatedBy, clientId, StringComparison.Ordinal)
                && string.Equals(m.TraceNumber, traceNumber, StringComparison.Ordinal));
        }
    }
}
