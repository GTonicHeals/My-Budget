# Backend Slice 1 (Foundation + Core Budget) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A .NET 10 backend in `server/` that serves the existing frontend, login, and the core budget API (settings, categories, transactions, every `/budget/*` endpoint) for one person's own budget.

**Architecture:** Port, not rewrite (ADR-0001). Each task copies the relevant code from the private source app (its path is given in the dispatch as `SOURCE`; never write that path into this repo), trims it to the slice, and renames the source app's root namespace to `MyBudget`. One ASP.NET Core process hosts Identity (Blazor static SSR pages under `/Account`), the JSON API under `/api`, and the built SPA under `/money/`. Feature services stay owner-scoped and take `IDbContextFactory<AppDbContext>` (a context per operation), as in the source.

**Tech Stack:** .NET 10, ASP.NET Core Identity, EF Core 10 + SQLite, Blazor static SSR (Identity pages only), xUnit 2.9 + FluentAssertions **7.x** + NSubstitute + Microsoft.AspNetCore.Mvc.Testing, Docker.

**Spec:** GitHub issue #1 (`gh issue view 1`), plus `GLOSSARY.md` and `docs/adr/0001-backend-ported-from-private-app.md`.

## Global Constraints

- Public repo: no personal details in any committed file. That includes names, emails, local paths (including `SOURCE`), connection strings, secrets, real data, private docs, and the source app's name. Check every ported file before committing.
- The API contract is frozen: `src/api/types.ts` and the MSW handlers in `src/test/` are the spec for paths, query parameters, JSON shapes (camelCase, enums as strings) and errors (400/409 = ProblemDetails `detail`/`title` or a bare JSON string).
- `/api` group: `.RequireAuthorization()` on the Identity cookie. It returns 401/403, never a login redirect. The userId always comes from `ClaimsPrincipal`, never from the request. Every non-GET validates antiforgery from the `X-CSRF-TOKEN` header. `GET /api/antiforgery/token` returns `{ "token": string }`.
- `ownerId` query/body value: null, empty, or the caller's own id = own budget. Any other value → 403 ProblemDetails, title "Forbidden", detail "You don't have access to that budget."
- Amounts are stored as `long` minor units (cents). Input DTOs take dollars (`decimal`), as `src/api/types.ts` documents.
- Currency is CAD only. Month boundaries are UTC (`TimeProvider`, injected).
- Lock is a marker only: no rewards, mail, background worker, `RewardGrantedAt`, or game types.
- Not in slice 1: sharing/joint, recurring, savings goals, debts, Checking/accounts, reports, vault, bug reports, changelog, notifications. Their endpoints are absent (404). Port nothing from the source's game, social, personalization, monitoring/OpenTelemetry, Serilog or PokeApi code.
- Tests: real SQLite in-memory (`SqliteInMemoryFixture`), never the EF InMemory provider.
- Layout: `server/MyBudget.slnx`, `server/MyBudget.Api/`, `server/MyBudget.Tests/`. Namespaces `MyBudget.*`.
- Use `GLOSSARY.md` vocabulary in new names, comments and test names (Cap, Default cap, Carry-over, Carry-over plan, Lock, Transfer, Budget owner).
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **JSON shape drift.** A response field renamed, missing, PascalCased, or an enum serialized as a number makes the frontend render blanks with no error. Every endpoint task includes a contract test asserting the response's property names equal the TS interface's fields.
2. **Someone else's `ownerId`.** Must be 403 on every endpoint that accepts it (GET and mutation). It must not return 200 with an empty month and must not be a 500. Task 3 provides the guard. Each endpoint task tests it.
3. **Mutation without `X-CSRF-TOKEN`.** Must be rejected (400), while GETs pass without it. Tested once in Task 1 on a probe endpoint, and once per endpoint task on a real mutation.
4. **Unauthenticated access.** `/api/*` → 401 with no `Location` header. `/money/*` → 302 to `/Account/Login?ReturnUrl=…`. Tested in Tasks 1 and 8.
5. **Bad money input.** Amounts like `12.345`, negative caps, or year/month out of range must give a 400 with a readable message, never a 500 or a silently rounded write. Tested in Tasks 5 and 6.

---

### Task 1: Solution scaffold, host, test infrastructure, CI

