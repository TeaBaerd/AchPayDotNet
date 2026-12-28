using System.Collections.Concurrent;
using AchPay.Abstractions.AccountTokens;

namespace AchPay.Api.Tests.Fakes;

internal sealed class InMemoryAccountTokenRepository : IAccountTokenRepository
{
    private readonly ConcurrentDictionary<Guid, StoredToken> _tokens = new();

    public Task CreateBulkAsync(
        IReadOnlyList<NewAccountTokenRecord> tokens,
        CancellationToken cancellationToken = default)
    {
        foreach (NewAccountTokenRecord token in tokens)
        {
            _tokens[token.Id] = new StoredToken(token, false);
        }

        return Task.CompletedTask;
    }

    public Task<AccountTokenSummary?> FindSummaryAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        if (!_tokens.TryGetValue(accountTokenId, out StoredToken? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return Task.FromResult<AccountTokenSummary?>(null);
        }

        NewAccountTokenRecord r = stored.Record;
        return Task.FromResult<AccountTokenSummary?>(new AccountTokenSummary(
            r.Id,
            r.AccountNumberLastFour,
            r.RoutingNumber,
            r.AccountType,
            r.AccountHolderName,
            r.CreatedAtUtc));
    }

    public Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        Dictionary<Guid, AccountTokenSummary> map = [];
        foreach (Guid id in accountTokenIds.Distinct())
        {
            if (_tokens.TryGetValue(id, out StoredToken? stored)
                && !stored.IsRemoved
                && string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                NewAccountTokenRecord r = stored.Record;
                map[id] = new AccountTokenSummary(
                    r.Id,
                    r.AccountNumberLastFour,
                    r.RoutingNumber,
                    r.AccountType,
                    r.AccountHolderName,
                    r.CreatedAtUtc);
            }
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenSummary>>(map);
    }

    public Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        if (!_tokens.TryGetValue(accountTokenId, out StoredToken? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return Task.FromResult<AccountTokenEncryptedRecord?>(null);
        }

        NewAccountTokenRecord r = stored.Record;
        return Task.FromResult<AccountTokenEncryptedRecord?>(new AccountTokenEncryptedRecord(
            r.Id,
            r.AccountNumberEncrypted,
            r.EncryptionKeyVersion,
            r.AccountNumberLastFour,
            r.RoutingNumber,
            r.AccountType,
            r.AccountHolderName,
            r.CreatedAtUtc,
            r.CreatedBy));
    }

    public Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(
        IReadOnlyCollection<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        Dictionary<Guid, AccountTokenEncryptedRecord> map = [];
        foreach (Guid id in accountTokenIds.Distinct())
        {
            if (_tokens.TryGetValue(id, out StoredToken? stored)
                && !stored.IsRemoved
                && string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                NewAccountTokenRecord r = stored.Record;
                map[id] = new AccountTokenEncryptedRecord(
                    r.Id,
                    r.AccountNumberEncrypted,
                    r.EncryptionKeyVersion,
                    r.AccountNumberLastFour,
                    r.RoutingNumber,
                    r.AccountType,
                    r.AccountHolderName,
                    r.CreatedAtUtc,
                    r.CreatedBy);
            }
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>>(map);
    }

    public Task<bool> TrySoftDeleteBulkAsync(
        IReadOnlyList<Guid> accountTokenIds,
        string clientId,
        DateTimeOffset removedAtUtc,
        CancellationToken cancellationToken = default)
    {
        Guid[] distinct = accountTokenIds.Distinct().ToArray();
        if (distinct.Length == 0)
        {
            return Task.FromResult(false);
        }

        foreach (Guid id in distinct)
        {
            if (!_tokens.TryGetValue(id, out StoredToken? stored)
                || stored.IsRemoved
                || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }
        }

        foreach (Guid id in distinct)
        {
            if (_tokens.TryGetValue(id, out StoredToken? stored))
            {
                _tokens[id] = stored with { IsRemoved = true };
            }
        }

        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(
        string activeKeyVersion,
        int batchSize,
        CancellationToken cancellationToken = default)
    {
        AccountTokenEncryptedRecord[] stale = _tokens.Values
            .Where(s => !s.IsRemoved && !string.Equals(s.Record.EncryptionKeyVersion, activeKeyVersion, StringComparison.Ordinal))
            .OrderBy(s => s.Record.Id)
            .Take(batchSize)
            .Select(s => new AccountTokenEncryptedRecord(
                s.Record.Id,
                s.Record.AccountNumberEncrypted,
                s.Record.EncryptionKeyVersion,
                s.Record.AccountNumberLastFour,
                s.Record.RoutingNumber,
                s.Record.AccountType,
                s.Record.AccountHolderName,
                s.Record.CreatedAtUtc,
                s.Record.CreatedBy))
            .ToArray();

        return Task.FromResult<IReadOnlyList<AccountTokenEncryptedRecord>>(stale);
    }

    public Task<bool> TryUpdateEncryptedPayloadAsync(
        Guid accountTokenId,
        string expectedKeyVersion,
        string newAccountNumberEncrypted,
        string newEncryptionKeyVersion,
        string updatedBy,
        DateTimeOffset updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (!_tokens.TryGetValue(accountTokenId, out StoredToken? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.EncryptionKeyVersion, expectedKeyVersion, StringComparison.Ordinal))
        {
            return Task.FromResult(false);
        }

        _tokens[accountTokenId] = stored with
        {
            Record = stored.Record with
            {
                AccountNumberEncrypted = newAccountNumberEncrypted,
                EncryptionKeyVersion = newEncryptionKeyVersion
            }
        };

        return Task.FromResult(true);
    }

    internal bool TryApplyNocCorrection(
        Guid accountTokenId,
        string clientId,
        string? newAccountNumberEncrypted,
        string? newEncryptionKeyVersion,
        string? newAccountNumberLastFour,
        string? newRoutingNumber,
        AccountType? newAccountType,
        string? newAccountHolderName)
    {
        if (!_tokens.TryGetValue(accountTokenId, out StoredToken? stored)
            || stored.IsRemoved
            || !string.Equals(stored.Record.CreatedBy, clientId, StringComparison.Ordinal))
        {
            return false;
        }

        NewAccountTokenRecord updated = stored.Record with
        {
            AccountNumberEncrypted = newAccountNumberEncrypted ?? stored.Record.AccountNumberEncrypted,
            EncryptionKeyVersion = newEncryptionKeyVersion ?? stored.Record.EncryptionKeyVersion,
            AccountNumberLastFour = newAccountNumberLastFour ?? stored.Record.AccountNumberLastFour,
            RoutingNumber = newRoutingNumber ?? stored.Record.RoutingNumber,
            AccountType = newAccountType ?? stored.Record.AccountType,
            AccountHolderName = newAccountHolderName ?? stored.Record.AccountHolderName
        };

        _tokens[accountTokenId] = stored with { Record = updated };
        return true;
    }

    private sealed record StoredToken(NewAccountTokenRecord Record, bool IsRemoved);
}
