# AchPay

.NET 10 LTS implementation of the AchPay ACH payment origination, NACHA file generation, ODFI transmission, inbound reconciliation, and outbound webhook platform.

## Solution Layout

```text
AchPay.sln
├── global.json                       # Pins .NET 10 SDK (latestFeature roll-forward)
├── Directory.Build.props             # net10.0, nullable, latest-recommended analyzers, warnings-as-errors
├── dotnet-tools.json                 # Repo-local dotnet-ef 10.0.16 tool manifest
├── src/
│   ├── AchPay.Abstractions/          # Interfaces, exceptions, pagination & persistence contracts, crypto/security contracts (zero ASP.NET Core / EF Core deps)
│   ├── AchPay.Logic/                 # Business logic, unified AesGcm AEAD encryption, keyring & startup validation
│   ├── AchPay.Repository/            # EF Core 10 DbContext, encapsulated entities, dbo.* configs, versioned migrations, SQL script, sequence & sp_getapplock providers
│   └── AchPay.Api/                   # ASP.NET Core 10 Web API, JWT Bearer auth, RFC 9457 ProblemDetails, rate limiting, body limits, health checks
└── tests/
    ├── Directory.Build.props
    ├── AchPay.Logic.Tests/           # AEAD encryption & keyring unit tests
    ├── AchPay.Repository.Tests/      # Architecture, model convention, cursor codec, startup validator & SQL Server Testcontainers integration tests
    ├── AchPay.Api.Tests/             # Auth, clientId/AdminPolicy, RFC 9457 redaction, 429, 413 & startup validation tests
    └── AchPay.EndToEnd.Tests/        # Full app boot & unified crypto E2E tests
```

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`10.0.100` or newer feature band)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (required to run `[Trait("Category", "SqlServer")]` Testcontainers integration tests)

## Configuration / Environment Variables

All secrets, keys, and database credentials must be supplied via environment variables or a secret store — never commit real credentials to `appsettings*.json`.