**Files:**
- Create: `server/MyBudget.slnx`, `server/MyBudget.Api/MyBudget.Api.csproj`, `server/MyBudget.Api/Program.cs`, `server/MyBudget.Api/Data/AppDbContext.cs`, `server/MyBudget.Api/Data/AppUser.cs`, `server/MyBudget.Api/Api/ApiEndpoints.cs`, `server/MyBudget.Api/Api/AntiforgeryFilter.cs`, `server/MyBudget.Api/appsettings.json`, `server/MyBudget.Api/Properties/launchSettings.json`, `server/.gitignore` (bin/obj/App_Data)
- Create: `server/MyBudget.Tests/MyBudget.Tests.csproj`, `server/MyBudget.Tests/Infrastructure/{SqliteInMemoryFixture,FixedTimeProvider,TestAuthHandler,ApiTestHost,ApiTestHostFixture,ApiHostCollection}.cs`, `server/MyBudget.Tests/Api/ApiSecurityTests.cs`
- Modify: `.github/workflows/ci.yml` (add a `dotnet` job)

**Interfaces:**
- Produces: `AppDbContext : IdentityDbContext<AppUser>`. `AppUser : IdentityUser` with only `DisplayName` (string?) for now. Later tasks add properties. `ApiEndpoints.MapApi(this WebApplication app)` creates `var api = app.MapGroup("/api").RequireAuthorization()` and calls one `Map<Area>(api)` per feature. Later tasks add `MapCategories`, `MapTransactions`, `MapBudget`, `MapSettings`. `static string UserId(ClaimsPrincipal)` in `ApiEndpoints`. Test-side: `SqliteInMemoryFixture` (implements `IDbContextFactory<AppDbContext>`), `FixedTimeProvider(DateTimeOffset)`, `ApiTestHost` (a WebApplicationFactory with `TestAuthHandler`. It signs a request in as a given userId via a header, and exposes `Task<HttpClient> CreateClientAsync(string? userId)` plus `Task<string> GetCsrfTokenAsync(HttpClient)`).
- launchSettings `https` profile: `https://localhost:7136`, `http://localhost:5285` (the Vite proxy targets 7136).

- [ ] **Step 1: Port the host skeleton.** Port `Program.cs` from `SOURCE`, keeping only: Identity cookie auth (`/api` returns 401/403 instead of redirecting, via the cookie events, as in the source), antiforgery (`HeaderName = "X-CSRF-TOKEN"`), EF Core SQLite at `App_Data/mybudget.db` (create the folder at startup), Data Protection keys persisted to `App_Data/keys` (DPAPI only when on Windows), `TimeProvider.System`, JSON options (camelCase, `JsonStringEnumConverter`), and ProblemDetails. Drop everything else.
- [ ] **Step 2: Port `AntiforgeryFilter` and the `/api` group.** Include `GET /api/antiforgery/token`. Add a test-only probe in the test host (not in production code): `POST /api/__probe` behind the filter.
- [ ] **Step 3: Port the test infrastructure** listed above, removing the game fakes.
- [ ] **Step 4: Write `ApiSecurityTests`:**
  - `Unauthenticated_api_request_returns_401_without_redirect`: `GET /api/antiforgery/token` with no user → 401, `Location` header absent.
  - `Antiforgery_token_endpoint_returns_token`: signed in → 200, body has a non-empty `token`.
  - `Mutation_without_csrf_header_is_rejected`: `POST /api/__probe` without the header → 400.
  - `Mutation_with_csrf_header_passes`: with the token → 2xx.
- [ ] **Step 5: Run** `dotnet test server/MyBudget.slnx`. Expected: 4 passed.
- [ ] **Step 6: CI.** Add a `dotnet` job to `.github/workflows/ci.yml`: `actions/setup-dotnet@v4` with `dotnet-version: 10.0.x`, then `dotnet build server/MyBudget.slnx -c Release` and `dotnet test server/MyBudget.slnx -c Release --no-build`.
- [ ] **Step 7: Commit** `feat(server): solution scaffold, host, antiforgery, test infrastructure`.

### Task 2: Identity pages

**Files:**
- Create: `server/MyBudget.Api/Components/{App.razor,Routes.razor,_Imports.razor,Pages/Error.razor}`, `server/MyBudget.Api/Components/Account/**` (the pages listed below, plus `Shared/{AccountLayout,ManageLayout,ManageNavMenu,StatusMessage,ShowRecoveryCodes}.razor`, `IdentityComponentsEndpointRouteBuilderExtensions.cs`, `IdentityRedirectManager.cs`, `IdentityNoOpEmailSender.cs`, `SmtpEmailSender.cs`, `EmailOptions.cs`), `server/MyBudget.Api/wwwroot/account.css`
- Test: `server/MyBudget.Tests/Account/AccountPagesTests.cs`

