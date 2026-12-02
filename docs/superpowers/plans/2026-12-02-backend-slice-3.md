# Backend Slice 3 (Savings Goals, Debts and Checking) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Savings goals, debts and Checking: `/api/savings*`, `/api/debts*`, `/api/accounts*`, transfers between Checking and savings goals, reconcile, and the recurring allocations to savings goals and debts that slice 2 deferred.

**Architecture:** Port, not rewrite (ADR-0001). Copy from the private source app; its path is given in the dispatch as `SOURCE` and must never be written into this repo. Trim and rename the namespace to `MyBudget`. Strip all sharing: member tables, `|| Members.Any(...)` clauses, joint ledgers, `LedgerUserId` and `ImportedVia*`. Every ledger is the caller's own userId. Builds on slices 1–2: `Api/Endpoints/*`, `BudgetAccess`, `Money.TryToMinor`, `AntiforgeryFilter`, `RecurringTransactionService`, and the `ApiTestHost` test infrastructure.

**Tech Stack:** .NET 10, EF Core 10 + SQLite, xUnit + FluentAssertions 7.x.

**Spec:** GitHub issue #3 (`gh issue view 3`), plus `GLOSSARY.md` and `docs/adr/0001-backend-ported-from-private-app.md`.

## Global Constraints

- Public repo: no personal details in any committed file. That includes names, emails, local paths (including `SOURCE`), secrets, real data, private docs, the source app's name, and game wording.
- The API contract is frozen. These are the spec:
  - `src/api/types.ts`: `SavingsAccount`, `TransferDestination`, `ContributionSource`, `SavingsContribution`, `SavingsState`, `GoalInput`, `AdjustGoalInput`, `TransferInput`, `DebtMilestone`, `Debt`, `PaymentSource`, `DebtPayment`, `DebtState`, `DebtInput`, `PaymentInput`, `AccountsState`, `ReconcileInput`, and the Recurring* allocation fields.
  - `src/api/balanceQueries.ts`: the paths and verbs.
  - `src/api/balanceQueries.test.tsx` and `src/test/fixtures.ts`.
- `/api` rules as before: cookie auth (401, never a redirect), userId from claims, `.AddEndpointFilter<AntiforgeryFilter>()` on every non-GET, errors as 400 ProblemDetails with `detail` using the source's messages. Another user's or a missing id gives 404 (or 400 where the source gives 400) and changes nothing.
- **No sharing in this slice** (slice 4):
  - `isOwned` is always `true`, and `ownerDisplayName` is `null`.
  - `DebtState.shared` and `AccountsState.shared` are `[]`.
  - `SavingsState.destinations` lists the caller's own active goals.
- **Not ported:** the Skip & Save streak, spend-from-savings (`SpendFromSavingsAsync`, `Transaction.SourceSavingsAccountId`; the frontend has no caller), and every game, notification or vault consumer.
- **Transfers:** a movement between Checking and a savings goal is a `Transaction` with `Type = Transfer` in the auto-created "Savings Transfer" category. A debt payment's mirror uses "Debt Payment", as in the source. Transfers never count as income or spending; slice 1's `Type == Standard` filters already guarantee this.
- **Checking** is derived, not stored: income − expense − net to savings, as in the source's `CheckingBreakdown`. Checking reconcile posts a variance transaction, as in the source.
- No interest anywhere; the source has none. The payoff estimate is the source's `DebtForecast`.
- Amounts: dollars in, through `Money.TryToMinor`. Reconcile `actualBalance` may be negative only for Checking.
- Schema: **one** new EF migration, `AddSavingsAndDebts`, made in Task 1. It covers savings goals, contributions, debts, payments, and the recurring allocation columns with SetNull FKs. Deleting a user cascades.
- Tests: real SQLite in-memory, never the EF InMemory provider. Port the source tests named in each task, minus joint/sharing/streak cases. Use GLOSSARY vocabulary ("savings goal", not "savings account", in test names and new comments; contract field names stay as they are).
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Balance invariant.** After every operation, a goal's `CurrentBalanceMinor` equals the sum of its contributions, and a debt's balance equals original minus payments (floored at 0). The operations are: adjust, edit contribution, reconcile, transfer, and recurring allocation. Each owning task adds `*_keeps_balance_equal_to_contribution_sum`-style assertions.
2. **Transfers are neutral.** A Checking → goal transfer lowers `checkingMinor` (in both `/savings` and `/accounts`) and raises the goal. It does not change the budget month's income or spent, carry-over, or category spending. Tested in Tasks 2 and 4.
3. **Over-limits.** Withdrawing more than a goal holds, transferring more than Checking or the source goal holds, and paying more than a debt's balance: pin the source's behaviour (clamp or 400) per case and name it in the test. A debt with original 0 must not divide by zero in progress or milestone.
4. **Foreign and archived ids.** Transfer from, to or into another user's goal; pay another user's debt; edit another user's contribution or payment; use an archived goal or debt as a transfer or recurring target. All are rejected and change nothing. Delete is allowed only on an archived goal.
5. **Recurring allocations.**
   - Generation for an income item with a savings allocation posts the source's rows (the spendable remainder plus a Paycheck contribution), and the debt allocation is clamped to the balance.
   - Re-running generation never double-posts contributions or payments: slice 2's concurrency token still guards them.
   - Deleting a goal or debt nulls the allocation (SetNull) and generation keeps working.
   - Tested in Task 5.