| Environment Variable | Default | Description |
| --- | --- | --- |
| `ConnectionStrings__AchPay` | `""` | Fallback SQL Server connection string if `Persistence__ConnectionString` is not set. |
| `Persistence__ConnectionString` | `""` | SQL Server connection string (**required in `Production`**). |
| `Persistence__ApplyMigrationsOnStartup` | `false` | Optional EF Core migration on startup for non-`Production` environments only (**blocked in `Production`**). |
| `Persistence__CommandTimeoutSeconds` | `30` | SQL command timeout in seconds (`> 0`). |
| `Persistence__EnableRetryOnFailure` | `true` | Enable SQL Server transient fault retry execution strategy. |
| `Persistence__MaxRetryCount` | `3` | Maximum retry count when retry-on-failure is enabled (`>= 0`). |
| `Persistence__MaxRetryDelaySeconds` | `10` | Maximum delay between transient retries in seconds (`> 0`). |
| `Authentication__JwtBearer__Authority` | `""` | OIDC/OAuth2 issuer authority URL. **Required HTTPS URI in `Production`.** |
| `Authentication__JwtBearer__Audience` | `""` | Expected JWT audience (`aud`). |
| `Authentication__JwtBearer__RequireHttpsMetadata` | `true` | Enforce HTTPS for OIDC metadata discovery (`false` in `Development`; `true` in `QA` and `Production`). |
| `Encryption__Provider` | `Environment` | Keyring provider name (ready for KMS / Azure Key Vault envelope provider swap). |
| `Encryption__ActiveKeyVersion` | `""` | Active key version identifier (`^[A-Za-z0-9._-]{1,50}$`). Required at startup. |
| `Encryption__Keys` | `""` | Comma-separated `<version>:<base64-32-byte-key>` keyring entries. Required at startup. |
| `RateLimiting__PermitLimit` | `100` | Fixed-window request permit limit per client ID (or IP when anonymous). |
| `RateLimiting__WindowSeconds` | `60` | Fixed-window duration in seconds. |
| `RateLimiting__QueueLimit` | `0` | Queued request limit when window is exhausted. |
| `RequestLimits__MaxRequestBodySizeBytes` | `1048576` | Maximum request body size in bytes (1 MiB default; returns `413` RFC 9457 on overflow). |
| `AchCalendar__TimeZoneId` | `America/New_York` | IANA (or Windows) timezone used for Federal Reserve banking day and cutoff windows. |
| `AchCalendar__SameDayCutoffs` | `10:30,14:45,16:45` | Strictly ascending Same-Day ACH cutoff times (`HH:mm`, Eastern Time), each `<= StandardCutoff`. |
| `AchCalendar__StandardCutoff` | `17:00` | Daily standard ACH origination cutoff time (`HH:mm`, Eastern Time). |
| `AchCalendar__SameDayMaxAmountCents` | `100000000` | Per-entry Same-Day ACH cap in cents (`$1,000,000.00`). |
| `AchCalendar__MaxFutureBankingDays` | `60` | Maximum allowed future effective entry date horizon in Federal Reserve banking days. |
| `AchCalendar__ExtraHolidays` | `[]` | Optional extra closed dates (`yyyy-MM-dd`) appended to the 11 official Federal Reserve holidays. |
| `AchVelocityLimits__DefaultMaxSingleDebitCents` | `10000000` | Default per-entry debit limit in cents (`$100,000.00`). |
| `AchVelocityLimits__DefaultMaxBatchDebitCents` | `100000000` | Default per-batch debit limit in cents (`$1,000,000.00`). |
| `AchVelocityLimits__DefaultMaxDailyDebitCents` | `500000000` | Default daily debit limit in cents (`$5,000,000.00`). |
| `AchVelocityLimits__DefaultMaxSingleCreditCents` | `10000000` | Default per-entry credit limit in cents (`$100,000.00`). |
| `AchVelocityLimits__DefaultMaxBatchCreditCents` | `100000000` | Default per-batch credit limit in cents (`$1,000,000.00`). |
| `AchVelocityLimits__DefaultMaxDailyCreditCents` | `500000000` | Default daily credit limit in cents (`$5,000,000.00`). |
| `AchVelocityLimits__DefaultMaxDailyPaymentCount` | `10000` | Default daily payment count limit per client. |
| `AchVelocityLimits__DefaultDuplicateWindowHours` | `24` | Default duplicate detection lookback window in hours (`0..720`, `0` disables). |
| `AchVelocityLimits__DefaultDuplicateAction` | `REJECT` | Default duplicate handling (`REJECT` returns `409`; `FLAG` tags `FLAGGED_DUPLICATE`). |
| `AchVelocityLimits__CeilingSingleDebitCents` | `9999999999` | System ceiling for single-entry debit limit in cents (also for credit via `CeilingSingleCreditCents`). |
| `AchVelocityLimits__CeilingBatchDebitCents` | `999999999999` | System ceiling for per-batch debit limit in cents (also for credit via `CeilingBatchCreditCents`). |
| `AchVelocityLimits__CeilingDailyDebitCents` | `9999999999999` | System ceiling for daily debit limit in cents (also for credit via `CeilingDailyCreditCents`). |
| `AchVelocityLimits__CeilingDailyPaymentCount` | `100000` | System ceiling for daily payment count per client. |
| `AchVelocityLimits__AdvisoryLockTimeoutSeconds` | `10` | SQL Server `sp_getapplock` timeout for `achnet:velocity:{clientId}` serialization. |
| `AchBusinessRules__EnableIatOrigination` | `false` | Keeps `IAT` explicitly rejected with `422 UNSUPPORTED_SEC` until full `710`–`716` generation is enabled. |
| `AchFileGeneration__AdvisoryLockTimeoutSeconds` | `30` | SQL Server `sp_getapplock` timeout for `achpay:filegen:{clientId}` batch aggregation and file generation serialization. |
| `FileStorage__Provider` | `SqlServer` | Encrypted NACHA file content backend: `SqlServer` (dev/fallback encrypted table `dbo.AchGeneratedFileContent`) or `AzureBlob`. |
| `FileStorage__AllowSqlFallbackInProduction` | `false` | Keeps `SqlServer` file storage blocked in `Production` unless explicitly opted in. |
| `FileStorage__AzureBlob__ConnectionString` | `""` | Azure Blob Storage connection string (required when `Provider=AzureBlob` unless `ServiceUri` is set). |
| `FileStorage__AzureBlob__ServiceUri` | `""` | Alternative Azure Blob Storage absolute service URI (HTTPS required in `Production`; SAS/pre-authenticated or Azurite URI). |
| `FileStorage__AzureBlob__ContainerName` | `ach-generated-files` | Target Azure Blob container name (3–63 lowercase alphanumeric/single-hyphen chars). |
| `FileStorage__AzureBlob__BlobPrefix` | `ach-files` | Blob path prefix used for `{prefix}/{fileId}.enc` ciphertext envelopes. |
| `FileStorage__AzureBlob__CreateContainerIfNotExists` | `false` | Creates the Azure Blob container with private access (`PublicAccessType.None`) on first upload when enabled. |
| `AchTransmission__Transport` | `""` (`LocalMock` in non-Prod) | ODFI transport adapter (`LocalMock`, `BankApi`, or `Sftp`). **Explicit `BankApi` or `Sftp` required in `Production` (`LocalMock` is blocked).** |
| `AchTransmission__MaxAttempts` | `3` | Maximum transmission attempts per generated ACH file (`1..20`) before cascading `FAILED`. |
| `AchTransmission__InitialRetryDelaySeconds` | `30` | Initial exponential backoff delay after transient failures. |
| `AchTransmission__MaxRetryDelaySeconds` | `3600` | Maximum exponential backoff delay between retries. |
| `AchTransmission__RetryBackoffMultiplier` | `2.0` | Exponential retry backoff multiplier (`1.0..10.0`). |
| `AchTransmission__LockLeaseSeconds` | `60` | Distributed lock lease duration in seconds (`>= 5`). |
| `AchTransmission__LockRenewIntervalSeconds` | `20` | Automatic heartbeat renewal interval in seconds (`< LockLeaseSeconds`). |
| `AchTransmission__StaleTransmissionThresholdSeconds` | `300` | Age after which stuck `IN_PROGRESS`/`TRANSMITTING` work is recovered by the sweeper. |
| `AchTransmission__StaleDispatchRunThresholdSeconds` | `600` | Age after which stuck `IN_PROGRESS` dispatch runs are marked `FAILED`. |
| `AchTransmission__EnableBackgroundSchedulers` | `true` | Enables hosted cutoff dispatch, retry processing, ack polling, and stale recovery `BackgroundService` workers. |
| `AchTransmission__CutoffDispatchLeadMinutes` | `15` | Lead window before each Federal Reserve Same-Day / Standard cutoff time to trigger scheduled dispatch. |
| `AchTransmission__CutoffDispatchGraceMinutes` | `5` | Grace window after each cutoff time to trigger scheduled dispatch. |
| `AchTransmission__BankApi__BaseUri` | `""` | ODFI Bank API base URI (HTTPS required; HTTP allowed only for localhost/loopback). |
| `AchTransmission__BankApi__UploadPath` | `/api/v1/ach-files` | Relative upload path (`POST` with `text/plain; charset=us-ascii`, `Idempotency-Key`, and SHA-256 header). |
| `AchTransmission__BankApi__AcknowledgmentPathTemplate` | `/api/v1/ach-files/{referenceId}/acknowledgment` | Relative ack polling path template containing `{referenceId}`. |
| `AchTransmission__BankApi__BearerToken` / `ApiKeyHeaderName` / `ApiKeyValue` | `""` | Optional Bank API credentials (supply via env vars/secret store only). |
| `AchTransmission__Sftp__Host` / `Port` / `Username` | `""` / `22` / `""` | SFTP server endpoint and account. |
| `AchTransmission__Sftp__Password` / `PrivateKeyPem` / `PrivateKeyPath` / `PrivateKeyPassphrase` | `""` | SFTP authentication material (at least one method required; never commit secrets). |
| `AchTransmission__Sftp__ExpectedHostKeySha256` | `""` | **Required** pinned SHA-256 host-key fingerprint (`SHA256:<base64>` or 64-char hex) for strict host-key verification. |
| `AchTransmission__Sftp__RemoteUploadDirectory` / `RemoteAckDirectory` | `/inbound` / `""` | Upload directory (atomic `.tmp` upload + rename) and optional acknowledgment marker directory (`.ack`/`.rej`). |
| `AchInbound__AdvisoryLockTimeoutSeconds` | `30` | SQL Server `sp_getapplock` timeout (`1..300`) for `achpay:inbound:{clientId}` reconciliation serialization. |
| `AchInbound__NocComplianceBankingDays` | `6` | Federal Reserve banking days (`1..60`) added to calculate NOC compliance deadlines. |
| `AchInbound__ReturnRateWindowDays` | `60` | Default rolling lookback window in days (`1..365`) for debit return-rate threshold evaluation. |
| `AchInbound__UnauthorizedReturnRateThresholdPercent` | `0.5` | NACHA unauthorized debit return-rate threshold (`R05`, `R07`, `R10`, `R11`, `R29`, `R51`). |
| `AchInbound__AdministrativeReturnRateThresholdPercent` | `3.0` | NACHA administrative debit return-rate threshold (`R02`, `R03`, `R04`). |
| `AchInbound__OverallReturnRateThresholdPercent` | `15.0` | NACHA overall debit return-rate threshold across all matched debit returns. |
| `AchInbound__MaxRawFileBytes` | `1048576` | Maximum allowed UTF-8 byte length for inbound NACHA file ingestion payloads. |

