# Backend Slice 5 (Extras: Reports, Vault, Changelog, Bug Reports) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Serve the last four API areas the frontend already calls:
- `/api/reports`: spending analysis.
- `/api/vault*`: the encrypted account-number vault.
- `/api/changelog` and `/api/money/whats-new*`: release history and the launch card.
- `/api/bugreports*`: bug reports stored in this app's own database.

**Architecture:** Port, don't rewrite (ADR-0001).
- The dispatch gives the private source app's path as `SOURCE`. Never write that path into this repo.
- Source locations:
  - Reports: `SOURCE/Features/Budgeting/{Services/SpendingAnalysisService.cs, Services/SpendingInsightRules.cs, Dtos/SpendingAnalysis.cs}`, `BudgetingService.GetMicroHabitsAsync`, and `MapReports` in `SOURCE/Api/Endpoints/ApiEndpoints.Budgeting.cs`.
  - Vault: `SOURCE/Features/Vault/**` and `SOURCE/Security/{IFieldProtector,DataProtectionFieldProtector}.cs`, plus the converters in `SOURCE/Data/ApplicationDbContext.cs` and `MapVault` in `ApiEndpoints.Money.cs`.
  - Changelog: `SOURCE/Features/Versioning/MoneyWhatsNewService.cs` and `MapChangelog` / `BuildChangelogResponse` in `SOURCE/Api/ApiEndpoints.cs`.
  - Bug reports: `SOURCE/Features/BugReports/**` and `MapBugReports` in `ApiEndpoints.Money.cs`.

