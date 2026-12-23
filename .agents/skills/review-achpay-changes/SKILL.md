---
name: review-achpay-changes
description: >-
  Use this skill whenever reviewing changes, auditing a branch or PR, or
  running a pre-PR security and compliance check in AchPay. Checks .NET 10
  layering, OAuth2 JWT + ICurrentClientAccessor/AdminPolicy, RFC 9457 PII
  redaction, AEAD crypto, UTC DateTimeOffset, soft deletes, and test coverage.
---

# Review AchPay Changes (Pre-PR Security & Domain Audit)

## Steps

### 1. Gather Change Scope
- Run `git status --short` and inspect `git diff` / `git diff --cached` (or
  `git diff <base-branch>...HEAD` on a feature branch).

### 2. Audit Security & Financial Data Protection
- Only `/api/status` and `/health/**` allow anonymous access.
- `ICurrentClientAccessor` + `ValidClientIdRequirement` enforce non-blank
  `clientId <= 50` chars (`403 Forbidden`).
- Privileged cross-client/admin actions require `AdminPolicy` (`achpay.admin`).
- Tenant ownership (`CreatedBy == clientId`) is enforced on reads, lists,
  deletes, and parent lookups (`404` on missing/deleted/cross-client).
- Errors return RFC 9457 `ProblemDetails` (`application/problem+json`) with
  zero leakage of account numbers, rejected values, raw bodies, ciphertext, or
  key material in responses or logs.
- No secrets, PATs, keys, or `.agents/plugins/` files are tracked.

### 3. Audit Cryptography
- All sensitive encryption uses `IAeadEncryptionService` (`AesGcm`, 12-byte
  random nonce, 128-bit tag, domain-separated AAD, versioned keyring).
- No duplicate cipher classes; key and plaintext buffers are zeroed via
  `CryptographicOperations.ZeroMemory`.
- Invalid keyring configuration fails fast on startup.

### 4. Audit Repository Layer, Timestamps & Soft Deletes
- All timestamps use `TimeProvider` and UTC `DateTimeOffset` (`DATETIMEOFFSET(7)`).
- All tables include uniform audit/soft-delete columns (`CreatedAt`,
  `CreatedBy`, `UpdatedAt`, `UpdatedBy`, `RemovedAt`, `RemovedBy`).
- Active-row filters (`RemovedAt IS NULL`) apply to every read, list, update,
  and parent lookup.
- Immutable resources return `405` on `PUT`/`PATCH`.

### 5. Audit Architecture, Tests & Docs
- `AchPay.Abstractions` has zero ASP.NET Core / EF Core references.
- `AchPay.Logic` does not reference `AchPay.Repository` or `AchPay.Api`.
- `AchPay.Repository` does not reference `AchPay.Logic` or `AchPay.Api`.
- Data `record` types contain no logic or `ToString()` overrides.
- `README.md` is updated for new endpoints/env vars/layout.

### 6. Verify & Report
- Run `dotnet build AchPay.sln` and `dotnet test AchPay.sln`.
- Report findings grouped as **Blocker**, **Warning**, and **Nit** with exact
  file paths and line numbers, ending with **Ready for PR** or
  **Changes Requested**.