### Persistence & Data Conventions

- All tables live in the `dbo` schema with explicit `IEntityTypeConfiguration<T>` mappings and uniform UTC `DATETIMEOFFSET(7)` audit/soft-delete columns: `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `RemovedAt`, `RemovedBy`, plus `RowVersion` (`rowversion`) optimistic concurrency.
- EF Core queries default to `AsNoTracking()` and apply global active-row filters (`RemovedAt IS NULL`).
- Filtered unique indexes enforce uniqueness on active rows only (`WHERE [RemovedAt] IS NULL`).
- Monotonic 7-digit NACHA trace sequence allocation uses native SQL Server `SEQUENCE` `[dbo].[SeqAchTraceNumber]` (`1..9,999,999`, `NO CYCLE`).
- Transaction-scoped exclusive advisory locking uses `sys.sp_getapplock` via `IAdvisoryLockProvider`.
- All list endpoints use bounded keyset/cursor pagination via `PageRequest`, `PagedResult<T>`, and `IKeysetCursorCodec`.

### Security & Error Conventions

- Only `/api/status`, `/health/live`, and `/health/ready` allow anonymous access.
- Every other endpoint enforces a valid JWT plus a non-blank `clientId` claim (`<= 50` characters); missing or invalid `clientId` returns `403 Forbidden`.
- Privileged cross-client/admin endpoints use the named `AdminPolicy`, requiring `achpay.admin` in the `scope`/`scp` or `role`/`roles` claim.
- Errors return RFC 9457 `ProblemDetails` (`application/problem+json`) with `traceId`, never exposing plaintext account numbers, rejected field values, raw request bodies, ciphertext, or key material in responses or logs.

## Anonymous Endpoints

| Method | Path | Description |
| --- | --- | --- |
| `GET` | `/api/status` | Service liveness payload with UTC timestamp (`TimeProvider`) |
| `GET` | `/health/live` | ASP.NET Core liveness health check (`live` tag, exempt from rate limiting) |
| `GET` | `/health/ready` | ASP.NET Core readiness health check including SQL Server check (exempt from rate limiting) |

## Authenticated Endpoints

All endpoints below require a valid OAuth2 JWT Bearer token with a non-blank `clientId` claim (`<= 50` chars) and enforce strict client ownership (`CreatedBy == clientId`, returning `404 Not Found` for missing, soft-deleted, or cross-client IDs).

### Account Tokens (`/api/account-tokens`)

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/account-tokens` | Bulk create encrypted account tokens (`1..100` items). Returns `201 Created` with `accountTokenIds` only. Validates 1–17 char ASCII alphanumeric/hyphen account numbers, 9-digit ABA Mod-10 routing checksum (rejecting `000000000`), `CHECKING`/`SAVINGS`, and 1–22 char `accountHolderName`. Encrypts via `IAeadEncryptionService` (`AchAccountToken:v1:{tokenId}:{keyVersion}`). |
| `POST` | `/api/account-tokens/search` | Accepts `{ "accountTokenId": "<guid>" }` in the POST body (never URL/query string). Returns `200 OK` with projected fields only (`accountNumberLastFour`, `routingNumber`, `accountType`, `accountHolderName`) without selecting encrypted columns. |
| `DELETE` | `/api/account-tokens` | Client-scoped atomic bulk soft delete (`1..100` IDs in JSON body), recording UTC `RemovedAt`/`RemovedBy`. Returns `204 No Content`. |

