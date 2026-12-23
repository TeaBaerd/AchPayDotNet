---
trigger: always_on
---

# AchPay Architecture & Engineering Conventions

Follow these conventions for all code, schema, test, and documentation changes in `AchPay`.

## Tech Stack & 4-Project .NET 10 Architecture
- .NET 10 LTS (`net10.0`), ASP.NET Core 10, EF Core 10 (upcoming), SQL Server, nullable enabled, `latest-recommended` analyzers, warnings as errors.
- Classic solution `AchPay.sln` with strict layer separation:
  - `src/AchPay.Abstractions`: Cross-layer interfaces, domain enums, pagination contracts, exceptions, and strictly data-only immutable C# `record` types. Zero ASP.NET Core or EF Core dependencies.
  - `src/AchPay.Logic`: Business logic services, NACHA 94-character generator/parser/validator, Federal Reserve banking calendar, unified `IAeadEncryptionService` (`AesGcm`), pluggable ODFI transports, and signed webhook delivery. Depends only on `AchPay.Abstractions` (never EF Core entities, `DbContext`, or ASP.NET Core HTTP types).
  - `src/AchPay.Repository`: EF Core 10 `DbContext`, encapsulated entities with explicit `IEntityTypeConfiguration<T>` mappings to `dbo.*`, `AsNoTracking()` read defaults, versioned SQL Server migrations, native SQL `SEQUENCE` objects, `sp_getapplock` advisory locking, and repository adapters implementing `AchPay.Abstractions` contracts.
  - `src/AchPay.Api`: ASP.NET Core 10 Web API, standalone DTO records, OAuth2 JWT Bearer auth with centralized `ICurrentClientAccessor` and `AdminPolicy` (`achpay.admin`), RFC 9457 `ProblemDetails` via `IExceptionHandler`, `RateLimiter`, request body size limits, `BackgroundService` dispatchers, OpenTelemetry observability, and native .NET 10 OpenAPI.
- Test projects under `tests/`:
  - `AchPay.Logic.Tests`: xUnit unit tests for business logic, crypto, calendar, NACHA rules, and validators.
  - `AchPay.Repository.Tests`: xUnit architecture boundary checks and SQL Server Testcontainers integration tests for migrations, constraints, UTC offsets, soft-delete filters, and concurrency.
  - `AchPay.Api.Tests`: xUnit `WebApplicationFactory<Program>` tests covering auth (`401`/`403`/`AdminPolicy`), RFC 9457 error redaction, rate limiting (`429`), request size caps (`413`), and startup validation.
  - `AchPay.EndToEnd.Tests`: Full lifecycle end-to-end tests backed by real SQL Server (Testcontainers) once repository slices land.

## Naming & Code Structure
- Use idiomatic C# interface names with the `I` prefix (e.g., `IAeadEncryptionService`, `IKeyRingProvider`, `ICurrentClientAccessor`).
- Use constructor injection everywhere (no service-locator anti-patterns).
- Define API request/response DTOs as standalone sealed `record` types in `AchPay.Api.Dtos` (never nested inside controllers).
- Keep data carrier `record` types (DTOs, inputs, records, results, `AeadContext`, `EncryptedPayload`, `BusinessRuleViolation`) strictly data-only — no business logic or `ToString()` overrides that could log PII. Never log sensitive record instances directly.
- Keep EF Core entity classes encapsulated inside `AchPay.Repository` (never expose entities from `AchPay.Abstractions`, `AchPay.Logic`, or `AchPay.Api`).
- Use `TimeProvider` injected via DI for all clocks and always represent timestamps in UTC as `DateTimeOffset` (`timeProvider.GetUtcNow()`).

## Security, Auth & Financial Data Protection
- All endpoints require OAuth2 JWT Bearer authentication except `/api/status` and `/health/**`.
- Always enforce client identity through centralized `ICurrentClientAccessor` and the authorization fallback policy (`ValidClientIdRequirement`): `clientId` must be present, non-whitespace, and `<= 50` characters, otherwise return `403 Forbidden`. Never trust client-supplied `CreatedBy`, `UpdatedBy`, or `RemovedBy`.
- Gate privileged cross-client/admin operations with the named `AdminPolicy` (`achpay.admin` scope or role).
- Enforce client ownership (`CreatedBy == clientId`) on client-scoped resources for reads, lists, deletes, and parent-reference lookups; return `404 Not Found` for missing, soft-deleted, or another client's resources.
- Return RFC 9457 `ProblemDetails` (`application/problem+json`) via `IExceptionHandler` for all errors. Never leak plaintext account numbers, rejected field values, raw request bodies, ciphertext, or key material in HTTP responses or logs.
- Use `[LoggerMessage]` structured logging for exception and security events; never log `ex.Message` for `JsonException`, `BadHttpRequestException`, `AeadEncryptionException`, `CryptographicException`, or unhandled exceptions.
- Never place sensitive tokens or account numbers in URL paths, query strings, or logs.
- Never commit secrets, PATs, passwords, or real encryption keys to source control. `.agents/plugins/` is gitignored for local plugin configs.

## Cryptography
- Encrypt all sensitive at-rest values (account numbers, generated NACHA payloads, NOC corrected data, webhook signing secrets) solely through the unified `IAeadEncryptionService` (`System.Security.Cryptography.AesGcm`, 12-byte random nonce, 128-bit tag, versioned keyring, domain-separated AAD).
- Do not duplicate AES-GCM cipher implementations.
- Zero plaintext key/DEK and temporary plaintext buffers deterministically (`CryptographicOperations.ZeroMemory`).
- Fail fast on startup via `EncryptionStartupValidator` if keyring configuration is invalid.

## Database, Audit Timestamps & Soft Deletes
- Map all tables explicitly to `dbo.*` using `IEntityTypeConfiguration<T>` with versioned SQL Server migrations (no runtime auto-DDL in production).
- Standardize UTC `DATETIMEOFFSET(7)` audit and soft-delete columns consistently across all tables: `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `RemovedAt`, `RemovedBy`.
- Use soft deletes (`RemovedAt` + `RemovedBy`) rather than hard deletes and filter active rows (`RemovedAt IS NULL`) in every read, list, update, and parent-lookup query.
- Keep ACH templates and generated files immutable after creation (`405 Method Not Allowed` on `PUT`/`PATCH`).

## Verification & Documentation
- Run `dotnet build AchPay.sln` and `dotnet test AchPay.sln` before considering work complete (zero warnings, zero errors).
- Keep `README.md` updated whenever endpoints, configuration/environment variables, project layout, or domain rules change.