**Interfaces:**
- Consumes: `AppDbContext`, `AppUser`, `Program.cs` (Task 1).
- Produces: routes `/Account/Login`, `/Account/Logout` (POST, form antiforgery), `/Account/Register`, `/Account/RegisterConfirmation`, `/Account/LoginWith2fa`, `/Account/LoginWithRecoveryCode`, `/Account/ForgotPassword(+Confirmation)`, `/Account/ResetPassword(+Confirmation)`, `/Account/InvalidPasswordReset`, `/Account/InvalidUser`, `/Account/ConfirmEmail`, `/Account/ConfirmEmailChange`, `/Account/ResendEmailConfirmation`, `/Account/Lockout`, `/Account/AccessDenied`, `/Account/Manage` (Index = Profile), `/Account/Manage/{Email,ChangePassword,SetPassword,TwoFactorAuthentication,EnableAuthenticator,Disable2fa,ResetAuthenticator,GenerateRecoveryCodes,PersonalData,DeletePersonalData}`.
- Config: `Email:Smtp:*` section (from `EmailOptions`). `SignIn.RequireConfirmedAccount` = true only when `Email:Smtp:Host` is set. Without SMTP, use `IdentityNoOpEmailSender`.

- [ ] **Step 1: Port the pages listed above** from `SOURCE/…/Components/Account`. Not ported: `AcceptInvitation`, `ExternalLogin`, `ExternalLoginPicker`, `Manage/ExternalLogins`, `Manage/Passkeys`, `RenamePasskey`, `PasskeySubmit`, `PasskeyInputModel`, `PasskeyOperation`, `InvitationBanner`. Strip MudBlazor, the Poké skin and theme components. Pages use plain HTML styled by one small `wwwroot/account.css`. The default post-login redirect is `/money/`.
- [ ] **Step 2: Write `AccountPagesTests`** (WebApplicationFactory, real cookie auth, no `TestAuthHandler`):
  - `Login_page_renders`: `GET /Account/Login` → 200, contains a `<form`.
  - `Register_then_login_reaches_money`: POST the register form (fetch its antiforgery field first), then POST login → 302 whose `Location` is `/money/`. No SMTP configured, so no confirmation is required.
  - `Passkey_and_external_login_pages_are_gone`: `GET /Account/Manage/Passkeys` and `/Account/ExternalLogin` → 404.
  - `Registration_requires_confirmed_email_when_smtp_configured`: with `Email:Smtp:Host` set (and a fake `IEmailSender`), login before confirming is refused.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx`. Expected: all pass.
- [ ] **Step 4: Commit** `feat(server): Identity account pages (trimmed, plain styling)`.

### Task 3: Budget domain, schema, initial migration, owner guard

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Domain/{Category,Budget,Transaction,CarryOverPlan,BudgetMonthLock}.cs`, `server/MyBudget.Api/Common/{Money.cs,PagedResult.cs}`, `server/MyBudget.Api/Features/Budgeting/BudgetAccess.cs`, `server/MyBudget.Api/Data/Migrations/*` (generated)
- Modify: `AppUser.cs`, `AppDbContext.cs`, `Api/ApiEndpoints.cs`
- Test: `server/MyBudget.Tests/Budgeting/{SchemaTests,BudgetAccessTests}.cs`

**Interfaces:**
- Produces: the entities as in the source, trimmed. `Transaction` drops `SourceSavingsAccountId`, `ImportedViaJointBudgetId` and `ImportedFromCategoryId` (they return in slices 3–4) but keeps `CreatedByUserId`. `BudgetMonthLock` drops `RewardGrantedAt`. `AppUser` gains the source's settings preferences only: `Theme` (`ThemeChoice` enum: `PokeDaylight, PokeMidnight, BudgetLight, BudgetDark`, default `BudgetLight`), `AutoLockNextMonthBudget`, `DefaultBudgetViewUserId`, `DefaultTransactionBudgetOwnerId`.
- Produces: `public static class BudgetAccess { public static bool IsOwnBudget(string userId, string? ownerId); public static IResult Forbidden(); }`. `Forbidden()` returns ProblemDetails 403 "Forbidden" / "You don't have access to that budget.". Slice 4 replaces this guard. The ported services take the **owner userId already resolved**, and their `BudgetShares`/joint lookups are removed. Viewer == owner in slice 1.
- Deleting a user (Identity "Delete personal data") cascades to all of their categories, budgets, transactions, carry-over plans and locks.