- Internal `IAccountTokenService.ResolveDecryptedAsync` is strictly server-side and never exposed over REST.
- Key-rotation re-encryption is supported via `IAccountTokenService.ReEncryptStaleTokensAsync`.
- `GET`, `PUT`, and `PATCH` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).

### Immutable File & Batch Header Templates

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/ach-file-header-templates` | Create an immutable NACHA File Header (`1`/`9`) template. Preserves leading spaces/zeroes on fixed-width `immediateDestination` and `immediateOrigin`. Returns `201 Created`. |
| `GET` | `/api/ach-file-header-templates` | Keyset-paginated list (`pageSize`, `cursor`, `direction=asc\|desc`) of active client-owned file header templates. |
| `GET` | `/api/ach-file-header-templates/{templateId}` | Retrieve an active client-owned file header template (`404` otherwise). |
| `DELETE` | `/api/ach-file-header-templates/{templateId}` | Soft delete a file header template (`204 No Content`). Returns `409 Conflict` if active batch header templates still reference it. |
| `POST` | `/api/ach-batch-header-templates` | Create an immutable NACHA Batch Header (`5`/`8`) template. Preserves leading zeroes/spaces on fixed-width codes, validates `serviceClassCode` (`200`/`220`/`225`) and supported SEC codes (`IAT` rejected with `422 UNSUPPORTED_SEC`), and requires an active client-owned `achFileHeaderTemplateId` (`404` otherwise). Returns `201 Created`. |
| `GET` | `/api/ach-batch-header-templates` | Keyset-paginated list (`achFileHeaderTemplateId`, `pageSize`, `cursor`, `direction=asc\|desc`) of active client-owned batch header templates. |
| `GET` | `/api/ach-batch-header-templates/{templateId}` | Retrieve an active client-owned batch header template (`404` otherwise). |
| `DELETE` | `/api/ach-batch-header-templates/{templateId}` | Soft delete a batch header template (`204 No Content`). |

- Both template resources are immutable after creation: `PUT` and `PATCH` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).

### ACH Payments (`/api/ach-payments`)

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/ach-payments` | Originate an ACH Record Type `6` payment with up to `9,999` ordered Record Type `7` (`05`) addenda (`PPD`/`CCD`/`WEB`/`CIE` max 1, `TEL`/`ARC`/`BOC`/`POP`/`RCK` max 0, `CTX` max 9,999). Accepts `Idempotency-Key` header and/or body `idempotencyKey` (must match if both supplied). Returns `201 Created` on initial create, `200 OK` on identical payload replay, and `409 Conflict` on mismatched payload reuse or `REJECT`-mode duplicate submission within the lookback window (`FLAG` mode persists `FLAGGED_DUPLICATE` + `duplicateOfPaymentId`). Validates printable US-ASCII (`0x20`–`0x7E`), SEC-code rules (`IAT` rejected with `422 UNSUPPORTED_SEC` unless `AchBusinessRules__EnableIatOrigination=true`), Federal Reserve banking calendar/cutoff windows, Same-Day `$1,000,000` cap, account compliance holds, and per-client velocity limits serialized via SQL Server `sp_getapplock` (`achnet:velocity:{clientId}`). |
| `GET` | `/api/ach-payments` | Keyset-paginated list (`status`, `paymentDirection`, `entryType`, `achBatchHeaderTemplateId`, `sameDay`, `effectiveEntryDateFrom`, `effectiveEntryDateTo`, `flaggedDuplicate`, `pageSize`, `cursor`, `direction=asc\|desc`) of active client-owned payments. Rejects `accountTokenId` / `account_token_id` in query strings (`422 ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED`). |
| `GET` | `/api/ach-payments/{paymentId}` | Retrieve an active client-owned payment including ordered addenda and duplicate metadata (`404` otherwise). |
| `GET` | `/api/ach-payments/{paymentId}/history` | Retrieve the ordered append-only lifecycle state history for a client-owned payment (`404` otherwise). |
| `POST` | `/api/ach-payments/{paymentId}/cancel` | Cancel a `PENDING` payment with optional `{ "reason": "..." }` body, recording UTC `CanceledAt`, append-only history, and a `PAYMENT_CANCELED` outbox event atomically. Returns `409 Conflict` for non-`PENDING` payments or concurrent state changes. |
| `POST` | `/api/ach-payments/{paymentId}/validate` | Re-validate a client-owned payment against current status, active template/token state, compliance holds, SEC/ASCII rules, Federal Reserve calendar/cutoffs, and effective velocity limits (`200 OK` with `valid`, `violations`, and `warnings` such as `FLAGGED_DUPLICATE`; `404` otherwise). |

