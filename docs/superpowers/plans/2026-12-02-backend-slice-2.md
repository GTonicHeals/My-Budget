# Backend Slice 2 (Recurring Transactions) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Recurring transactions: `/api/recurring*`, generation of due occurrences (on read and by a daily background pass), real `/api/budget/upcoming-bills`, and `upcomingIncomeMinor` on the budget month.

**Architecture:** Port, not rewrite (ADR-0001). Each task copies the relevant code from the private source app (its path is given in the dispatch as `SOURCE`; never write that path into this repo), trims it, and renames the source app's root namespace to `MyBudget`. It builds on slice 1's `server/` code: endpoint files under `Api/Endpoints/`, `BudgetAccess`, `Money.TryToMinor`, `AntiforgeryFilter` (per endpoint), and the `ApiTestHost` test infrastructure.

**Tech Stack:** .NET 10, EF Core 10 + SQLite, xUnit + FluentAssertions 7.x, as in slice 1.

**Spec:** GitHub issue #2 (`gh issue view 2`), plus `GLOSSARY.md` and `docs/adr/0001-backend-ported-from-private-app.md`.

## Global Constraints

- Public repo: no personal details in any committed file. That includes names, emails, local paths (including `SOURCE`), connection strings, secrets, real data, private docs, and the source app's name. Check every ported file before committing.
- The API contract is frozen: `src/api/types.ts` (`RecurrenceFrequency`, `RecurringItem`, `RecurringSavingsOption`, `RecurringDebtOption`, `RecurringState`, `SaveRecurringInput`, `UpcomingBill`, `BudgetMonth.upcomingIncomeMinor`), the recurring calls in `src/api/queries.ts`, and the MSW handlers in `src/test/` are the spec.
- `/api` rules as in slice 1: cookie auth (401, never a redirect), userId from claims, `.AddEndpointFilter<AntiforgeryFilter>()` on every non-GET, and errors as 400 ProblemDetails with `detail`.
- Recurring items belong to the caller's own budget only. A recurring item stores no `ownerId`, and sharing is slice 4.
- **Savings-goal and debt allocations are deferred to slice 3.**
  - No allocation columns or foreign keys in this slice's schema.
  - A request with a non-null `savingsAccountId` → 400 "That savings goal isn't available." A non-null `debtId` → 400 "That debt isn't available." Nothing is saved in either case.
  - Responses return the allocation fields as `null`. `RecurringState.savingsOptions` and `.debtOptions` are `[]`.