- [ ] **Step 1: Write `SchemaTests`:**
  - `Deleting_user_cascades_budget_data`: seed a user with one of each entity, delete via `UserManager.DeleteAsync` → each table's count for that user is 0.
  - `Amounts_round_trip_as_minor_units`: a transaction with `AmountMinor = 123456789012` reads back exactly.
- [ ] **Step 2: Write `BudgetAccessTests`:** `IsOwnBudget("u1", null)`, `("u1", "")`, `("u1", "u1")` → true. `("u1", "u2")` → false.
- [ ] **Step 3: Port the entities and DbContext configuration**, then generate **one** migration: `dotnet ef migrations add Initial --project server/MyBudget.Api --output-dir Data/Migrations`. Apply migrations at startup.
- [ ] **Step 4: Run** the tests. Expected: all pass.
- [ ] **Step 5: Commit** `feat(server): budget domain, initial migration, own-budget guard`.

### Task 4: Categories

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Services/{CategoryService,CategoryException}.cs`, `server/MyBudget.Api/Api/Endpoints/CategoryEndpoints.cs`, API contracts for categories in `server/MyBudget.Api/Api/Contracts/BudgetingContracts.cs`
- Test: port `CategoryManagementTests`, `CategoryShowWeeklyTests`. New: `server/MyBudget.Tests/Api/CategoriesApiTests.cs`

**Interfaces:**
- Consumes: Task 3 entities, `BudgetAccess`, `ApiTestHost`.
- Produces: `CategoryService(IDbContextFactory<AppDbContext>)` with the source's public methods, minus the notification writer, including `EnsureDefaultsAsync(userId)` (the same 10 categories, colours and icons as the source). Endpoints, matching the source: `GET /api/categories?ownerId=` (returns `Category[]`, and calls `EnsureDefaultsAsync` first), `GET /api/categories/all` (`CategoryAdmin[]`), `POST /api/categories`, `PUT /api/categories/{id}`, `POST /api/categories/{id}/group`, `/weekly`, `/archive`, `/restore`.

- [ ] **Step 1: Port the service tests** and run them → fail (no service yet).
- [ ] **Step 2: Write `CategoriesApiTests`:**
  - `First_get_seeds_ten_default_categories` (names in the source order, `Groceries` has `showWeekly` true in `/all`).
  - `Category_json_matches_contract`: property names equal `id,name,kind,group,colorHex,icon`, and `kind`/`group` are strings.
  - `Other_owner_is_forbidden`: `GET /api/categories?ownerId=someone-else` → 403.
  - `Create_without_csrf_is_rejected` → 400.
  - `Cannot_touch_another_users_category`: user B archiving user A's category id → 404.
- [ ] **Step 3: Port the service and endpoints.** Run all tests → pass.
- [ ] **Step 4: Commit** `feat(server): categories API`.

### Task 5: Transactions

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Services/TransactionService.cs`, `server/MyBudget.Api/Features/Budgeting/Dtos/{TransactionInput,TransactionQuery,LedgerRow}.cs`, `server/MyBudget.Api/Api/Endpoints/TransactionEndpoints.cs`
- Test: port `TransactionPagingTests`, `OwnerScopingTests` (own-budget cases only). New: `server/MyBudget.Tests/Api/TransactionsApiTests.cs`

**Interfaces:**
- Consumes: Task 3–4. `TransactionService` depends on `BudgetingService` in the source. Port only the members it calls into a `BudgetingService` stub that Task 6 completes, or order the port so the dependency is satisfied. The implementer chooses, and must not duplicate logic.
- Produces: `GET /api/transactions` (the query parameters the frontend sends: see `src/api/queries.ts` around line 335, returns `TransactionPage`), `POST /api/transactions`, `PUT /api/transactions/{id}`, `DELETE /api/transactions/{id}?ownerId=`. Input `TransactionInput` (dollars). `loggedBy` is always null in slice 1.