- Lifecycle transitions are enforced optimistically via `IAchPaymentStateMachine` (`PENDING` -> `BATCHED` -> `FILE_GENERATED` -> `TRANSMITTED` -> `SETTLED`/`RETURNED`/`FAILED`; `PENDING` -> `CANCELED`; `SETTLED` -> `RETURNED`; `RETURNED`/`CANCELED`/`FAILED` are terminal).
- `PUT`, `PATCH`, and `DELETE` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).
- Outbox payloads never include plaintext account numbers, routing numbers, or `accountTokenId`.

### Federal Reserve Banking Calendar (`/api/ach-calendar`)

| Method | Path | Description |
| --- | --- | --- |
| `GET` | `/api/ach-calendar/schedule` | Returns current UTC/Eastern schedule, banking-day flag, standard cutoff (`17:00` ET), Same-Day ACH cutoff windows (`10:30`, `14:45`, `16:45` ET), `$1,000,000` Same-Day cap, earliest effective dates, and `60`-banking-day future horizon. |
| `GET` | `/api/ach-calendar/holidays?year=YYYY` | Lists all 11 official Federal Reserve holidays (Sunday observed Monday; Saturday open Friday) plus configured `AchCalendar__ExtraHolidays`. Defaults to current Eastern year (`422 INVALID_YEAR` outside `2000..2099`). |

### Velocity Limits & Duplicate Detection (`/api/ach-velocity-limits`)

| Method | Path | Description |
| --- | --- | --- |
| `GET` | `/api/ach-velocity-limits` | Retrieve effective per-client velocity limits and duplicate-detection policy (custom record or system defaults with `isCustom: false`). |
| `PUT` | `/api/ach-velocity-limits` | Create or update custom per-client limits serialized with `sp_getapplock` (`achnet:velocity:{clientId}`). Enforces `single <= batch <= daily` hierarchy for debit and credit, system ceilings, `duplicateWindowHours` (`0..720`), and `duplicateAction` (`REJECT` or `FLAG`). Returns `422` on rule violations. |
| `DELETE` | `/api/ach-velocity-limits` | Soft delete custom client velocity limits (`204 No Content`), reverting to system defaults. Returns `404 Not Found` if no active custom configuration exists. |

