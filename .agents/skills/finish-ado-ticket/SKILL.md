---
name: finish-ado-ticket
description: >-
  Use this skill when wrapping up an Azure DevOps (ADO) ticket, preparing a
  branch for review, or opening a pull request in AchPay. Runs the full .NET
  test suite, audits diff and docs, pushes the ticket branch, opens a PR, and
  asks before mutating ADO.
---

# Finish ADO Ticket

Follow this procedure when completing work on an ADO ticket branch and opening
a pull request.

## Steps

### 1. Confirm Branch and Ticket Context
- Run `git branch --show-current` and verify it is not `main` or `master`.
- Extract the ADO ticket ID from `teabaerd-<ticket-id>-<short-slug>` if present.

### 2. Run Full Build and Tests
- From the repository root, run:
  ```powershell
  dotnet build AchPay.sln --no-restore
  dotnet test AchPay.sln --no-build
  ```
- Confirm zero warnings, zero errors, and every test passes.

### 3. Review Diff and Documentation
- Inspect `git status --short`, `git log <base-branch>..HEAD --oneline`, and
  `git diff <base-branch>...HEAD`.
- Apply the `review-achpay-changes` skill checklist.
- Verify no secrets, PATs, keys, or `.agents/plugins/` files are tracked.
- Verify `README.md` reflects any new endpoints, config/env vars, or layout changes.

### 4. Commit and Push
- Commit any remaining feature-branch changes incrementally at logical milestones per `AGENTS.md`.
- Push with `git push -u origin <current-branch>` (never force-push unless
  explicitly requested).

### 5. Open or Update Pull Request
- Check for an existing PR targeting `<default-branch>` using the configured
  Git hosting MCP tool.
- If none exists, open one with a title of **75 characters or fewer**
  (including any `[ADO #<ticket-id>]` prefix, verified before creation) and a
  body covering changes by project, ADO ticket link, schema/config notes, and
  `dotnet test` results.

### 6. Optional ADO Update
- Ask the user before adding a comment or updating the state on the ADO work
  item. Never mutate ADO without explicit confirmation.