- [ ] **Step 1: Port the service tests** → fail.
- [ ] **Step 2: Write `TransactionsApiTests`:**
  - `Page_json_matches_contract`: `items,totalItems,page,pageSize,canEdit`. Each row has `id,amountMinor,categoryId,categoryName,kind,date,description,merchant,type,loggedBy`. `date` is `yyyy-MM-dd`, `type` is `"Standard"`.
  - `Create_converts_dollars_to_minor_units`: `amount: 12.34` → `amountMinor: 1234`.
  - `Create_with_sub_cent_amount_is_400`: `amount: 12.345` → 400 with a non-empty message.
  - `Create_with_other_ownerId_is_403`.
  - `Create_in_another_users_category_is_rejected` (400 or 404, never 2xx).
- [ ] **Step 3: Port the service and endpoints.** Run → pass.
- [ ] **Step 4: Commit** `feat(server): transactions API`.

### Task 6: Budget month, report, caps, default caps, copy-previous

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Services/{BudgetingService,BudgetMonthService,WeeklyAllowance}.cs`, `server/MyBudget.Api/Features/Budgeting/Dtos/{BudgetMonth,CategorySpendRow,BudgetOwnerOption}.cs`, `server/MyBudget.Api/Api/Endpoints/BudgetEndpoints.cs`
- Test: port `BudgetManagementTests`, `BudgetMonthServiceTests`, `WeeklyAllowanceTests`, `WeeklyBudgetReportTests`, `BudgetOwnerLabelTests` (self cases only). New: `server/MyBudget.Tests/Api/BudgetApiTests.cs`

**Interfaces:**
- Consumes: Tasks 3–5.
- Produces: `GET /api/budget/month?year&month&ownerId` (`BudgetMonth`), `GET /api/budget/report?year&month&ownerId` (`BudgetReport`), `POST /api/budget/cap`, `POST /api/budget/default`, `POST /api/budget/copy-previous`, `GET /api/budget/upcoming-bills` → `[]`. Port only the `BudgetingService` methods these endpoints (and Task 5) call. Methods about Checking, lifetime totals, savings, recurring, habits or trends stay behind. `upcomingIncomeMinor` = 0 (recurring is slice 2).

- [ ] **Step 1: Port the service tests** → fail.
- [ ] **Step 2: Write `BudgetApiTests`:**
  - `Month_json_matches_contract` (every `BudgetMonth`, `BudgetMonthGroup` and `BudgetMonthRow` field from `src/api/types.ts`).
  - `Report_json_matches_contract` (`BudgetReport` + `BudgetReportRow`).
  - `Month_out_of_range_is_400`: `month=13` → 400 "Month must be 1–12.".
  - `Negative_cap_is_400`.
  - `Default_cap_applies_to_month_without_cap`: set the default cap 500.00 → the month row has `budgetMinor` 50000 and `isFromDefault` true.
  - `Other_owner_is_403` for `/month`, `/report` and `/cap`.
  - `Upcoming_bills_is_empty_array`.
- [ ] **Step 3: Port.** Run → pass.
- [ ] **Step 4: Commit** `feat(server): budget month, report, caps, default caps`.

### Task 7: Carry-over plans and history

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Services/{CarryOverMath,CarryOverPlanService,CarryPlanException}.cs`, `server/MyBudget.Api/Features/Budgeting/Dtos/CarryHistory.cs`. Modify `BudgetEndpoints.cs`.
- Test: port `CarryOverMathTests`, `CarryOverPlanServiceTests`, `CarryOverPlanPersistenceTests`, `CarryOverPlanReportTests`, `BudgetCarryOverTests`. New: cases in `BudgetApiTests`.

**Interfaces:**
- Consumes: Task 6 (`BudgetingService` carry-over computation).
- Produces: `GET /api/budget/carry-history?categoryId&year&month&ownerId&before` (`CarryHistory`), `POST /api/budget/carry-plan` (`SaveCarryPlanInput`).

- [ ] **Step 1: Port the tests** → fail.
- [ ] **Step 2: Add to `BudgetApiTests`:**
  - `Carry_history_json_matches_contract`.
  - `Overspend_carries_negative`: cap 100.00 with carry-over on, spent 130.00 in month M → month M+1 row `carryOverMinor` = -3000.
  - `Carry_plan_other_owner_is_403`.
- [ ] **Step 3: Port.** Run → pass.
- [ ] **Step 4: Commit** `feat(server): carry-over plans and history`.