### Generated NACHA Files & Batches (`/api/ach-files`, `/api/ach-batches`)

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/ach-files/generate` | Aggregate eligible `PENDING` unbatched payments into immutable NACHA batches grouped by file header template -> `(EffectiveEntryDate, BatchHeaderTemplateId)`. Accepts optional `{ "achFileHeaderTemplateId", "effectiveEntryDate", "sameDay" }`. Runs pre-batch validation (reporting invalid entries in `skippedPayments` without blocking valid batches), allocates lock-free 15-digit `TraceNumber`s via SQL Server `SEQUENCE` `[dbo].[SeqAchTraceNumber]`, rotates daily `FileIdModifier` (`A`–`Z`, `0`–`9`, retaining soft-deleted modifiers), generates strict 94-character printable US-ASCII records (`1`, `5`, `6` with JIT in-memory account decryption and `CTX` layout, `7`, `8`, `9`, `9999...9` blocking padding), encrypts payloads via `IAeadEncryptionService` (`AchGeneratedFileContent:v1:{fileId}:{keyVersion}`) into pluggable `IAchFileContentStore`, transitions included payments `PENDING -> BATCHED -> FILE_GENERATED`, and emits zero-PII outbox events. Returns `201 Created` when files are generated or `200 OK` when none are generated (`404` on unknown/cross-client template filter, `409` on exhausted daily modifiers or concurrent conflict). |
| `GET` | `/api/ach-files` | Keyset-paginated list (`status`, `achFileHeaderTemplateId`, `fileCreationDateFrom`, `fileCreationDateTo`, `pageSize`, `cursor`, `direction=asc\|desc`) of active client-owned generated file metadata (never returns plaintext NACHA content or ciphertext). |
| `GET` | `/api/ach-files/{fileId}` | Retrieve generated file metadata and ordered batches (`404` otherwise). |
| `GET` | `/api/ach-files/{fileId}/trace-mappings` | Keyset-paginated list (`achBatchId`, `batchNumber`, `traceNumber`, `pageSize`, `cursor`, `direction=asc\|desc`) of trace number -> payment mappings containing no account numbers, routing numbers, or `accountTokenId` (`404` if file missing/cross-client). |
| `GET` | `/api/ach-batches` | Keyset-paginated list (`achGeneratedFileId`, `achBatchHeaderTemplateId`, `status`, `standardEntryClassCode`, `effectiveEntryDateFrom`, `effectiveEntryDateTo`, `pageSize`, `cursor`, `direction=asc\|desc`) of active client-owned batches. |
| `GET` | `/api/ach-batches/{batchId}` | Retrieve batch metadata (`404` otherwise). |

- Generated files, batches, and trace mappings are immutable: `PUT`, `PATCH`, and `DELETE` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).
- Plaintext NACHA payloads, ciphertext, account numbers, and routing numbers are never returned by REST endpoints or written to logs/outbox payloads.

### ODFI File Transmissions, Archives & Dispatch Runs (`/api/ach-transmissions`)

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/ach-transmissions/dispatch` | Dispatch eligible `GENERATED` NACHA files using a lease-renewing distributed lock (`AchDistributedLock`). Optional body `{ "allClients", "achFileHeaderTemplateId", "maxFiles" }`; `allClients: true` is gated by `AdminPolicy` (`403` otherwise). Returns `SKIPPED_LOCK_UNAVAILABLE` if another worker holds the lock. |
| `POST` | `/api/ach-transmissions/files/{fileId}/transmit` | Execute an immediate two-phase transmission for a client-owned `GENERATED` file (commit claim -> ODFI I/O + encrypted archive under AEAD domain `AchTransmittedFileArchive` -> commit final state & zero-PII outbox events). Returns `404` if missing/cross-client, `409` on invalid state or concurrent claim. |
| `POST` | `/api/ach-transmissions/files/{fileId}/retry` | Retry a client-owned file whose latest attempt is `RETRY_SCHEDULED` (`409` otherwise or if max attempts exhausted). |
| `POST` | `/api/ach-transmissions/{transmissionId}/acknowledge` | Record an explicit ODFI acknowledgment or rejection (`{ "accepted", "odfiReferenceId", "acknowledgmentCode", "reason" }`) for a `PENDING_ACK` transmission. `accepted: false` cascades `FAILED` to the file, batches, and payments with state history and zero-PII outbox events. |
| `POST` | `/api/ach-transmissions/{transmissionId}/poll-acknowledgment` | Poll the configured `IOdfiTransport` for asynchronous acknowledgment status on a `PENDING_ACK` transmission and apply `ACKNOWLEDGED`/`REJECTED` transitions (`409` if not `PENDING_ACK` or transport does not support polling). |
| `GET` | `/api/ach-transmissions` | Keyset-paginated list (`achGeneratedFileId`, `achDispatchRunId`, `status`, `transportType`, `pageSize`, `cursor`, `direction`) of transmission attempts. |
| `GET` | `/api/ach-transmissions/{transmissionId}` | Retrieve transmission attempt metadata (`404` if missing/cross-client). |
| `GET` | `/api/ach-transmissions/archives` | Keyset-paginated list (`achGeneratedFileId`, `achFileTransmissionId`, `pageSize`, `cursor`, `direction`) of encrypted transmitted archive metadata (never returns plaintext or ciphertext). |
| `GET` | `/api/ach-transmissions/archives/{archiveId}` | Retrieve transmitted file archive metadata (`404` if missing/cross-client). |
| `GET` | `/api/ach-transmissions/dispatch-runs` | Keyset-paginated list (`runType`, `status`, `allClients` gated by `AdminPolicy`, `pageSize`, `cursor`, `direction`) of dispatch run audit records. |
| `GET` | `/api/ach-transmissions/dispatch-runs/{dispatchRunId}` | Retrieve dispatch run audit metadata (`404` if missing/cross-client). |

