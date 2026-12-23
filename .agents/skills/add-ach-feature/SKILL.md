---
name: add-ach-feature
description: >-
  Use this skill whenever adding a new ACH resource, domain entity, or REST API
  endpoint in AchPay. Guides a clean vertical-slice implementation across
  AchPay.Abstractions, AchPay.Repository, AchPay.Logic, AchPay.Api, tests, and
  README.md.
---

# Add ACH Feature (4-Project .NET 10 Vertical Slice)

Follow this checklist whenever introducing a new API resource, endpoint, or
persisted domain entity in `AchPay`.

## Steps

### 1. Confirm Domain and Security Requirements
- Endpoint paths, HTTP methods, status codes (`201`, `200`, `204`, `404`, `405`, `409`, `422`).
- Immutability (`405` on `PUT`/`PATCH`) and soft-delete expectations.
- Client ownership (`CreatedBy == clientId`, `404` on inaccessible/cross-client IDs).
- Admin-only operations gated by `AdminPolicy` (`achpay.admin`).
- Exact NACHA field lengths, US-ASCII rules, and sensitive-field handling (never
  place account tokens/numbers in URLs, query strings, or logs).

### 2. Define Contracts in `AchPay.Abstractions`
- Add interfaces (`I*`), enums, exceptions, and strictly data-only immutable
  `record` types. Keep zero ASP.NET Core or EF Core dependencies.

### 3. Implement Repositories & Migrations in `AchPay.Repository`
- Add encapsulated EF Core entity with explicit `IEntityTypeConfiguration<T>`
  mapped to `dbo.*` and uniform UTC `DATETIMEOFFSET(7)` audit columns
  (`CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `RemovedAt`, `RemovedBy`).
- Add a versioned SQL Server migration (no runtime auto-DDL in production).
- Default reads to `AsNoTracking()` and filter active rows (`RemovedAt IS NULL`).
- Validate migrations, constraints, UTC offsets, soft deletes, and concurrency
  with SQL Server Testcontainers in `AchPay.Repository.Tests`.

### 4. Implement Logic & Tests in `AchPay.Logic`
- Implement business services depending only on `AchPay.Abstractions` contracts
  and `TimeProvider`.
- Encrypt any sensitive fields via `IAeadEncryptionService` with a dedicated
  `AeadDomains` constant and entity-scoped `AeadContext`.
- Add xUnit tests in `AchPay.Logic.Tests`.

### 5. Implement Controller, DTOs & Tests in `AchPay.Api`
- Add standalone sealed `record` DTOs in `AchPay.Api.Dtos`.
- Resolve caller identity exclusively via `ICurrentClientAccessor`.
- Throw domain exceptions handled by `AchPayExceptionHandler` (RFC 9457
  `ProblemDetails` with zero PII leakage).
- Add xUnit tests in `AchPay.Api.Tests` covering `2xx`, `400`, `401`, `403`,
  `404`, `405`, `409`, and `422` as applicable.

### 6. Update Docs & Verify
- Update `README.md` for new endpoints, payloads, or environment variables.
- Run `dotnet build AchPay.sln` and `dotnet test AchPay.sln`.
