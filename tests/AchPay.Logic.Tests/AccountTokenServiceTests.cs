using System.Security.Cryptography;
using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Logic.AccountTokens;
using AchPay.Logic.Cryptography;
using Microsoft.Extensions.Options;

namespace AchPay.Logic.Tests;

public sealed class AccountTokenServiceTests
{
    private const string ValidRouting = "021000021"; // Chase ABA, Mod-10 valid

    private static (AccountTokenService Service, InMemoryAccountTokenRepository Repository, AesGcmAeadEncryptionService Crypto)
        CreateSut(string activeKeyVersion = "v1", string? extraKeys = null, DateTimeOffset? nowUtc = null)
    {
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keys = extraKeys is null ? $"v1:{keyV1}" : $"v1:{keyV1},{extraKeys}";

        IOptions<AeadEncryptionOptions> options = Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = activeKeyVersion,
            Keys = keys
        });

        EnvironmentKeyRingProvider keyRing = new(options);
        AesGcmAeadEncryptionService crypto = new(keyRing);
        InMemoryAccountTokenRepository repository = new();
        FixedTimeProvider clock = new(nowUtc ?? new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero));
        AccountTokenService service = new(repository, crypto, clock);

        return (service, repository, crypto);
    }

    [Fact]
    public async Task CreateBulk_EncryptsWithDomainSeparatedAad_AndReturnsOnlyGuids()
    {
        (AccountTokenService service, InMemoryAccountTokenRepository repo, AesGcmAeadEncryptionService crypto) = CreateSut();

        IReadOnlyList<Guid> ids = await service.CreateBulkAsync(
            [
                new CreateAccountTokenInput("0012345-6789", ValidRouting, "CHECKING", "Alice Example"),
                new CreateAccountTokenInput("99", ValidRouting, "savings", "Bob Example")
            ],
            "client-alpha");

        Assert.Equal(2, ids.Count);
        Assert.NotEqual(ids[0], ids[1]);
        Assert.Equal(2, repo.Records.Count);

        NewAccountTokenRecord first = repo.Records[ids[0]];
        Assert.Equal("6789", first.AccountNumberLastFour);
        Assert.Equal(AccountType.Checking, first.AccountType);
        Assert.Equal("client-alpha", first.CreatedBy);
        Assert.Equal("v1", first.EncryptionKeyVersion);
        Assert.DoesNotContain("0012345-6789", first.AccountNumberEncrypted, StringComparison.Ordinal);

        string decrypted = await crypto.DecryptStringAsync(
            new EncryptedPayload(first.AccountNumberEncrypted, first.EncryptionKeyVersion),
            new AeadContext(AeadDomains.AchAccountToken, ids[0].ToString("D")));
        Assert.Equal("0012345-6789", decrypted);

        // Wrong entity ID must fail authentication (domain-separated AAD).
        await Assert.ThrowsAsync<AeadEncryptionException>(() =>
            crypto.DecryptStringAsync(
                new EncryptedPayload(first.AccountNumberEncrypted, first.EncryptionKeyVersion),
                new AeadContext(AeadDomains.AchAccountToken, ids[1].ToString("D"))));

        // Short account numbers <= 4 chars preserve full string as last-four field.
        NewAccountTokenRecord second = repo.Records[ids[1]];
        Assert.Equal("99", second.AccountNumberLastFour);
        Assert.Equal(AccountType.Savings, second.AccountType);
    }

    [Theory]
    [InlineData("", ValidRouting, "CHECKING", "Alice", "INVALID_ACCOUNT_NUMBER")]
    [InlineData("123456789012345678", ValidRouting, "CHECKING", "Alice", "INVALID_ACCOUNT_NUMBER")]
    [InlineData("---", ValidRouting, "CHECKING", "Alice", "INVALID_ACCOUNT_NUMBER")]
    [InlineData("1234 5678", ValidRouting, "CHECKING", "Alice", "INVALID_ACCOUNT_NUMBER")]
    [InlineData("123456789", "000000000", "CHECKING", "Alice", "INVALID_ROUTING_NUMBER")]
    [InlineData("123456789", "021000022", "CHECKING", "Alice", "INVALID_ROUTING_NUMBER")]
    [InlineData("123456789", "02100002", "CHECKING", "Alice", "INVALID_ROUTING_NUMBER")]
    [InlineData("123456789", "02100002A", "CHECKING", "Alice", "INVALID_ROUTING_NUMBER")]
    [InlineData("123456789", ValidRouting, "MONEY_MARKET", "Alice", "INVALID_ACCOUNT_TYPE")]
    [InlineData("123456789", ValidRouting, "CHECKING", "", "INVALID_ACCOUNT_HOLDER_NAME")]
    [InlineData("123456789", ValidRouting, "CHECKING", "12345678901234567890123", "INVALID_ACCOUNT_HOLDER_NAME")]
    public async Task CreateBulk_RejectsInvalidFields_WithoutLeakingValues(
        string accountNumber,
        string routingNumber,
        string accountType,
        string holderName,
        string expectedCode)
    {
        (AccountTokenService service, InMemoryAccountTokenRepository repo, _) = CreateSut();

        BusinessRuleViolationException ex = await Assert.ThrowsAsync<BusinessRuleViolationException>(() =>
            service.CreateBulkAsync(
                [new CreateAccountTokenInput(accountNumber, routingNumber, accountType, holderName)],
                "client-alpha"));

        Assert.Contains(ex.Violations, v => v.Code == expectedCode);
        Assert.Empty(repo.Records);
        if (!string.IsNullOrEmpty(accountNumber))
        {
            Assert.All(ex.Violations, v => Assert.DoesNotContain(accountNumber, v.Message, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task SearchAsync_UsesProjectedSummary_NeverCallsFindEncrypted()
    {
        (AccountTokenService service, InMemoryAccountTokenRepository repo, _) = CreateSut();

        IReadOnlyList<Guid> ids = await service.CreateBulkAsync(
            [new CreateAccountTokenInput("000987654321", ValidRouting, "CHECKING", "Jane Doe")],
            "client-alpha");

        repo.ResetCallCounts();
        AccountTokenSummary summary = await service.SearchAsync(ids[0], "client-alpha");

        Assert.Equal(1, repo.FindSummaryCalls);
        Assert.Equal(0, repo.FindEncryptedCalls);
        Assert.Equal("4321", summary.AccountNumberLastFour);
        Assert.Equal(ValidRouting, summary.RoutingNumber);
        Assert.Equal(AccountType.Checking, summary.AccountType);
        Assert.Equal("Jane Doe", summary.AccountHolderName);
    }

    [Fact]
    public async Task SearchAndResolveDecrypted_EnforceClientOwnershipAndSoftDelete()
    {
        (AccountTokenService service, _, _) = CreateSut();

        IReadOnlyList<Guid> ids = await service.CreateBulkAsync(
            [new CreateAccountTokenInput("111222333444", ValidRouting, "SAVINGS", "Owner User")],
            "client-alpha");

        DecryptedAccountToken decrypted = await service.ResolveDecryptedAsync(ids[0], "client-alpha");
        Assert.Equal("111222333444", decrypted.AccountNumber);

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.SearchAsync(ids[0], "client-beta"));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.ResolveDecryptedAsync(ids[0], "client-beta"));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.SoftDeleteBulkAsync(ids, "client-beta"));

        await service.SoftDeleteBulkAsync(ids, "client-alpha");

        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.SearchAsync(ids[0], "client-alpha"));
        await Assert.ThrowsAsync<ResourceNotFoundException>(() => service.ResolveDecryptedAsync(ids[0], "client-alpha"));
    }

    [Fact]
    public async Task ReEncryptStaleTokensAsync_RotatesFromV1ToV2()
    {
        string keyV1 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string keyV2 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

        IOptions<AeadEncryptionOptions> v1Options = Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = "v1",
            Keys = $"v1:{keyV1}"
        });
        IOptions<AeadEncryptionOptions> v2Options = Options.Create(new AeadEncryptionOptions
        {
            ActiveKeyVersion = "v2",
            Keys = $"v1:{keyV1},v2:{keyV2}"
        });

        InMemoryAccountTokenRepository sharedRepo = new();
        FixedTimeProvider clock = new(new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.Zero));
        AccountTokenService creator = new(sharedRepo, new AesGcmAeadEncryptionService(new EnvironmentKeyRingProvider(v1Options)), clock);
        AccountTokenService rotator = new(sharedRepo, new AesGcmAeadEncryptionService(new EnvironmentKeyRingProvider(v2Options)), clock);

        IReadOnlyList<Guid> createdIds = await creator.CreateBulkAsync(
            [new CreateAccountTokenInput("555666777888", ValidRouting, "CHECKING", "Rotation Test")],
            "client-alpha");

        Assert.Equal("v1", sharedRepo.Records[createdIds[0]].EncryptionKeyVersion);

        AccountTokenReEncryptionResult result = await rotator.ReEncryptStaleTokensAsync(10, "key-rotation-job");
        Assert.Equal("v2", result.TargetKeyVersion);
        Assert.Equal(1, result.ProcessedCount);
        Assert.Equal(1, result.ReEncryptedCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.Equal("v2", sharedRepo.Records[createdIds[0]].EncryptionKeyVersion);

        DecryptedAccountToken decrypted = await rotator.ResolveDecryptedAsync(createdIds[0], "client-alpha");
        Assert.Equal("555666777888", decrypted.AccountNumber);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class InMemoryAccountTokenRepository : IAccountTokenRepository
    {
        public Dictionary<Guid, NewAccountTokenRecord> Records { get; } = [];
        public HashSet<Guid> DeletedIds { get; } = [];
        public int FindSummaryCalls { get; private set; }
        public int FindEncryptedCalls { get; private set; }

        public void ResetCallCounts()
        {
            FindSummaryCalls = 0;
            FindEncryptedCalls = 0;
        }

        public Task CreateBulkAsync(IReadOnlyList<NewAccountTokenRecord> tokens, CancellationToken cancellationToken = default)
        {
            foreach (NewAccountTokenRecord token in tokens)
            {
                Records[token.Id] = token;
            }

            return Task.CompletedTask;
        }

        public Task<AccountTokenSummary?> FindSummaryAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
        {
            FindSummaryCalls++;
            if (DeletedIds.Contains(accountTokenId)
                || !Records.TryGetValue(accountTokenId, out NewAccountTokenRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AccountTokenSummary?>(null);
            }

            return Task.FromResult<AccountTokenSummary?>(new AccountTokenSummary(
                rec.Id,
                rec.AccountNumberLastFour,
                rec.RoutingNumber,
                rec.AccountType,
                rec.AccountHolderName,
                rec.CreatedAtUtc));
        }

        public Task<IReadOnlyDictionary<Guid, AccountTokenSummary>> FindSummariesByIdsAsync(
            IReadOnlyCollection<Guid> accountTokenIds,
            string clientId,
            CancellationToken cancellationToken = default)
        {
            Dictionary<Guid, AccountTokenSummary> map = [];
            foreach (Guid id in accountTokenIds.Distinct())
            {
                if (!DeletedIds.Contains(id)
                    && Records.TryGetValue(id, out NewAccountTokenRecord? rec)
                    && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
                {
                    map[id] = new AccountTokenSummary(
                        rec.Id,
                        rec.AccountNumberLastFour,
                        rec.RoutingNumber,
                        rec.AccountType,
                        rec.AccountHolderName,
                        rec.CreatedAtUtc);
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenSummary>>(map);
        }

        public Task<AccountTokenEncryptedRecord?> FindEncryptedAsync(Guid accountTokenId, string clientId, CancellationToken cancellationToken = default)
        {
            FindEncryptedCalls++;
            if (DeletedIds.Contains(accountTokenId)
                || !Records.TryGetValue(accountTokenId, out NewAccountTokenRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
            {
                return Task.FromResult<AccountTokenEncryptedRecord?>(null);
            }

            return Task.FromResult<AccountTokenEncryptedRecord?>(new AccountTokenEncryptedRecord(
                rec.Id,
                rec.AccountNumberEncrypted,
                rec.EncryptionKeyVersion,
                rec.AccountNumberLastFour,
                rec.RoutingNumber,
                rec.AccountType,
                rec.AccountHolderName,
                rec.CreatedAtUtc,
                rec.CreatedBy));
        }

        public Task<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>> FindEncryptedByIdsAsync(
            IReadOnlyCollection<Guid> accountTokenIds,
            string clientId,
            CancellationToken cancellationToken = default)
        {
            Dictionary<Guid, AccountTokenEncryptedRecord> map = [];
            foreach (Guid id in accountTokenIds.Distinct())
            {
                if (!DeletedIds.Contains(id)
                    && Records.TryGetValue(id, out NewAccountTokenRecord? rec)
                    && string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal))
                {
                    map[id] = new AccountTokenEncryptedRecord(
                        rec.Id,
                        rec.AccountNumberEncrypted,
                        rec.EncryptionKeyVersion,
                        rec.AccountNumberLastFour,
                        rec.RoutingNumber,
                        rec.AccountType,
                        rec.AccountHolderName,
                        rec.CreatedAtUtc,
                        rec.CreatedBy);
                }
            }

            return Task.FromResult<IReadOnlyDictionary<Guid, AccountTokenEncryptedRecord>>(map);
        }

        public Task<bool> TrySoftDeleteBulkAsync(IReadOnlyList<Guid> accountTokenIds, string clientId, DateTimeOffset removedAtUtc, CancellationToken cancellationToken = default)
        {
            Guid[] distinct = accountTokenIds.Distinct().ToArray();
            if (distinct.Any(id => DeletedIds.Contains(id)
                || !Records.TryGetValue(id, out NewAccountTokenRecord? rec)
                || !string.Equals(rec.CreatedBy, clientId, StringComparison.Ordinal)))
            {
                return Task.FromResult(false);
            }

            foreach (Guid id in distinct)
            {
                DeletedIds.Add(id);
            }

            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<AccountTokenEncryptedRecord>> GetTokensNotEncryptedWithKeyVersionAsync(string activeKeyVersion, int batchSize, CancellationToken cancellationToken = default)
        {
            AccountTokenEncryptedRecord[] items = Records.Values
                .Where(r => !DeletedIds.Contains(r.Id) && !string.Equals(r.EncryptionKeyVersion, activeKeyVersion, StringComparison.Ordinal))
                .OrderBy(r => r.Id)
                .Take(batchSize)
                .Select(r => new AccountTokenEncryptedRecord(
                    r.Id,
                    r.AccountNumberEncrypted,
                    r.EncryptionKeyVersion,
                    r.AccountNumberLastFour,
                    r.RoutingNumber,
                    r.AccountType,
                    r.AccountHolderName,
                    r.CreatedAtUtc,
                    r.CreatedBy))
                .ToArray();

            return Task.FromResult<IReadOnlyList<AccountTokenEncryptedRecord>>(items);
        }

        public Task<bool> TryUpdateEncryptedPayloadAsync(Guid accountTokenId, string expectedKeyVersion, string newAccountNumberEncrypted, string newEncryptionKeyVersion, string updatedBy, DateTimeOffset updatedAtUtc, CancellationToken cancellationToken = default)
        {
            if (DeletedIds.Contains(accountTokenId)
                || !Records.TryGetValue(accountTokenId, out NewAccountTokenRecord? rec)
                || !string.Equals(rec.EncryptionKeyVersion, expectedKeyVersion, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            Records[accountTokenId] = rec with
            {
                AccountNumberEncrypted = newAccountNumberEncrypted,
                EncryptionKeyVersion = newEncryptionKeyVersion
            };
            return Task.FromResult(true);
        }
    }
}