- Pluggable `IOdfiTransport` adapters: `LocalMock` (dev/QA only), `BankApi` (typed `IHttpClientFactory`, HTTPS-only except loopback, standard resilience handler), and `Sftp` (`SSH.NET`, atomic `.tmp` upload + rename, strict SHA-256 host-key pinning).
- Hosted `BackgroundService` workers handle Federal Reserve cutoff dispatch windows, due retry sweeps (exponential backoff), async acknowledgment polling, and stale-`TRANSMITTING` / stale-`IN_PROGRESS` crash recovery using lease-renewing distributed locks.
- `PUT`, `PATCH`, and `DELETE` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).

### Inbound Returns, NOCs, Settlement Reconciliation & Compliance Holds (`/api/ach-inbound`)

| Method | Path | Description |
| --- | --- | --- |
| `POST` | `/api/ach-inbound/files` | Parse and reconcile an inbound 94-character NACHA Return (`99` addenda, `R01`–`R85`), `COR` NOC (`98` addenda, `C01`–`C13`, zero-dollar), Settlement, or Mixed file (LF, CRLF, or un-delimited multiples of 94 chars). Enforces blocking padding, Mod-10^10 entry hashes, counts, and debit/credit totals. SHA-256 idempotent replay returns `200 OK` (`isReplay: true`); first ingest returns `201 Created`. Parse failures persist sanitized `FAILED` audit rows (zero PII) and return `422`. Matches via 15-digit `TraceNumber`, transitions `TRANSMITTED`/`SETTLED -> RETURNED` and `TRANSMITTED -> SETTLED` with batch settlement rollup, encrypts NOC corrected data via `IAeadEncryptionService` (`AchNocCorrectedData`), sets 6-banking-day NOC deadlines, creates compliance holds, and emits zero-PII outbox events (`PAYMENT_SETTLED`, `PAYMENT_RETURNED`, `ACCOUNT_NOC_RECEIVED`). |
| `GET` | `/api/ach-inbound/files` | Keyset-paginated list (`status`, `fileType`, `pageSize`, `cursor`, `direction`) of ingested inbound files including sanitized `FAILED` audit rows. |
| `GET` | `/api/ach-inbound/files/{inboundFileId}` | Retrieve inbound file metadata (`404` if missing/cross-client). |
| `POST` | `/api/ach-inbound/settlements/confirm` | Confirm settlement for targeted `achGeneratedFileId`, `achBatchId`, `paymentIds`, and/or `traceNumbers`. Transitions `TRANSMITTED -> SETTLED`, emits `PAYMENT_SETTLED` outbox events, and rolls eligible batches up to `SETTLED` (`409` if no transmitted payments qualify, `404` if any target is missing/cross-client). |
| `GET` | `/api/ach-inbound/settlements` | Keyset-paginated list (`achInboundFileId`, `achGeneratedFileId`, `achBatchId`, `achPaymentId`, `matchStatus`, `settlementDateFrom`, `settlementDateTo`, `pageSize`, `cursor`, `direction`). Rejects `accountTokenId` in query string (`422 ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED`). |
| `GET` | `/api/ach-inbound/settlements/{settlementId}` | Retrieve settlement record metadata (`404` otherwise). |
| `GET` | `/api/ach-inbound/returns` | Keyset-paginated list (`achInboundFileId`, `achPaymentId`, `returnReasonCode`, `returnCategory`, `status`, `matchStatus`, `pageSize`, `cursor`, `direction`). Rejects `accountTokenId` in query string (`422`). |
| `GET` | `/api/ach-inbound/returns/{returnId}` | Retrieve return record metadata (`404` otherwise). |
| `POST` | `/api/ach-inbound/returns/{returnId}/resolve` | Mark an `OPEN` return as `RESOLVED` with optional `{ "resolutionNotes": "..." }` (`409` if already resolved). |
| `GET` | `/api/ach-inbound/nocs` | Keyset-paginated list (`achInboundFileId`, `achPaymentId`, `changeCode`, `status`, `matchStatus`, `pageSize`, `cursor`, `direction`) exposing only masked corrected fields, 6-banking-day `complianceDeadlineDate`, and `isOverdue` (never raw corrected data or ciphertext). Rejects `accountTokenId` in query string (`422`). |
| `GET` | `/api/ach-inbound/nocs/{nocId}` | Retrieve masked NOC metadata (`404` otherwise). |
| `POST` | `/api/ach-inbound/nocs/{nocId}/apply` | Apply a `PENDING` NOC (`{ "resolutionNotes": "..." }` optional). For `C01`–`C07`, decrypts `CorrectedDataEncrypted`, updates/re-encrypts the linked `AchAccountToken`, and automatically releases `NOC_CORRECTION_REQUIRED` hold when no other pending `C01`–`C07` NOC exists for the token (`409` if already applied/dismissed or token inactive). |
| `POST` | `/api/ach-inbound/nocs/{nocId}/dismiss` | Dismiss a `PENDING` NOC with required `{ "reason": "..." }` (`409` if not `PENDING`). |
| `GET` | `/api/ach-inbound/holds` | Keyset-paginated list (`holdType`, `status`, `pageSize`, `cursor`, `direction`). Rejects `accountTokenId` in query string (`422 ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED`). |
| `GET` | `/api/ach-inbound/holds/{holdId}` | Retrieve compliance hold metadata (`404` otherwise). |
| `POST` | `/api/ach-inbound/holds/search` | Search compliance holds by `accountTokenId` in JSON body (never URL/query string), with optional `holdType`, `status`, and pagination fields. |
| `POST` | `/api/ach-inbound/holds/{holdId}/release` | Manually release an `ACTIVE` compliance hold with required `{ "releaseReason": "..." }` (`409` if already released). |
| `GET` | `/api/ach-inbound/return-rates` | Compute rolling debit return rates (`?windowDays=60`, range `1..365`) against NACHA thresholds: `0.5%` unauthorized (`R05`/`R07`/`R10`/`R11`/`R29`/`R51`), `3.0%` administrative (`R02`/`R03`/`R04`), and `15.0%` overall. |