### Task 8: Lock (marker only), settings, SPA hosting

**Files:**
- Create: `server/MyBudget.Api/Features/Budgeting/Services/BudgetLockService.cs` (trimmed), `server/MyBudget.Api/Api/Endpoints/SettingsEndpoints.cs`, `server/MyBudget.Api/MoneyApp/MoneyAppEndpoints.cs`, `server/MyBudget.Api/Theme/ThemeChoice.cs`. Modify `BudgetEndpoints.cs`, `Program.cs`, `server/MyBudget.Api/MyBudget.Api.csproj`.
- Test: port `BudgetLockServiceTests` (minus reward/reminder cases), `ThemePreferenceTests`, `MoneyAppEndpointsTests`, `MoneyAppAuthTests`. New: `server/MyBudget.Tests/Api/SettingsApiTests.cs`.

**Interfaces:**
- Produces: `BudgetLockService(IDbContextFactory<AppDbContext>, TimeProvider)` with `NextMonth`, `GetNextMonthStatusAsync` and `LockNextMonthAsync`, and nothing else. When auto-lock is on, `GetNextMonthStatusAsync` reports and stamps the lock lazily on read (no background worker). `GET/POST /api/budget/lock` (`NextMonthLock`). `GET /api/settings` (`SettingsState`: `owners` = `[{ ownerId: self, label, isSelf: true, canEdit: true }]`, `jointBudgets: null`, `joint: null`, `version` = assembly informational version). `POST /api/settings/{budget-autolock,default-budget-view,default-transaction-budget,theme}`. Theme is mirrored to the `pm-theme` cookie as in the source. There are no mascot endpoints.
- SPA: `/money` and `/money/{**path:nonfile}` serve `wwwroot/money/index.html` (authorized; unauthenticated → 302 `/Account/Login?ReturnUrl=…`). `/` → 302 `/money/`. The csproj has a target that, in `Release` publish, copies `../../dist/**` to `wwwroot/money/` when present. The 503 message when the SPA is missing reads: "The frontend hasn't been built. Run npm run build at the repo root."

- [ ] **Step 1: Port the tests** → fail.
- [ ] **Step 2: Write `SettingsApiTests`:**
  - `Settings_json_matches_contract` (every `SettingsState` field. `owners` has exactly one entry with `isSelf` true).
  - `Theme_round_trips`: POST `BudgetDark` → GET returns `BudgetDark`.
  - `Lock_targets_next_utc_month`: `FixedTimeProvider` 2026-01-31T23:30Z → `/budget/lock` reports year 2026, month 2.
  - `Lock_has_no_reward_side_effects`: locking then crossing the month changes no table other than `BudgetMonthLocks`.
  - `Root_redirects_to_money` and `Money_unauthenticated_redirects_to_login`.
- [ ] **Step 3: Port.** Run → pass.
- [ ] **Step 4: Commit** `feat(server): lock marker, settings, SPA hosting`.

### Task 9: Docker, README, end-to-end smoke

**Files:**
- Create: `Dockerfile` (multi-stage: Node 22 `npm ci && npm run build` → .NET 10 SDK publish with `dist/` copied → aspnet runtime), `docker-compose.yml` (port `8080:8080`, named volume mounted at the app's `App_Data`), `.dockerignore`
- Modify: `README.md` (replace the "Frontend only" note with: what the server is, `docker compose up`, `dotnet run --project server/MyBudget.Api --launch-profile https` + `npm run dev`, SMTP settings, and a backup note: `App_Data/` holds the DB **and** the keys, so back up both)

- [ ] **Step 1: Build** `docker compose build`. Expected: success.
- [ ] **Step 2: Smoke-test** `docker compose up -d`, then: `curl -s -o /dev/null -w "%{http_code}" http://localhost:8080/api/antiforgery/token` → `401`. `curl -s -o /dev/null -w "%{http_code} %{redirect_url}" http://localhost:8080/money/` → `302 …/Account/Login…`. `curl -s http://localhost:8080/Account/Login` contains `<form`. Run `docker compose down`, then `up` again. A user registered before the restart can still log in (the volume persists the DB and keys).
- [ ] **Step 3: Run** `npm run typecheck && npm test` and `dotnet test server/MyBudget.slnx`. Expected: both green.
- [ ] **Step 4: Commit** `feat: Docker image and compose, README run instructions`.
