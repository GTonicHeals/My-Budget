# Backend Slice 4 (Sharing: Family, Joint Budgets, Notifications) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add sharing back to the ported backend:
- `/api/family*`: members, budget invitations, budget roles, and savings-goal and debt grants.
- Joint budgets: `/api/family/joint/*`.
- `/api/notifications*`.
- `ownerId` works for any budget the caller holds a role on.
- `settings.owners`, `jointBudgets` and `joint` are filled in, and so are `isOwned`, `shared` and `ownerDisplayName` on savings, debts and accounts.

**Architecture:** Port, don't rewrite (ADR-0001).
- The dispatch gives the private source app's path as `SOURCE`. Never write that path into this repo.
- Sharing code lives in `SOURCE/Features/Sharing/**`. Its endpoints are in `SOURCE/Api/Endpoints/ApiEndpoints.Money.cs` (`MapFamily`, `MapFamilyJoint`) and `ApiEndpoints.Notifications.cs`. The access clauses slices 1–3 stripped are still in the source's `Features/{Budgeting,Savings,Debts}/Services/*` and `Api/Endpoints/ApiEndpoints.Budgeting.cs`.
- Each task diffs our file against the source file and ports back only the sharing parts.
- The slice-1 seam `BudgetAccess.IsOwnBudget` is replaced by the source's `ResolveOwnerAsync` plus service-level role checks.

**Tech Stack:** .NET 10, EF Core 10 + SQLite, ASP.NET Core Identity (Razor components), MailKit (existing `SmtpEmailSender`), xUnit + FluentAssertions 7.x.

**Spec:** GitHub issue #4 (`gh issue view 4`), plus `GLOSSARY.md` and `docs/adr/0001-backend-ported-from-private-app.md`.

## Global Constraints

- **Public repo.** No personal details in any committed file: names, emails, local paths (including `SOURCE`), secrets, real data, the source app's name, or game/social wording. Email copy says "My Budget", never the source app's name.
- **The API contract is frozen.** These are the spec:
  - `src/api/types.ts`: `BudgetOwner`, `SettingsState`, `SettingsJoint`, `ShareRole`, `ResourceType`, `Family*`, `JointStatus`, `JointCandidate`, `NotificationItem`, `NotificationFeed`, `StatusResponse`, and `TransactionRow.loggedBy`.
  - `src/api/familyQueries.ts` and `src/api/notificationQueries.ts`: paths, verbs and bodies.
  - The tests `src/api/familyQueries.test.tsx`, `src/api/notificationQueries.test.tsx` and `src/features/family/family.ts`, which list the invite and grant status names.
- **`/api` rules as before:**
  - Cookie auth: 401, never a redirect.
  - userId comes from the claims, never from the body.
  - `.AddEndpointFilter<AntiforgeryFilter>()` on every non-GET.
  - Errors use the source's status and body.
- **Status codes:**
  - A budget the caller has no role on gives the source's 403 ProblemDetails `NoBudgetAccess()` ("You don't have access to that budget.").
  - Family owner-only writes that fail give 403, as in the source.
  - Joint errors use the source's `JointResult` mapping: 400, 409 or 404, with the source's `detail` text.
- **Roles:**
  - A **Viewer** reads. An **Editor** (or `Owner`) also writes.
  - The budget owner holds no share row.
  - A savings goal's or debt's owner is `UserId` and holds no member row.
  - Revoking or demoting takes effect on the very next request.