- Compliance holds actively enforce origination blocking via `IAccountComplianceHoldChecker` (`UNAUTHORIZED_RETURN` and `STOP_PAYMENT` for `R08` block debits; `REINITIATION_BLOCKED` for `R02`/`R03`/`R04` and `NOC_CORRECTION_REQUIRED` for `C01`–`C07` block debits and credits).
- `PUT`, `PATCH`, and `DELETE` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).

## Database Migrations (`Development`, `QA`, `Production`)

Checked-in idempotent SQL scripts live under `src/AchPay.Repository/Migrations/Scripts/`:
- `0001_InitialPersistenceFoundation.sql` — `SeqAchTraceNumber`, `AchDistributedLock`, `AchOutboxEvent`.
- `0002_AddAccountTokensAndHeaderTemplates.sql` — `AchAccountToken`, `AchFileHeaderTemplate`, `AchBatchHeaderTemplate`.
- `0003_AddAchPaymentsAndStateHistory.sql` — `AchPayment`, `AchPaymentAddenda`, `AchPaymentStateHistory`.
- `0004_AddVelocityLimitsAndPaymentDuplicateFlags.sql` — `AchVelocityLimit` and `AchPayment` duplicate columns/constraints/index.
- `0005_AddAchFilesBatchesTraceMappingsAndContentStore.sql` — `AchGeneratedFile`, `AchBatch`, `AchFileTraceMapping`, `AchGeneratedFileContent`, and `AchPayment` batch/file/trace link columns/constraints/indexes.
- `0006_AddOdfiTransmissionArchivesAndDispatchRuns.sql` — `AchDispatchRun`, `AchFileTransmission`, and `AchTransmittedFileArchive` tables, constraints, and filtered indexes.
- `0007_AddInboundReturnsNocsSettlementsAndHolds.sql` — `AchInboundFile`, `AchReturn`, `AchNotificationOfChange`, `AchSettlement`, and `AchComplianceHold` tables, UTC/check constraints, and filtered unique indexes.

No runtime auto-DDL is permitted in `Production` (`PersistenceStartupValidator` fails fast if `ApplyMigrationsOnStartup` is enabled). Use deterministic versioned migrations and the checked-in idempotent SQL scripts under `src/AchPay.Repository/Migrations/Scripts/`:

```powershell
# Restore local dotnet-ef tool (once per machine)
dotnet tool restore

# Add a new migration (after building AchPay.Repository)
dotnet build src/AchPay.Repository/AchPay.Repository.csproj --no-restore
dotnet tool run dotnet-ef migrations add <MigrationName> --project src/AchPay.Repository/AchPay.Repository.csproj --output-dir Migrations --no-build

# Regenerate deterministic idempotent SQL script for QA / Production deployment
dotnet build src/AchPay.Repository/AchPay.Repository.csproj --no-restore
dotnet tool run dotnet-ef migrations script --idempotent --project src/AchPay.Repository/AchPay.Repository.csproj --output src/AchPay.Repository/Migrations/Scripts/<NNNN>_<MigrationName>.sql --no-build

# Apply migrations directly in Development / QA
$env:ACHPAY_MIGRATIONS_CONNECTION_STRING = "<sql-server-connection-string>"
dotnet tool run dotnet-ef database update --project src/AchPay.Repository/AchPay.Repository.csproj --no-build
```

## Build & Test

```powershell
dotnet restore AchPay.sln
dotnet build AchPay.sln --no-restore

# Run all unit, architecture, API, and non-Docker E2E tests
dotnet test AchPay.sln --no-build --filter "Category!=SqlServer"

# Run full suite including real SQL Server Testcontainers tests (requires Docker Desktop)
dotnet test AchPay.sln --no-build
```

## Run Locally

```powershell
# Generate a local dev-only 256-bit AES key in memory (never commit keys)
$key = [Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 } | ForEach-Object { [byte]$_ }))
$env:Encryption__ActiveKeyVersion = "v1"
$env:Encryption__Keys = "v1:$key"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project src/AchPay.Api/AchPay.Api.csproj
```
