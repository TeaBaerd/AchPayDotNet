using System.Collections.Concurrent;
using AchPay.Abstractions.Pagination;
using AchPay.Abstractions.Templates;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAchBatchHeaderTemplateRepository : IAchBatchHeaderTemplateRepository
{
    private readonly ConcurrentDictionary<Guid, StoredRecord> _records = new();
    private readonly IKeysetCursorCodec _cursorCodec;

    public InMemoryAchBatchHeaderTemplateRepository(IKeysetCursorCodec cursorCodec)
    {
        _cursorCodec = cursorCodec;
    }

    public Task CreateAsync(AchBatchHeaderTemplateRecord record, CancellationToken cancellationToken = default)
    {
        _records[record.Id] = new StoredRecord(record, false);
        return Task.CompletedTask;
    }

    public Task<AchBatchHeaderTemplateRecord?> FindByIdAsync(Guid templateId, string clientId, CancellationToken cancellationToken = default)
    {
        if (!_records.TryGetValue(templateId, out StoredRecord? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return Task.FromResult<AchBatchHeaderTemplateRecord?>(null);
        }

        return Task.FromResult<AchBatchHeaderTemplateRecord?>(stored.Record);
    }

    public Task<bool> HasActiveForFileHeaderTemplateAsync(Guid fileHeaderTemplateId, string clientId, CancellationToken cancellationToken = default)
    {
        bool any = _records.Values.Any(s =>
            !s.IsRemoved
            && s.Record.AchFileHeaderTemplateId == fileHeaderTemplateId
            && string.Equals(s.Record.CreatedBy, clientId, StringComparison.Ordinal));
        return Task.FromResult(any);
    }

    public Task<PagedResult<AchBatchHeaderTemplateRecord>> ListAsync(
        string clientId,
        Guid? fileHeaderTemplateId,
        PageRequest pageRequest,
        CancellationToken cancellationToken = default)
    {
        IEnumerable<AchBatchHeaderTemplateRecord> query = _records.Values
            .Where(s => !s.IsRemoved
                && string.Equals(s.Record.CreatedBy, clientId, StringComparison.Ordinal)
                && (!fileHeaderTemplateId.HasValue || s.Record.AchFileHeaderTemplateId == fileHeaderTemplateId.Value))
            .Select(s => s.Record);

        return Task.FromResult(InMemoryAchFileHeaderTemplateRepository.Paginate(
            query,
            pageRequest,
            _cursorCodec,
            static r => new KeysetCursor(r.CreatedAtUtc, r.Id)));
    }

    public Task<bool> TrySoftDeleteAsync(Guid templateId, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
    {
        if (!_records.TryGetValue(templateId, out StoredRecord? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return Task.FromResult(false);
        }

        _records[templateId] = stored with { IsRemoved = true };
        return Task.FromResult(true);
    }

    internal IReadOnlySet<Guid> GetActiveIdsForFileHeaderTemplate(Guid fileHeaderTemplateId, string clientId)
    {
        return _records.Values
            .Where(s => !s.IsRemoved
                && s.Record.AchFileHeaderTemplateId == fileHeaderTemplateId
                && string.Equals(s.Record.CreatedBy, clientId, StringComparison.Ordinal))
            .Select(s => s.Record.Id)
            .ToHashSet();
    }

    internal IReadOnlyDictionary<Guid, AchBatchHeaderTemplateRecord> GetActiveByIdsForClient(
        IReadOnlyCollection<Guid> templateIds,
        string clientId)
    {
        Dictionary<Guid, AchBatchHeaderTemplateRecord> map = [];
        foreach (Guid id in templateIds.Distinct())
        {
            if (_records.TryGetValue(id, out StoredRecord? stored)
                && !stored.IsRemoved
                && string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                map[id] = stored.Record;
            }
        }

        return map;
    }

    private sealed record StoredRecord(AchBatchHeaderTemplateRecord Record, bool IsRemoved);
}