- Generated occurrences are ordinary **Transactions** (Standard type) in the recurring item's category, dated on the occurrence date.
- "Today" is the UTC date from the injected `TimeProvider`, consistent with slice 1 (issue #6 tracks per-user time zones).
- Amounts: dollars in, through `Money.TryToMinor`; must be > 0.
- New schema: **one** new EF migration `AddRecurringTransactions`. Deleting a user cascades to their recurring items. A category with recurring items cannot be deleted (Restrict), matching transactions.
- Tests: real SQLite in-memory, never the EF InMemory provider. Use GLOSSARY vocabulary.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Double generation.** Calling `GET /api/recurring` (or the background pass) twice on the same day must not create duplicate transactions. Concurrent passes are possible: the background pass and a GET at the same moment. Tested in Task 1 (sequential) and Task 3 (pass + read).
2. **Month-end schedules.** A Monthly item starting Jan 31 must produce Feb 28 (or 29), then Mar 31, not drift to the 28th. Annual Feb 29 → Feb 28 in non-leap years. Pin the source's `Advance` behaviour with tests in Task 1.
3. **Re-activating a long-paused item.** Catch-up is capped at the source's `MaxCatchUpPerProfile`. Task 1 pins what happens when an item paused for months is toggled back on: either it backfills up to the cap or it skips to the next future date, whichever the source does. The report must state which.
4. **Allocation fields sent by an older or different client.** A non-null savings or debt id → 400 with nothing saved. Null or absent fields are accepted. Tested in Task 2.
5. **Upcoming bills window.** Only active **expense** items appear, with next occurrences inside the `days` window the frontend sends (`src/api/queries.ts`), sorted by date. Income items feed `upcomingIncomeMinor` for the viewed month only. Tested in Tasks 2 and 3.

---

### Task 1: Recurring domain, migration, service (CRUD + generation)

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Domain/RecurringTransaction.cs` (with the `RecurrenceFrequency` enum and `Advance`), `server/MyBudget.Api/Features/Budgeting/Services/{RecurringTransactionService,RecurringTransactionException}.cs`, `server/MyBudget.Api/Features/Budgeting/Dtos/{RecurringTransactionInput,UpcomingBillDto}.cs`, `server/MyBudget.Api/Data/Migrations/*_AddRecurringTransactions.*` (generated)
- Modify: `server/MyBudget.Api/Data/AppDbContext.cs`, `server/MyBudget.Api/Program.cs` (DI)
- Test: port `RecurringTransactionTests` (own-budget cases, minus savings/debt/joint). New: `server/MyBudget.Tests/Budgeting/RecurringScheduleTests.cs`

**Interfaces:**
- Produces:
  - `RecurringTransaction` entity: the source's fields minus `SavingsAccountId`, `SavingsAllocation*`, `DebtId`, `DebtAllocationAmountMinor`, `ImportedVia*`, `ImportedFrom*` and their navigations. Keep `CreatedByUserId` (nullable, SetNull), as `Transaction` does.
  - `static DateOnly RecurringTransaction.Advance(DateOnly, RecurrenceFrequency)`.
  - `RecurringTransactionService(IDbContextFactory<AppDbContext>, TimeProvider)` with: `GetAllAsync(userId)`, `GetUpcomingBillsAsync(userId, int days)`, `AddAsync(userId, RecurringTransactionInput)`, `UpdateAsync(userId, id, input) → bool`, `SetActiveAsync(userId, id, bool) → bool`, `DeleteAsync(userId, id) → bool`, `GenerateDueForUserAsync(userId) → int` and `GenerateAllDueAsync() → int`. Generation creates Transactions only. The savings and debt branches are removed.
  - `RecurringTransactionInput` has no allocation fields in slice 1–2 shape. The endpoint layer rejects non-null allocation ids before calling the service.

- [ ] **Step 1: Port the service tests** and write `RecurringScheduleTests`:
  - `Monthly_from_Jan_31_keeps_month_end`: Jan 31 → Feb 28 (2027) → Mar 31.
  - `Annual_Feb_29_in_non_leap_year` (pin the source's result).
  - `BiWeekly_advances_14_days`, `Weekly_advances_7_days`.
  - `Generation_is_idempotent_within_a_day`: two `GenerateDueForUserAsync` calls → one transaction per due occurrence.
  - `Catch_up_is_capped`: an item 2 years overdue on a weekly schedule creates exactly `MaxCatchUpPerProfile` transactions.
  - `Reactivated_item_behaviour_is_pinned`: pause, move the clock forward 3 months, re-activate, generate. Assert the source's behaviour and name it in the test.
  - `Inactive_items_do_not_generate`.
  - `Other_users_items_never_generate_into_my_ledger`.
  - Run → fail.
- [ ] **Step 2: Port the entity, AppDbContext configuration and service.** Generate the migration: `dotnet ef migrations add AddRecurringTransactions --project server/MyBudget.Api --output-dir Data/Migrations`. Exactly one new migration.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass. Also assert the cascade: `Deleting_user_cascades_recurring_items` (extend slice 1's `SchemaTests`).
- [ ] **Step 4: Commit** `feat(server): recurring transactions domain, migration and service`.

### Task 2: Recurring API and upcoming bills

**Files:**
- Create: `server/MyBudget.Api/Api/Endpoints/RecurringEndpoints.cs`
- Modify: `server/MyBudget.Api/Api/ApiEndpoints.cs` (`MapRecurring(api)`), `server/MyBudget.Api/Api/Endpoints/BudgetEndpoints.cs` (`/budget/upcoming-bills`), `server/MyBudget.Api/Api/Contracts/BudgetingContracts.cs`
- Test: `server/MyBudget.Tests/Api/RecurringApiTests.cs`, plus additions to `BudgetApiTests`

**Interfaces:**
- Consumes: Task 1's service.
- Produces:
  - `GET /api/recurring` → `RecurringState`. It calls `GenerateDueForUserAsync` first, as the source does.
  - `POST /api/recurring`, `PUT /api/recurring/{id}`, `POST /api/recurring/{id}/toggle`, `DELETE /api/recurring/{id}` → 204, or 404 for missing or another user's id.
  - Create also generates immediately when the start date is today or in the past, as in the source.
  - `GET /api/budget/upcoming-bills?days=` → `UpcomingBill[]` from `GetUpcomingBillsAsync`. Use the source's default and clamp for `days`.

- [ ] **Step 1: Write `RecurringApiTests`:**
  - `State_json_matches_contract`: `items,savingsOptions,debtOptions`. Each item has exactly the `RecurringItem` fields, `frequency` is a string, allocation fields are null, and options are `[]`.
  - `Create_then_list_round_trips` (dollars → minor).
  - `Create_with_savings_goal_is_400_and_saves_nothing` and `Create_with_debt_is_400_and_saves_nothing`.
  - `Create_with_sub_cent_or_non_positive_amount_is_400`.
  - `Create_in_another_users_category_is_400`.
  - `Toggle_update_delete_on_another_users_item_is_404_and_changes_nothing`.
  - `Mutations_without_csrf_are_rejected` (all four).
  - `Get_generates_due_occurrences_once`: create an item starting today → one transaction. GET twice → still one.
- [ ] **Step 2: Add to `BudgetApiTests`:**
  - `Upcoming_bills_lists_active_expense_items_in_window_sorted` (an income item, a paused item and an item outside the window are all absent).
  - `Upcoming_bills_json_matches_contract` (`name,category,date,amountMinor`, `date` as yyyy-MM-dd).
- [ ] **Step 3: Port the endpoints.** Run → pass.
- [ ] **Step 4: Commit** `feat(server): recurring API and upcoming bills`.

### Task 3: Background generator and upcoming income

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Services/RecurringTransactionGenerator.cs`
- Modify: `server/MyBudget.Api/Program.cs` (`AddHostedService`), `server/MyBudget.Api/Features/Budgeting/Services/BudgetMonthService.cs` (`upcomingIncomeMinor`), `server/MyBudget.Tests/Infrastructure/ApiTestHost.cs` (hosted generator disabled in tests unless asked)
- Test: `server/MyBudget.Tests/Budgeting/RecurringGeneratorTests.cs`, plus additions to `BudgetMonthServiceTests`

**Interfaces:**
- Consumes: `RecurringTransactionService.GenerateAllDueAsync`.
- Produces:
  - `RecurringTransactionGenerator : BackgroundService`, ported. It uses the source's startup delay and 24-hour interval, and makes one pass per tick in a fresh scope.
  - A failure in one pass is logged and does not stop the loop.
  - An internal `Task<int> RunOnceAsync(CancellationToken)` lets tests call one pass directly.
  - `BudgetMonth.upcomingIncomeMinor` = the sum of remaining occurrences of active **income** items between today and month end, but only when viewing the current month. Port this from the source's `BudgetMonthService`. Other months get 0, unless the source differs; if it does, pin the source.

- [ ] **Step 1: Write the tests:**
  - `RunOnce_generates_due_items_across_users`.
  - `RunOnce_then_user_read_does_not_duplicate`.
  - `Pass_failure_is_logged_and_next_tick_runs` (inject a failing scope or service once).
  - `Upcoming_income_counts_remaining_income_occurrences_this_month` (`FixedTimeProvider` mid-month, a weekly income item → the expected count × amount).
  - `Upcoming_income_is_zero_for_other_months`.
  - Run → fail.
- [ ] **Step 2: Port the generator and the upcoming-income calculation.** Register the hosted service. `ApiTestHost` removes it by default, so tests aren't racing a background pass.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): daily recurring generator and upcoming income`.
