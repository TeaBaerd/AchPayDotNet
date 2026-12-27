using AchPay.Abstractions.AccountTokens;
using AchPay.Abstractions.Cryptography;
using AchPay.Abstractions.Exceptions;
using AchPay.Logic.Validation;

namespace AchPay.Logic.AccountTokens;

internal sealed class AccountTokenService : IAccountTokenService
{
    private readonly IAccountTokenRepository _repository;
    private readonly IAeadEncryptionService _encryptionService;
    private readonly TimeProvider _timeProvider;

    public AccountTokenService(
        IAccountTokenRepository repository,
        IAeadEncryptionService encryptionService,
        TimeProvider timeProvider)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<IReadOnlyList<Guid>> CreateBulkAsync(
        IReadOnlyList<CreateAccountTokenInput> inputs,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (inputs.Count == 0 || inputs.Count > AccountTokenLimits.MaxBulkCreateCount)
        {
            throw new BusinessRuleViolationException(
                "Invalid account token batch request.",
                [
                    new BusinessRuleViolation(
                        "accounts",
                        "INVALID_BATCH_SIZE",
                        $"Between 1 and {AccountTokenLimits.MaxBulkCreateCount} accounts must be provided.")
                ]);
        }

        List<BusinessRuleViolation> violations = [];
        List<(CreateAccountTokenInput Input, AccountType AccountType, string AccountHolderName)> validated = new(inputs.Count);

        for (int i = 0; i < inputs.Count; i++)
        {
            CreateAccountTokenInput? item = inputs[i];
            string prefix = $"accounts[{i}]";

            if (item is null)
            {
                violations.Add(new BusinessRuleViolation(prefix, "REQUIRED", "Account entry is required."));
                continue;
            }

            bool itemValid = true;

            if (!NachaFieldValidator.IsValidAccountNumber(item.AccountNumber))
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.accountNumber",
                    "INVALID_ACCOUNT_NUMBER",
                    "Account number must be 1 to 17 ASCII alphanumeric or hyphen characters."));
                itemValid = false;
            }

            if (!NachaFieldValidator.IsValidAbaRoutingNumber(item.RoutingNumber))
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.routingNumber",
                    "INVALID_ROUTING_NUMBER",
                    "Routing number must be a valid 9-digit ABA routing number passing Mod-10 checksum."));
                itemValid = false;
            }

            if (!NachaFieldValidator.TryParseAccountType(item.AccountType, out AccountType accountType))
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.accountType",
                    "INVALID_ACCOUNT_TYPE",
                    "Account type must be CHECKING or SAVINGS."));
                itemValid = false;
            }

            string trimmedHolderName = item.AccountHolderName?.Trim() ?? string.Empty;
            if (trimmedHolderName.Length == 0
                || trimmedHolderName.Length > AccountTokenLimits.MaxAccountHolderNameLength
                || !NachaFieldValidator.IsPrintableAscii(trimmedHolderName))
            {
                violations.Add(new BusinessRuleViolation(
                    $"{prefix}.accountHolderName",
                    "INVALID_ACCOUNT_HOLDER_NAME",
                    $"Account holder name must be 1 to {AccountTokenLimits.MaxAccountHolderNameLength} printable US-ASCII characters."));
                itemValid = false;
            }

            if (itemValid)
            {
                validated.Add((item, accountType, trimmedHolderName));
            }
        }

        if (violations.Count > 0)
        {
            throw new BusinessRuleViolationException("One or more account token rules were violated.", violations);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        List<NewAccountTokenRecord> records = new(validated.Count);
        List<Guid> tokenIds = new(validated.Count);

        foreach ((CreateAccountTokenInput input, AccountType accountType, string holderName) in validated)
        {
            Guid tokenId = Guid.NewGuid();
            AeadContext context = new(AeadDomains.AchAccountToken, tokenId.ToString("D"));
            EncryptedPayload encrypted = await _encryptionService
                .EncryptStringAsync(input.AccountNumber, context, cancellationToken)
                .ConfigureAwait(false);

            string lastFour = input.AccountNumber.Length <= 4
                ? input.AccountNumber
                : input.AccountNumber[^4..];

            records.Add(new NewAccountTokenRecord(
                tokenId,
                encrypted.Ciphertext,
                encrypted.KeyVersion,
                lastFour,
                input.RoutingNumber,
                accountType,
                holderName,
                now,
                clientId));

            tokenIds.Add(tokenId);
        }

        await _repository.CreateBulkAsync(records, cancellationToken).ConfigureAwait(false);
        return tokenIds;
    }

    public async Task SoftDeleteBulkAsync(
        IReadOnlyList<Guid> accountTokenIds,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(accountTokenIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (accountTokenIds.Count == 0 || accountTokenIds.Count > AccountTokenLimits.MaxBulkDeleteCount)
        {
            throw new BusinessRuleViolationException(
                "Invalid account token delete request.",
                [
                    new BusinessRuleViolation(
                        "accountTokenIds",
                        "INVALID_BATCH_SIZE",
                        $"Between 1 and {AccountTokenLimits.MaxBulkDeleteCount} account token IDs must be provided.")
                ]);
        }

        if (accountTokenIds.Any(static id => id == Guid.Empty))
        {
            throw new BusinessRuleViolationException(
                "Invalid account token delete request.",
                [
                    new BusinessRuleViolation(
                        "accountTokenIds",
                        "INVALID_TOKEN_ID",
                        "Account token IDs must be non-empty GUIDs.")
                ]);
        }

        Guid[] distinctIds = accountTokenIds.Distinct().ToArray();
        bool deleted = await _repository
            .TrySoftDeleteBulkAsync(distinctIds, clientId, _timeProvider.GetUtcNow(), cancellationToken)
            .ConfigureAwait(false);

        if (!deleted)
        {
            throw new ResourceNotFoundException("One or more requested account tokens were not found.");
        }
    }

    public async Task<AccountTokenSummary> SearchAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (accountTokenId == Guid.Empty)
        {
            throw new BusinessRuleViolationException(
                "Invalid account token search request.",
                [
                    new BusinessRuleViolation(
                        "accountTokenId",
                        "INVALID_TOKEN_ID",
                        "Account token ID must be a non-empty GUID.")
                ]);
        }

        AccountTokenSummary? summary = await _repository
            .FindSummaryAsync(accountTokenId, clientId, cancellationToken)
            .ConfigureAwait(false);

        return summary ?? throw new ResourceNotFoundException("The requested account token was not found.");
    }

    public async Task<DecryptedAccountToken> ResolveDecryptedAsync(
        Guid accountTokenId,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);

        if (accountTokenId == Guid.Empty)
        {
            throw new BusinessRuleViolationException(
                "Invalid account token resolution request.",
                [
                    new BusinessRuleViolation(
                        "accountTokenId",
                        "INVALID_TOKEN_ID",
                        "Account token ID must be a non-empty GUID.")
                ]);
        }

        AccountTokenEncryptedRecord record = await _repository
            .FindEncryptedAsync(accountTokenId, clientId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("The requested account token was not found.");

        AeadContext context = new(AeadDomains.AchAccountToken, record.Id.ToString("D"));
        EncryptedPayload payload = new(record.AccountNumberEncrypted, record.EncryptionKeyVersion);

        string accountNumber = await _encryptionService
            .DecryptStringAsync(payload, context, cancellationToken)
            .ConfigureAwait(false);

        return new DecryptedAccountToken(
            record.Id,
            accountNumber,
            record.RoutingNumber,
            record.AccountType,
            record.AccountHolderName,
            record.AccountNumberLastFour);
    }

    public async Task<AccountTokenReEncryptionResult> ReEncryptStaleTokensAsync(
        int batchSize,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        if (batchSize < 1 || batchSize > AccountTokenLimits.MaxReEncryptionBatchSize)
        {
            throw new BusinessRuleViolationException(
                "Invalid key rotation batch request.",
                [
                    new BusinessRuleViolation(
                        "batchSize",
                        "INVALID_BATCH_SIZE",
                        $"Batch size must be between 1 and {AccountTokenLimits.MaxReEncryptionBatchSize}.")
                ]);
        }

        string activeKeyVersion = await _encryptionService
            .GetActiveKeyVersionAsync(cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyList<AccountTokenEncryptedRecord> staleTokens = await _repository
            .GetTokensNotEncryptedWithKeyVersionAsync(activeKeyVersion, batchSize, cancellationToken)
            .ConfigureAwait(false);

        int reEncryptedCount = 0;
        int skippedCount = 0;

        foreach (AccountTokenEncryptedRecord token in staleTokens)
        {
            AeadContext context = new(AeadDomains.AchAccountToken, token.Id.ToString("D"));
            EncryptedPayload currentPayload = new(token.AccountNumberEncrypted, token.EncryptionKeyVersion);
            EncryptedPayload rotatedPayload = await _encryptionService
                .ReEncryptAsync(currentPayload, context, cancellationToken)
                .ConfigureAwait(false);

            bool updated = await _repository
                .TryUpdateEncryptedPayloadAsync(
                    token.Id,
                    token.EncryptionKeyVersion,
                    rotatedPayload.Ciphertext,
                    rotatedPayload.KeyVersion,
                    actor,
                    _timeProvider.GetUtcNow(),
                    cancellationToken)
                .ConfigureAwait(false);

            if (updated)
            {
                reEncryptedCount++;
            }
            else
            {
                skippedCount++;
            }
        }

        return new AccountTokenReEncryptionResult(
            activeKeyVersion,
            staleTokens.Count,
            reEncryptedCount,
            skippedCount);
    }
}
