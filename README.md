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
| `POST` | `/api/ach-payments` | Originate an ACH Record Type `6` payment with up to `9,999` ordered Record Type `7` (`05`) addenda. Accepts `Idempotency-Key` header and/or body `idempotencyKey` (must match if both supplied). Returns `201 Created` on initial create, `200 OK` on identical payload replay, and `409 Conflict` on mismatched payload reuse. Derives 2-digit NACHA `transactionCode` (`22`/`23`/`27`/`28`/`32`/`33`/`37`/`38`), validates `amountCents` (`1..9,999,999,999` `LIVE`, `0` `PRENOTE`), and enforces batch template `serviceClassCode` compatibility (`220` credit-only, `225` debit-only, `200` mixed). Uses a single SQL Server transaction with savepoints (`CreateSavepointAsync` / `RollbackToSavepointAsync`) so payment, addenda, initial state history, and the PII-free `PAYMENT_SUBMITTED` outbox event commit atomically. |
| `GET` | `/api/ach-payments` | Keyset-paginated list (`status`, `paymentDirection`, `entryType`, `achBatchHeaderTemplateId`, `sameDay`, `effectiveEntryDateFrom`, `effectiveEntryDateTo`, `pageSize`, `cursor`, `direction=asc\|desc`) of active client-owned payments. Rejects `accountTokenId` / `account_token_id` in query strings (`422 ACCOUNT_TOKEN_ID_IN_QUERY_NOT_ALLOWED`). |
| `GET` | `/api/ach-payments/{paymentId}` | Retrieve an active client-owned payment including ordered addenda (`404` otherwise). |
| `GET` | `/api/ach-payments/{paymentId}/history` | Retrieve the ordered append-only lifecycle state history for a client-owned payment (`404` otherwise). |
| `POST` | `/api/ach-payments/{paymentId}/cancel` | Cancel a `PENDING` payment with optional `{ "reason": "..." }` body, recording UTC `CanceledAt`, append-only history, and a `PAYMENT_CANCELED` outbox event atomically. Returns `409 Conflict` for non-`PENDING` payments or concurrent state changes. |

- Lifecycle transitions are enforced optimistically via `IAchPaymentStateMachine` (`PENDING` -> `BATCHED` -> `FILE_GENERATED` -> `TRANSMITTED` -> `SETTLED`/`RETURNED`/`FAILED`; `PENDING` -> `CANCELED`; `SETTLED` -> `RETURNED`; `RETURNED`/`CANCELED`/`FAILED` are terminal).
- `PUT`, `PATCH`, and `DELETE` return `405 Method Not Allowed` (RFC 9457 `application/problem+json`).
- Outbox payloads never include plaintext account numbers, routing numbers, or `accountTokenId`.

## Database Migrations (`Development`, `QA`, `Production`)

Checked-in idempotent SQL scripts live under `src/AchPay.Repository/Migrations/Scripts/`:
- `0001_InitialPersistenceFoundation.sql` — `SeqAchTraceNumber`, `AchDistributedLock`, `AchOutboxEvent`.
- `0002_AddAccountTokensAndHeaderTemplates.sql` — `AchAccountToken`, `AchFileHeaderTemplate`, `AchBatchHeaderTemplate`.
- `0003_AddAchPaymentsAndStateHistory.sql` — `AchPayment`, `AchPaymentAddenda`, `AchPaymentStateHistory`.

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