**Design decisions** (issue #5 design round, decided by the maintainer):
1. **Reports:** port as-is.
2. **Vault keys:** stay in `App_Data/keys`, which slice 1 already configures. The README gains one sentence: losing `App_Data/keys` makes every vault entry unreadable.
3. **Bug reports:** stored locally. Each user sees and deletes only their own. Nothing is sent off the server.
4. **Changelog:** comes from a JSON file in this repo (this repo's own history), embedded in the server assembly. It is not the source's C# `AppChangelog` data, which is the private app's history.

**Tech Stack:** .NET 10, EF Core 10 + SQLite, ASP.NET Core Data Protection, xUnit + FluentAssertions 7.x.

**Spec:** GitHub issue #5 (`gh issue view 5 --comments`; the decisions are in the comment), plus `GLOSSARY.md` and `docs/adr/0001-backend-ported-from-private-app.md`.

## Global Constraints

- **Public repo.** No personal details in any committed file: names, emails, local paths (including `SOURCE`), secrets, real data, or the source app's name. The changelog JSON holds only this repo's own history. No release notes come from the source.
- **The API contract is frozen.** These are the spec:
  - `src/api/types.ts`: `SpendingAnalysis` and its parts, `VaultEntry`, `VaultInput`, `Changelog*`, `ChangeKind`, `MoneyWhatsNew`, `BugReport`, `BugReportInput`, `BugSeverity`, `BugStatus`.
  - The query modules `src/api/queries.ts` (`useReports`), `src/api/vaultQueries.ts` and `src/api/supportQueries.ts`: paths, verbs and bodies.
  - The MSW fixtures in `src/test/fixtures*`.
  - Enums are serialized as strings.
- **`/api` rules as before:**
  - Cookie auth: 401, never a redirect.
  - userId comes from the claims, never from the body.
  - `.AddEndpointFilter<AntiforgeryFilter>()` on every non-GET.
  - Errors use the source's status and `detail` text.
  - Another user's vault entry or bug report id returns 404 and changes nothing.
- **Today** means slice 1's UTC date from `TimeProvider`, never `DateTime.Today` or `GetLocalNow`.
- **Joint routing:** reports read the caller's ledger (`JointLedger` / `IJointBudgetResolver.GetLedgerUserIdAsync`, the same way slice 4 does). The vault and bug reports are always personal.
- **Vault secrets:**
  - `AccountNumber`, `ContractNumber` and `Notes` are stored only as Data Protection ciphertext.
  - They are never logged.
  - An entry whose ciphertext can't be decrypted comes back with `locked: true` and blank secret fields. It must never cause a 500.
- **Schema:** exactly **one** new EF migration, `AddExtras`, made in Task 2. It adds:
  - the `UtilityAccounts` table;
  - the `BugReports` table;
  - `AspNetUsers.LastSeenMoneyVersion`.

  Deleting a user cascades both tables.
- **Tests:**
  - Real SQLite in-memory, never the EF InMemory provider.
  - Port the source tests named in each task, minus game, social and personalization cases.
  - Use GLOSSARY vocabulary.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Verify every edit to an existing (CRLF) file with `git diff` before committing.

## Review Focus

1. **Vault plaintext never reaches the database or the logs.** Read the raw column with SQL and assert it is not the plaintext. A key ring with no keys (a lost key) gives `locked: true`, not a 500. Owned by Task 2.
2. **Foreign ids are refused and change nothing.** Test PUT and DELETE on `/vault/{id}` and DELETE on `/bugreports/{id}` with another user's id: each returns 404 and the row is unchanged. `GET /reports` never includes a stranger's transactions. Owned by Tasks 1, 2 and 4.
3. **Reports with no data.** A brand-new user, and a user with only income, both get a 200 with zeroed sections, never a divide-by-zero or a 500. `months` is clamped to 3–12, with a default of 6. Owned by Task 1.
4. **The changelog file is valid and honest.**
   - It parses at startup.
   - Versions are unique and newest first.
   - `currentVersion` is the newest released (not unreleased) entry.
   - The file contains no source-app wording, which is checked by a test that scans for the banned words in the Global Constraints.

   Owned by Task 3.
5. **Bug report input limits.** Title and description are required (400 with the source's text). Length caps follow the source. `appVersion` is stamped by the server from the changelog's current version and never taken from the body. Owned by Task 4.

---

### Task 1: Spending reports

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Budgeting/Services/SpendingAnalysisService.cs`
  - `server/MyBudget.Api/Features/Budgeting/Services/SpendingInsightRules.cs`
  - `server/MyBudget.Api/Features/Budgeting/Dtos/SpendingAnalysis.cs`
  - `server/MyBudget.Api/Api/Endpoints/ReportsEndpoints.cs`
- Modify:
  - `BudgetingService.cs`: add `GetMicroHabitsAsync`, ported.
  - `Program.cs`: register the service and map the endpoints.
- Test: port `Budgeting/SpendingAnalysisServiceTests.cs`, and add `Api/ReportsApiTests.cs`.

**Interfaces:**
- Consumes: `IJointBudgetResolver.GetLedgerUserIdAsync` (slice 4), `RecurringTransactionService.GetAllAsync` (slice 2) and `TimeProvider`.
- Produces: `GET /reports?months=` returns `SpendingAnalysis`, exactly as typed in `src/api/types.ts`.

- [ ] **Step 1: Write tests:**
  - Port the service tests.
  - API tests:
    - `Reports_requires_auth` (401).
    - `Months_is_clamped` (2→3, 20→12, missing→6).
    - `Empty_user_gets_zeroed_report` (Review Focus 3).
    - `Income_only_user_gets_200`.
    - `Stranger_transactions_never_appear`.
    - `Joint_partner_reads_joint_ledger`, seeded with `JointSeed`.
    - `Subscriptions_normalise_to_monthly`: weekly 1000 → 4333, bi-weekly 1000 → 2167, annually 1200 → 100.
  - Run → fail.
- [ ] **Step 2: Port.** Use the UTC today from `TimeProvider` for `asOf`.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): spending reports`.

### Task 2: Account-number vault (and the slice's migration)

**Files:**
- Create:
  - `server/MyBudget.Api/Security/IFieldProtector.cs` and `DataProtectionFieldProtector.cs`, ported with the `Unreadable` sentinel.
  - `Features/Vault/{Domain/UtilityAccount.cs, Dtos/UtilityAccountInput.cs, Services/UtilityAccountService.cs}`. Skip the Blazor-only `VaultFormModel`.
  - `Features/BugReports/Domain/BugReport.cs`, the entity and enums only, so that this one migration covers the slice.
  - `Api/Endpoints/VaultEndpoints.cs`
  - `Api/Contracts/VaultContracts.cs`
  - Migration `AddExtras`.
- Modify:
  - `AppDbContext`: inject `IFieldProtector` as the source does, and add the encrypted-column converters. Add `DbSet<UtilityAccount>` and `DbSet<BugReport>`, with cascade-on-user-delete.
  - `AppUser`: add `LastSeenMoneyVersion`.
  - `Program.cs`: register the protector as a singleton.
  - The test infrastructure: give the DbContext a protector.
  - `README.md`: one sentence next to the existing backup note, saying that losing `App_Data/keys` makes every vault entry unreadable.
- Test: port `Vault/FieldEncryptionTests.cs` and `Vault/UtilityAccountServiceTests.cs`, and add `Api/VaultApiTests.cs`. Extend `SchemaTests` with the user-delete cascade test.

**Interfaces:**
- Produces:
  - `/vault`: GET, POST, PUT `/{id}` and DELETE `/{id}`, with the source's 400 text "Provider, label, and account number are required.".
  - `BugReport`, `BugReportSeverity` and `BugReportStatus` in `MyBudget.Features.BugReports.Domain`, used by Task 4.
  - `AppUser.LastSeenMoneyVersion`, used by Task 3.

- [ ] **Step 1: Write tests:**
  - Port the service tests.
  - API and Review Focus tests:
    - `Ciphertext_at_rest`: raw SQL on `UtilityAccounts.AccountNumber` does not equal or contain the plaintext.
    - `Lost_key_returns_locked_entry_not_500`.
    - `Foreign_vault_id_put_and_delete_are_404_and_unchanged`.
    - `Missing_required_fields_is_400`.
    - `Vault_requires_auth_and_antiforgery`.
    - `Deleting_user_cascades_vault_and_bug_reports`.
  - Run → fail.
- [ ] **Step 2: Port and add the migration** with `dotnet ef migrations add AddExtras`.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): encrypted account-number vault`.

### Task 3: Changelog and What's new

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Versioning/changelog.json`, an embedded resource.
  - `Features/Versioning/AppChangelog.cs`, which loads the JSON once and exposes `Releases`, `CurrentVersion` and `CurrentMoneyVersion` with the source's derivation rules.
  - `Features/Versioning/MoneyWhatsNewService.cs`, ported, comparing on `major.minor`.
  - `Api/Endpoints/ChangelogEndpoints.cs`
  - `Api/Contracts/ChangelogContracts.cs`
- Test: port `Versioning/ChangelogApiTests.cs`, `ChangelogDataTests.cs` and `MoneyWhatsNewServiceTests.cs`, adjusted to this repo's data.

**changelog.json content** (this repo's own history, newest first):
- **0.5.0** (unreleased): reports, vault, changelog, bug reports.
- **0.4.0** (2026-12-02): sharing, meaning family, joint budgets and notifications.
- **0.3.0** (2026-12-02): savings goals, debts and Checking.
- **0.2.0** (2026-12-02): recurring transactions.
- **0.1.0** (2026-12-02): the foundation, meaning accounts, categories, budgets, transactions and carry-over.

Each release has `moneyVersion` equal to its `major.minor`. Write one or two `highlights` per release. Change kinds are only `Added`, `Changed`, `Fixed` or `Removed`. Wording is plain and user-facing, written from this list and `git log` of this repo, never from the source.

**Interfaces:**
- Produces:
  - `GET /changelog` returns `ChangelogResponse`.
  - `GET /money/whats-new` returns `{ currentVersion, seen }`.
  - `POST /money/whats-new/seen` returns 204. It ignores the body and always stamps the server's current money version. It uses antiforgery.
  - `AppChangelog.CurrentVersion`, used by Task 4.

- [ ] **Step 1: Write tests:**
  - Port the tests.
  - Review Focus 4:
    - `Changelog_json_parses_and_versions_are_unique_newest_first`.
    - `Current_version_is_newest_released`.
    - `Changelog_contains_no_private_wording`. It scans the JSON for the source app's name (the dispatch gives the exact strings) and for `@`. Store only a hash or a split form of the banned name in the test, so the test file itself doesn't contain the name.
    - `Seen_is_per_user`.
    - `Seen_body_is_ignored`.
  - Run → fail.
- [ ] **Step 2: Port and write `changelog.json`.**
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` and `npm test` → all pass.
- [ ] **Step 4: Commit** `feat(server): changelog and what's new`.

### Task 4: Bug reports

**Files:**
- Create:
  - `Features/BugReports/{Dtos/BugReportInput.cs, Services/BugReportService.cs}`, ported (the entity already exists from Task 2).
  - `Api/Endpoints/BugReportEndpoints.cs`
  - `Api/Contracts/BugReportContracts.cs`
- Modify: `Program.cs`.
- Test: port `BugReports/BugReportServiceTests.cs`, and add `Api/BugReportsApiTests.cs`.

**Interfaces:**
- Consumes: `AppChangelog.CurrentVersion` (Task 3).
- Produces: `/bugreports`:
  - GET lists mine, newest first as in the source.
  - POST returns `BugReport`. A missing title or description is a 400 with "Title and description are required.". An `ArgumentException` from the service is a 400 with its message.
  - DELETE `/{id}` returns 204, or 404 when the id isn't mine.

- [ ] **Step 1: Write tests:**
  - Port the service tests.
  - API tests:
    - `List_shows_only_mine`.
    - `Foreign_delete_is_404_and_unchanged`.
    - `Missing_title_is_400`.
    - `Over_length_is_400`, at the source caps.
    - `App_version_is_server_stamped`: posting a body with an `appVersion` field is ignored, and the saved report carries `AppChangelog.CurrentVersion`.
    - `Status_is_Open_on_create_and_not_settable`.
  - Run → fail.
- [ ] **Step 2: Port.**
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` and `npm test` → all pass.
- [ ] **Step 4: Commit** `feat(server): bug reports`.
