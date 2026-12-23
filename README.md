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

## Database Migrations (`Development`, `QA`, `Production`)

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