---

### Task 1: Savings and debt domain and migration

**Files:**
- Create: `server/MyBudget.Api/Features/Savings/Domain/{SavingsAccount,SavingsContribution}.cs`, `server/MyBudget.Api/Features/Debts/Domain/{Debt,DebtPayment}.cs`, `server/MyBudget.Api/Data/Migrations/*_AddSavingsAndDebts.*` (generated)
- Modify: `server/MyBudget.Api/Data/AppDbContext.cs`, `server/MyBudget.Api/Features/Budgeting/Domain/RecurringTransaction.cs` (add `SavingsAccountId?`, `SavingsAllocationAmountMinor?`, `SavingsAllocationPercentage?`, `DebtId?`, `DebtAllocationAmountMinor?`, the navigations, and the source's `ComputeAllocationMinor`)
- Test: extend `server/MyBudget.Tests/Data/SchemaTests.cs` (or wherever slice 1's schema tests live). New: `server/MyBudget.Tests/Budgeting/RecurringAllocationMathTests.cs`

**Interfaces:**
- Produces: the entities with the source's fields, minus `LedgerUserId`, `ImportedViaJointBudgetId` and sharing navigations.
  - `SavingsContributionSource { Manual, Paycheck, Transfer, IncomeAllocation, Spend, Reconciliation }`: keep `Spend` so the contract enum is complete, even though nothing writes it.
  - `DebtPaymentSource { Manual, Paycheck, Reconciliation }`.
  - FKs: contribution → goal Cascade; payment → debt Cascade; recurring → goal/debt SetNull; user → all Cascade.
  - `long RecurringTransaction.ComputeAllocationMinor(long incomeMinor)`, ported (clamped 0..income; a flat amount wins over a percentage).

- [ ] **Step 1: Write tests:**
  - `Deleting_user_cascades_goals_contributions_debts_payments`.
  - `Deleting_goal_nulls_recurring_allocation` and `Deleting_debt_nulls_recurring_allocation`.
  - `ComputeAllocation_flat_wins_over_percentage`, `ComputeAllocation_clamps_to_income`, `ComputeAllocation_percentage_rounds_like_source` (pin the source).
  - Run → fail.
- [ ] **Step 2: Port the entities and configuration.** Run `dotnet ef migrations add AddSavingsAndDebts --project server/MyBudget.Api --output-dir Data/Migrations`. Exactly one new migration. Keep slice 2's `NextDueDate` concurrency token.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): savings goal and debt domain and migration`.

### Task 2: Savings goals service and API (including transfers and Checking)

**Files:**
- Create: `server/MyBudget.Api/Features/Savings/Services/{SavingsService,TransferService,TransferException,SavingsLedger}.cs`, DTOs as needed, `server/MyBudget.Api/Api/Endpoints/SavingsEndpoints.cs`, contracts in `server/MyBudget.Api/Api/Contracts/` (a new `MoneyContracts.cs`)
- Modify: `server/MyBudget.Api/Features/Budgeting/Services/BudgetingService.cs` (port `GetNetTransfersToSavingsMinorAsync`, `GetCheckingBreakdownAsync`, `GetCheckingBalanceMinorAsync`), `ApiEndpoints.cs` (`MapSavings(api)`), `Program.cs` (DI)
- Test: port `SavingsServiceTests`, `SavingsEditReconcileTests`, `TransferServiceTests` (minus spend-from-savings and joint cases), `NetWorthIsolationTests` if it fits here. New: `server/MyBudget.Tests/Api/SavingsApiTests.cs`

**Interfaces:**
- Consumes: Task 1 entities.
- Produces:
  - `SavingsService` and `TransferService` (source signatures minus sharing and Skip & Save).
  - `BudgetingService.GetCheckingBreakdownAsync(userId) → CheckingBreakdown(IncomeMinor, ExpenseMinor, NetToSavingsMinor)` and `GetCheckingBalanceMinorAsync(userId) → long`. Task 4 uses both.
  - Endpoints, exactly as in `balanceQueries.ts`:
    - GET `/api/savings` → `SavingsState`.
    - GET `/api/savings/{id}/contributions` → `SavingsContribution[]`.
    - POST `/api/savings`, PUT `/api/savings/{id}`, POST `/{id}/adjust`.
    - PUT `/api/savings/contributions/{id}`.
    - POST `/{id}/reconcile`, `/{id}/archive`, `/{id}/restore`, DELETE `/{id}`.
    - POST `/api/savings/transfer`.

- [ ] **Step 1: Write the API tests:**
  - `Savings_state_json_matches_contract` (exact field sets for `SavingsState`, `SavingsAccount`, `TransferDestination`; `isOwned` true; `progress`/`remainingMinor` null without a target).
  - `Contributions_json_matches_contract` (`source` as a string).
  - `Create_without_name_is_400_with_source_message`.
  - `Adjust_deposit_and_withdrawal_keep_balance_equal_to_contribution_sum`.
  - `Withdraw_more_than_balance_behaviour_is_pinned`.
  - `Edit_system_contribution_is_400`.
  - `Reconcile_posts_signed_reconciliation_row`.
  - `Transfer_checking_to_goal_lowers_checking_and_raises_goal`.
  - `Transfer_goal_to_goal_moves_balance`.
  - `Transfer_more_than_source_holds_behaviour_is_pinned`.
  - `Transfer_does_not_change_budget_month_income_or_spent`.
  - `Transfer_to_archived_or_foreign_goal_is_rejected_and_changes_nothing`.
  - `Delete_requires_archived`.
  - `Foreign_goal_id_on_every_route_is_404_or_400_and_changes_nothing`.
  - `Mutations_without_csrf_are_rejected` (all eight).
  - Run → fail.
- [ ] **Step 2: Port the services, endpoints and contracts.** Run → pass.
- [ ] **Step 3: Commit** `feat(server): savings goals, transfers and Checking balance`.

### Task 3: Debts service and API (payoff forecast and milestones)

**Files:**
- Create: `server/MyBudget.Api/Features/Debts/Services/{DebtService,DebtForecast,DebtLedger}.cs`, DTOs (`DebtSummary` with `DebtMilestone`), `server/MyBudget.Api/Api/Endpoints/DebtEndpoints.cs`
- Modify: `ApiEndpoints.cs` (`MapDebts(api)`), `Program.cs`, the contracts file from Task 2
- Test: port `DebtServiceTests`, `DebtEditReconcileTests`, `DebtForecastTests` (minus sharing). New: `server/MyBudget.Tests/Api/DebtApiTests.cs`

**Interfaces:**
- Consumes: Task 1 entities; the recurring allocation columns, for the forecast's monthly allocation.
- Produces:
  - Endpoints:
    - GET `/api/debts` → `DebtState` (`shared` = []).
    - GET `/api/debts/{id}/payments` → `DebtPayment[]`.
    - POST `/api/debts`, PUT `/api/debts/{id}`.
    - POST `/{id}/pay`, PUT `/api/debts/payments/{id}`.
    - POST `/{id}/reconcile`, `/{id}/archive`, `/{id}/restore`.
    - The source has no debt delete, and neither does the frontend.
  - `estimatedPayoffDate` comes from active recurring debt allocations via `DebtForecast`. It is `null` when there are none.

- [ ] **Step 1: Write the tests:**
  - `Debt_state_json_matches_contract` (`milestone` and `source` as strings, `estimatedPayoffDate` as yyyy-MM-dd or null).
  - `Pay_more_than_balance_is_clamped_and_marks_paid_off` (pin the source).
  - `Payment_keeps_balance_equal_to_original_minus_payments`.
  - `Payment_posts_debt_payment_transfer_mirror_and_budget_month_is_unchanged`.
  - `Milestones_at_25_50_75_100_percent`.
  - `Original_zero_has_no_progress_and_no_crash`.
  - `Payoff_date_from_monthly_recurring_allocation` (and null without one).
  - `Edit_system_payment_is_400`.
  - `Foreign_debt_on_every_route_is_404_or_400_and_changes_nothing`.
  - `Mutations_without_csrf_are_rejected`.
  - Run → fail.
- [ ] **Step 2: Port.** Run → pass.
- [ ] **Step 3: Commit** `feat(server): debts, payments and payoff forecast`.

### Task 4: Accounts (net worth) and Checking reconcile

**Files:**
- Create: `server/MyBudget.Api/Api/Endpoints/AccountsEndpoints.cs`
- Modify: `server/MyBudget.Api/Features/Budgeting/Services/TransactionService.cs` (port `ReconcileCheckingBalanceAsync` and its archived reconciliation categories), `ApiEndpoints.cs` (`MapAccounts(api)`)
- Test: port `ReconciliationTests` (checking cases). New: `server/MyBudget.Tests/Api/AccountsApiTests.cs`

**Interfaces:**
- Consumes: Task 2's `GetCheckingBreakdownAsync` and `SavingsService` summaries; Task 3's debt summaries.
- Produces:
  - GET `/api/accounts` → `AccountsState`, with net worth = checking + savings total − debt total (owned only, as in the source); `shared` = [].
  - POST `/api/accounts/reconcile-checking` → 204, or 400 "Couldn't reconcile checking."

- [ ] **Step 1: Write the tests:**
  - `Accounts_json_matches_contract`.
  - `Net_worth_is_checking_plus_savings_minus_debts`.
  - `Checking_matches_between_savings_and_accounts_endpoints`.
  - `Reconcile_checking_up_and_down_posts_variance_and_hits_target` (including a negative target).
  - `Reconcile_checking_variance_category_is_archived_and_hidden_from_category_list` (pin the source).
  - `Archived_goals_and_debts_excluded_from_totals_behaviour_is_pinned`.
  - `Reconcile_without_csrf_is_rejected`.
  - Run → fail.
- [ ] **Step 2: Port.** Run → pass.
- [ ] **Step 3: Commit** `feat(server): accounts summary and Checking reconcile`.

### Task 5: Recurring allocations to savings goals and debts

**Files:**
- Modify: `server/MyBudget.Api/Features/Budgeting/Services/RecurringTransactionService.cs` (port the savings and debt branches of `GenerateInto`, `ValidateAsync` ownership/archived checks, `ApplyAllocation`/`ApplyDebtAllocation`, `ComputeDebtPaymentMinor`), `RecurringTransactionInput`, `server/MyBudget.Api/Api/Endpoints/RecurringEndpoints.cs` (remove the slice-2 400s for non-null `savingsAccountId`/`debtId`; fill `savingsOptions` and `debtOptions` and the allocation fields), `server/MyBudget.Api/Features/Budgeting/Services/BudgetMonthService.cs` (`ProjectUpcomingIncomeAsync` subtracts the allocations, as in the source)
- Test: port `RecurringDebtAllocationTests` and the allocation cases from `RecurringTransactionTests`/`BudgetMonthServiceTests`. Update slice 2's `Create_with_savings_goal_is_400...` tests to the new behaviour. New cases in `RecurringApiTests`.

**Interfaces:**
- Consumes: Tasks 1–3.
- Produces:
  - `RecurringState.savingsOptions` = the caller's active goals `{id,name}`.
  - `debtOptions` = active, not-paid-off debts `{id,name,balanceMinor}`.
  - Allocation fields are filled in `RecurringItem` (`savingsAccountName`, `debtName`).
  - The validation messages are slice 2's "That savings goal isn't available." / "That debt isn't available.", now for a foreign or archived id.

- [ ] **Step 1: Write the tests:**
  - `Income_with_savings_allocation_posts_remainder_and_paycheck_contribution` (exact rows per the source).
  - `Percentage_allocation_posts_rounded_share`.
  - `Debt_allocation_is_clamped_to_balance_and_stops_when_paid_off`.
  - `Allocation_generation_is_idempotent_and_overlap_safe` (reuse slice 2's interceptor pattern).
  - `Goal_balance_equals_contribution_sum_after_generation`.
  - `Foreign_or_archived_goal_or_debt_is_400_and_saves_nothing`.
  - `Deleting_goal_after_allocation_keeps_generation_working`.
  - `Recurring_state_lists_options_and_allocation_names` (contract).
  - `Upcoming_income_subtracts_allocations`.
  - Run → fail.
- [ ] **Step 2: Port.** Run → pass. Run the full `dotnet test server/MyBudget.slnx`.
- [ ] **Step 3: Commit** `feat(server): recurring allocations to savings goals and debts`.