- **Family stays separate from anything social.** Partnership is decided only by `BudgetShare`, `SavingsAccountMember` and `DebtMember` rows (the source's `PartnershipPolicy`). Do not port friends, social or game tables, or any code that reads them.
- **Not ported:** email invitations to a single savings goal (`AccountInvitation`, `CreateInvitationAsync`, `AcceptInvitationAsync`, `GetSharingStateAsync`). The frontend only invites to the whole budget and grants goals directly.
  - `/family` `pending` therefore lists Budget invitations only.
  - `invite-cancel` with any other `resourceType` returns 403.
- **Email.** Invitations go through a new `IAppEmailSender` (port the source's interface). Its SMTP implementation reuses the existing `EmailOptions`/MailKit settings.
  - With no SMTP host configured, the invitation is saved and the response status is `EmailDeliveryFailed`.
  - The raw token is never logged or stored. Only its SHA-256 hash is stored (`InvitationTokens`).
- **Schema:** exactly **one** new EF migration, `AddSharing`, made in Task 1. Deleting a user cascades or nulls every sharing row, as the source configures.
- **Tests:**
  - Real SQLite in-memory, never the EF InMemory provider.
  - Port the source tests named in each task, minus game, social and personalization cases.
  - Port `Infrastructure/JointSeed.cs` as the shared seed helper.
  - Use GLOSSARY vocabulary in test names and new comments: savings goal, family member, joint budget.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Verify every edit to an existing (CRLF) file with `git diff` before committing.

## Review Focus

1. **Foreign access is refused and changes nothing.** For every write and read, test a stranger, a revoked member, and a Viewer trying to write:
   - `ownerId` on budget, transactions, categories, recurring, carry and lock routes.
   - Goal and debt ids.
   - Family role, grant and revoke calls on someone else's resources.
   - Notification ids belonging to another user.
   A budget gives 403 and a goal or debt gives 404; in each case assert that nothing changed in the database. Owned by Tasks 2 to 5.
2. **Joint routing follows the share.** An Active partner whose share is demoted to Viewer or revoked falls straight back to their own budget for every default (`ResolveLedgerAsync`). They stop writing to the joint budget. Owned by Task 2, and revoke by Task 6.
3. **Leaving gives everything back.**
   - `leave`, `budget-revoke` on an Active joint budget, and account deletion all send imported transactions and recurring items back to the partner, in their original categories.
   - The `ImportedVia*` fields are cleared.
   - Both people's Checking totals are the same as before the import. Owned by Task 6.
4. **Invitation token edge cases:**
   - expired
   - revoked
   - already accepted
   - used twice at the same time
   - signed in with a different email (`EmailMismatch`)
   - email in a different case
   - inviting yourself
   - inviting someone already a member
   - an email with no account
   Each pins the source status. Owned by Task 3.
5. **Notifications never leak.** Text never contains an email address. A user sees only their own notifications. `read` with ids belonging to another user changes nothing. `ids: null` marks only the caller's own as read. Owned by Task 5.

---

### Task 1: Sharing domain, migration and glossary

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Sharing/Domain/{BudgetShare,BudgetInvitation,SavingsAccountMember,DebtMember,JointBudget,BudgetNotification}.cs`
  - `server/MyBudget.Api/Data/Migrations/*_AddSharing.*` (generated)
- Modify:
  - `server/MyBudget.Api/Data/AppDbContext.cs`
  - `Features/Budgeting/Domain/{Transaction,RecurringTransaction}.cs`: add `ImportedFromCategoryId?` and `ImportedViaJointBudgetId?`.
  - `Features/Savings/Domain/SavingsContribution.cs`: add `LedgerUserId?`.
  - `SavingsAccount`/`Debt`: add a `Members` navigation.
  - `GLOSSARY.md`
- Test:
  - Port `Sharing/JointBudgetSchemaTests.cs`.
  - Extend `server/MyBudget.Tests/Budgeting/SchemaTests.cs`.
  - Port `Infrastructure/JointSeed.cs`.

**Interfaces:**
- Produces:
  - The entities, enums and FK and index configuration exactly as in the source: `BudgetRole`, `SavingsAccountRole`, `DebtRole`, `JointBudgetStatus` and `BudgetNotificationKind`, with the source's numeric values.
  - Unique indexes on `JointBudget.LedgerUserId` and `JointBudget.PartnerUserId`.
  - The composite keys: BudgetShare (Owner, Member), SavingsAccountMember (SavingsAccountId, UserId), DebtMember (DebtId, UserId).
  - `DbSet`s: `BudgetShares`, `BudgetInvitations`, `SavingsAccountMembers`, `DebtMembers`, `JointBudgets` and `BudgetNotifications`.
  - `ResourceType { SavingsAccount, Budget, Debt }`, serialized as a string.

- [ ] **Step 1: Write tests:**
  - Port the cases in `JointBudgetSchemaTests`.
  - `Deleting_user_cascades_sharing_rows`: deleting a user who is an owner, a member, a joint partner and a notification recipient leaves no rows naming them. An `ActorUserId` naming them is set to null.
  - `Deleting_joint_budget_nulls_imported_via`: the FK on `ImportedViaJointBudgetId` is SetNull, unless the source says otherwise (pin the source).
  - Run → fail.
- [ ] **Step 2: Port the entities and configuration.** Then run `dotnet ef migrations add AddSharing --project server/MyBudget.Api --output-dir Data/Migrations`. It must produce exactly one new migration.
- [ ] **Step 3: Add GLOSSARY terms** under a new `### Sharing` heading, in the existing format, with no implementation details:
  - **Family member**: someone who shares something with you. _Avoid_: friend, partner (except in a joint budget).
  - **Role**: Viewer or Editor.
  - **Invitation**: an emailed link that makes someone a family member with a role on your budget.
  - **Grant**: giving a family member a role on one savings goal or debt.
  - **Joint budget**: two family members working in one of their budgets. The **partner** moves into the other person's budget.
  - **Notification**.
- [ ] **Step 4: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 5: Commit** `feat(server): sharing domain, AddSharing migration and glossary`.

### Task 2: Budget access by role and joint ledger routing

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Sharing/Services/{JointLedger,JointBudgetResolver}.cs`
  - `server/MyBudget.Api/Api/BudgetOwnerResolution.cs`: holds `ResolveOwnerAsync` and `NoBudgetAccess()`.
- Modify:
  - Every endpoint that calls `BudgetAccess.IsOwnBudget`: `Budget`, `Category`, `Transaction`, `Recurring` and `Settings` endpoints. Delete `Features/Budgeting/BudgetAccess.cs`.
  - The services the source gates with `BudgetShares` or `JointLedger`: `BudgetingService` (including `GetViewableBudgetOwnersAsync` labels and the default-view and default-transaction setters), `BudgetMonthService`, `CarryOverPlanService`, `CategoryService`, `TransactionService` (`CreatedByUserId` stamping and `loggedBy`), `RecurringTransactionService`, `BudgetLockService` (`LockedByUserId`, and auto-lock on the ledger).
  - `Program.cs` (DI).
- Test:
  - Port `Budgeting/OwnerScopingTests.cs`, `Budgeting/BudgetOwnerLabelTests.cs`, `Budgeting/JointActorStampingTests.cs`, `Budgeting/JointBudgetTests.cs` (the routing and reading cases only; lifecycle cases go to Task 6) and `Sharing/JointBudgetResolverTests.cs`.
  - Extend `Api/SettingsApiTests.cs` and `Api/ApiSecurityTests.cs`.

**Interfaces:**
- Consumes: Task 1 entities.
- Produces:
  - `static class JointLedger { ResolveLedgerAsync, FindAsync, FindActiveAsync, FindActiveByLedgerAsync }`, as in the source.
  - `IJointBudgetResolver { GetLedgerUserIdAsync, GetActiveAsync, GetEffectiveActiveAsync }`, registered scoped.
  - `static Task<(string Ledger, string Owner)> ResolveOwnerAsync(IJointBudgetResolver, string uid, string? ownerId, CancellationToken)`.
  - `static IResult NoBudgetAccess()`.
  - Settings: `owners` from `GetViewableBudgetOwnersAsync`; `jointBudgets` = owners where `!IsSelf && CanEdit`; `joint` from `GetEffectiveActiveAsync`. While a joint budget is Active, `defaultBudgetOwnerId` and `defaultTransactionBudgetOwnerId` read null and `autoLockNextMonth` is the ledger's flag. This is the source's `MapSettings`.

- [ ] **Step 1: Write tests:**
  - Port the cases listed above.
  - **Review Focus 1, budget side:** `Stranger_ownerId_gets_403_and_changes_nothing` as a theory over every write route (cap, default, copy, carry plan, transaction add/edit/delete, category add/rename/archive, recurring add/edit/delete, lock). `Viewer_can_read_but_every_write_is_403` over the same routes.
  - **Review Focus 2:** `Partner_demoted_to_viewer_falls_back_to_own_budget`.
  - Run → fail.
- [ ] **Step 2: Port the resolver, `ResolveOwnerAsync` and the service clauses** from the matching source files. Use the source's 403 body on every route that slice 1 answered with `IsOwnBudget`.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass. Slice 1–3 tests still pass unchanged, except tests that asserted another owner's id gives 403/404 because sharing didn't exist. Update those to seed no share; the expected result stays the same.
- [ ] **Step 4: Commit** `feat(server): budget access by role and joint ledger routing`.

### Task 3: Family hub, budget invitations and roles

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Sharing/Services/{ISharingService,SharingService,PartnershipPolicy,IUserLookup,InvitationTokens,InvitationEmailComposer,IAppEmailSender}.cs`
  - `server/MyBudget.Api/Features/Sharing/Dtos/InvitationDtos.cs`
  - `server/MyBudget.Api/Api/Endpoints/FamilyEndpoints.cs`
  - `server/MyBudget.Api/Api/Contracts/FamilyContracts.cs`
  - `server/MyBudget.Api/Components/Account/Pages/AcceptInvitation.razor`
- Modify:
  - `Components/Account/SmtpEmailSender.cs`, or a sibling class, so that it implements `IAppEmailSender`; add a no-SMTP implementation.
  - `ApiEndpoints.cs` (`MapFamily(api)`).
  - `Program.cs`.
- Test:
  - Port `Sharing/SharingServiceTests.cs` (budget, member and grant parts) and `Api/JointFamilyApiTests.cs` (the hub and non-joint cases).
  - New: `server/MyBudget.Tests/Api/FamilyApiTests.cs`.

**Interfaces:**
- Consumes: Task 1 entities; Task 2 `NoBudgetAccess`.
- Produces:
  - `ISharingService` with the source's budget and member methods:
    - `CreateBudgetInvitationAsync`, `AcceptBudgetInvitationAsync`, `RevokeBudgetInvitationAsync`, `RevokeBudgetMemberAsync`, `UpdateBudgetShareRoleAsync`.
    - `GetMembersAsync`, `GetPendingInvitesAsync`, `GetOwnedResourcesAsync`.
    - `GrantSavingsToPartnerAsync`, `UpdateSavingsShareRoleAsync`, `RevokeMemberAsync`, `GrantDebtToPartnerAsync`, `RevokeDebtMemberAsync`.
  - `CreateInvitationStatus` and `GrantAccessStatus` with the source's names. The frontend's `family.ts` matches on them.
  - Endpoints, verbatim from the source's `MapFamily`:
    - `GET /family`. Here `joint` is `null` and `jointCandidates` is `[]` until Task 6.
    - `POST /family/{invite, budget-role, budget-revoke, savings-grant, savings-role, savings-revoke, debt-grant, debt-revoke, invite-cancel}`.
  - The invite accept URL is `{scheme}://{host}/Account/Invitations/Accept?token={token}`.
  - The accept page is the source's, minus the savings-invitation branch. It redirects to `/budgets?invitationAccepted=…` or `/budgets?invitationStatus=…`, and an invalid token shows the source's inline message.

- [ ] **Step 1: Write tests:**
  - Port the cases listed above.
  - **Review Focus 4:** `Accept_expired_revoked_reused_mismatch_and_case_insensitive_email` (one test each, pinning the source status), `Concurrent_accept_creates_one_share`, `Invite_self_is_CannotInviteSelf`, `Invite_unknown_email_is_AccountNotFound` (pin the source), `Invite_without_smtp_is_EmailDeliveryFailed_and_saved`, and `Token_hash_only_is_stored`.
  - **Review Focus 1, family side:** a non-owner who calls role, grant or revoke on someone else's goal, debt or member gets 403 and nothing changes.
  - `Direct_grant_to_non_partner_is_NotAPartner` (pin the source status name).
  - `invite-cancel` with resourceType `SavingsAccount` returns 403.
  - Run → fail.
- [ ] **Step 2: Port the services, the endpoints and the accept page.** Scrub the email copy (see Global Constraints).
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): family hub, budget invitations and roles`.

### Task 4: Shared savings goals and debts

**Files:**
- Modify:
  - `Features/Savings/Services/{SavingsService,TransferService}.cs`: member access (Viewer reads; Editor adjusts, transfers and is a destination), `OwnerDisplayName`, `IsOwned`, and the joint-ledger `LedgerUserId` on contribution mirror rows.
  - `Features/Debts/Services/DebtService.cs`: member access (Viewer reads, Editor pays) and `IsOwned`.
  - `Api/Endpoints/{SavingsEndpoints,DebtEndpoints,AccountsEndpoints}.cs`: fill `shared`; destinations include Editor-shared goals.
  - `BudgetingService` Checking: count mirror rows by `LedgerUserId`, as the source does.
- Test:
  - Port `Sharing/DebtSharingTests.cs` and `Savings/JointMirrorRowsTests.cs`.
  - Re-add the shared-account cases that slice 3 removed from `SavingsServiceTests`, `TransferServiceTests` and `NetWorthIsolationTests`.
  - Extend `Api/{SavingsApiTests,DebtApiTests,AccountsApiTests}.cs`.

**Interfaces:**
- Consumes: Task 1 member tables; Task 2 `JointLedger`; Task 3 grants, which create the member rows.
- Produces:
  - `SavingsState.shared`, `DebtState.shared` and `AccountsState.shared` list goals and debts where the caller is a member. Archived shared items follow the source.
  - Net worth totals count only owned items, as in the source.
  - `TransferDestination.ownerDisplayName` is the owner's display name for a shared goal, or null when the goal is the caller's own.

- [ ] **Step 1: Write tests:**
  - Port the tests listed above.
  - **Review Focus 1, goals and debts:**
    - A stranger who adjusts, transfers into, edits a contribution on, pays, or reads a goal or debt gets 404, and nothing changes.
    - A Viewer can read but gets the source's status on writes.
    - A member revoked mid-session gets 404 on the next call.
  - `Shared_goal_balance_invariant_holds_across_members`: both people adjust; the balance equals the sum of contributions.
  - Run → fail.
- [ ] **Step 2: Port the clauses** from the source files of the same names.
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): shared savings goals and debts`.

### Task 5: Notifications

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Sharing/Services/{BudgetNotificationRows,BudgetNotificationService,BudgetNotificationText,BudgetNotificationWriter}.cs`
  - `server/MyBudget.Api/Api/Endpoints/NotificationEndpoints.cs`
  - Contracts in `Api/Contracts/FamilyContracts.cs`.
- Modify:
  - Inject `IBudgetNotificationWriter? notifications = null` into `BudgetingService`, `CarryOverPlanService` and `CategoryService`, and write at the source's call sites: cap and default changes, copy previous, and category add, rename, archive and restore in a joint budget.
  - `ApiEndpoints.cs` (`MapNotifications(api)`).
  - `Program.cs`.
- Test:
  - Port `Sharing/BudgetNotificationServiceTests.cs`, `Sharing/BudgetNotificationWriterTests.cs` and `Api/NotificationsApiTests.cs`.

**Interfaces:**
- Consumes: Task 2 `JointLedger.FindActiveByLedgerAsync`. Tests seed an Active joint budget with `JointSeed`.
- Produces:
  - `IBudgetNotificationWriter`, with a method that Task 6 uses for the Joint* kinds (the source's name).
  - `GET /notifications?take=` returns `{ unread, items[{ id, kind, text, createdAt, read }] }`, where `kind` is the enum name.
  - `POST /notifications/read { ids: number[] | null }` returns 204.

- [ ] **Step 1: Write tests:**
  - Port the tests listed above.
  - **Review Focus 5:** `Text_never_contains_an_email` (an actor with no display name falls back to the source's word, not to their email); `Read_with_other_users_ids_changes_nothing`; `Read_null_marks_only_mine`; `Take_is_clamped` (pin the source limits).
  - Run → fail.
- [ ] **Step 2: Port.**
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` → all pass.
- [ ] **Step 4: Commit** `feat(server): joint budget notifications`.

### Task 6: Joint budget lifecycle

**Files:**
- Create:
  - `server/MyBudget.Api/Features/Sharing/Services/JointBudgetService.cs`, ported with the classes it contains: `IJointBudgetService`, the category mapper and `JointUnwind`.
  - `server/MyBudget.Api/Api/Endpoints/FamilyJointEndpoints.cs`
- Modify:
  - `FamilyEndpoints.cs`: `joint` and `jointCandidates` from `IJointBudgetService`.
  - `SharingService.RevokeBudgetMemberAsync`: unwind an Active joint budget, as in the source.
  - `Components/Account/Pages/Manage/DeletePersonalData.razor`: call `EndForAccountDeletionAsync` before the delete.
  - `Program.cs`.
- Test:
  - Port `Sharing/JointBudgetServiceTests.cs`, `Api/JointBudgetApiTests.cs`, `Api/JointAccountDeletionTests.cs`, the joint cases of `Api/JointFamilyApiTests.cs`, and the lifecycle cases of `Budgeting/JointBudgetTests.cs`.

**Interfaces:**
- Consumes: Task 2 resolver; Task 3 `SharingService`; Task 5 writer.
- Produces:
  - `POST /family/joint/{propose, accept, decline, cancel, leave, import-recurring, import-transactions}`, with the source's `JointResult` and `JointImportResult` mappings and its `since` validation. Use slice 1's UTC "today" from `TimeProvider` instead of `GetLocalNow`.
  - `FamilyState.joint` and `FamilyState.jointCandidates`, as in the source. Candidates come only from confirmed partners.

- [ ] **Step 1: Write tests:**
  - Port the tests listed above.
  - **Review Focus 3:** `Leave_returns_imported_rows_to_original_categories`, `Budget_revoke_on_active_joint_unwinds`, `Account_deletion_unwinds_then_deletes` and `Checking_totals_unchanged_by_import_then_leave`.
  - `Propose_to_non_partner_is_400` and `Second_joint_is_409` (pin the source).
  - `Import_since_missing_or_future_is_400`.
  - Run → fail.
- [ ] **Step 2: Port.**
- [ ] **Step 3: Run** `dotnet test server/MyBudget.slnx` and `npm test` → all pass. The frontend is unchanged, so its tests act as a contract guard.
- [ ] **Step 4: Commit** `feat(server): joint budget lifecycle`.
