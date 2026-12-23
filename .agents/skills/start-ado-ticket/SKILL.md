---
name: start-ado-ticket
description: >-
  Use this skill whenever starting work or development on a new Azure DevOps
  (ADO) ticket or work item in AchPay. Verifies a clean working tree, updates
  the default branch when a remote is configured, and creates a ticket branch
  named `teabaerd-<ticket-id>-<short-slug>`.
---

# Start ADO Ticket

Follow this procedure before making any code changes whenever starting work on
a new Azure DevOps (ADO) ticket.

## Steps

### 1. Determine Ticket ID and Branch Name
- Identify the ADO ticket ID (numeric, e.g., `18`) and a concise, lowercase
  kebab-case slug summarizing the work (e.g., `solution-architecture-security-aead`).
- Construct the branch name: `teabaerd-<ticket-id>-<short-slug>`.

### 2. Verify Working Tree Is Clean
- Run `git status --porcelain`.
- If output is non-empty, stop and ask the user how to proceed (commit, stash,
  or discard) before switching branches. Never stash, reset, or discard
  changes without explicit confirmation.

### 3. Detect and Update the Default Branch
- If an `origin` remote is configured:
  - Detect default branch: `git symbolic-ref --short refs/remotes/origin/HEAD`
    (strip `origin/`), or verify `refs/remotes/origin/main` /
    `refs/remotes/origin/master`.
  - Check out `<default-branch>` and run `git pull --ff-only origin <default-branch>`.
  - Stop and report if fast-forward pull fails.
- If no remote is configured, branch from the local default branch (`main` or
  `master`) and note that no remote was found.

### 4. Create the Ticket Branch
- Check whether `teabaerd-<ticket-id>-<short-slug>` already exists via
  `git branch -a --list "*teabaerd-<ticket-id>-<short-slug>"`. If so, ask the
  user before proceeding.
- Run `git checkout -b teabaerd-<ticket-id>-<short-slug>`.

### 5. Verify Setup
- Run `git status -sb` and `git log -n 1 --oneline` and report the base branch,
  base commit hash, and newly created branch name.
