using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;

namespace MyBudget.Tests.Api;

/// <summary>
/// HTTP-level joint household: with an Active joint budget, the partner's default (no ownerId, or their own
/// id) for budget, category and transaction endpoints is the ledger. Third-party access rules are unchanged.
/// </summary>
public sealed class JointBudgetApiTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage res)
    {
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static object Tx(int categoryId, decimal amount, string? ownerId = null) =>
        new { amount, categoryId, date = "2026-11-10", description = "Milk", merchant = (string?)null, ownerId };

    [Fact]
    public async Task Partner_month_and_report_without_ownerId_show_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba1");
        var p = await H.ClientForAsync(j.Partner);

        var report = await JsonAsync(await p.GetAsync("/api/budget/report?year=2026&month=11"));
        report.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        report.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("categoryName").GetString())
            .Should().Contain("Groceries").And.NotContain("P-Food");

        var month = await p.GetStringAsync("/api/budget/month?year=2026&month=11");
        month.Should().Contain("Groceries").And.NotContain("P-Food");
    }

    [Fact]
    public async Task Partner_cap_default_and_copy_previous_write_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba2");
        var p = await H.ClientForAsync(j.Partner);

        var cap = await p.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = j.GroceriesId, year = 2026, month = 11, limit = 600m, enableCarryOver = false });
        cap.StatusCode.Should().Be(HttpStatusCode.NoContent, await cap.Content.ReadAsStringAsync());
        var row = await H.QueryAsync(db => db.Budgets.SingleAsync(b => b.CategoryId == j.GroceriesId && b.Month == 11));
        row.UserId.Should().Be(j.Ledger);
        row.LimitMinor.Should().Be(60000);

        var copy = await JsonAsync(await p.PostAsJsonAsync("/api/budget/copy-previous", new { year = 2026, month = 12 }));
        copy.GetProperty("copied").GetInt32().Should().Be(1);
        (await H.QueryAsync(db => db.Budgets.AnyAsync(b => b.UserId == j.Ledger && b.CategoryId == j.GroceriesId && b.Month == 12)))
            .Should().BeTrue();

        var def = await p.PostAsJsonAsync("/api/budget/default",
            new { categoryId = j.GroceriesId, amount = 450m, enableCarryOver = false });
        def.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.Categories.SingleAsync(c => c.Id == j.GroceriesId))).DefaultBudgetMinor.Should().Be(45000);
    }

    [Fact]
    public async Task Partner_category_crud_without_ownerId_targets_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba3");
        var p = await H.ClientForAsync(j.Partner);

        foreach (var url in new[] { "/api/categories", "/api/categories/all" })
        {
            var names = (await JsonAsync(await p.GetAsync(url))).EnumerateArray()
                .Select(c => c.GetProperty("name").GetString()).ToList();
            names.Should().Contain("Groceries").And.NotContain("P-Food");
        }

        var created = await JsonAsync(await p.PostAsJsonAsync("/api/categories",
            new { name = "Pets", kind = "Expense", group = "Lifestyle", colorHex = (string?)null }));
        var petsId = created.GetProperty("id").GetInt32();
        var pets = await H.QueryAsync(db => db.Categories.SingleAsync(c => c.Id == petsId));
        pets.UserId.Should().Be(j.Ledger);
        pets.Group.Should().Be(BudgetGroup.Lifestyle);

        (await p.PutAsJsonAsync($"/api/categories/{j.GroceriesId}", new { name = "Food", colorHex = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await p.PostAsJsonAsync($"/api/categories/{j.GroceriesId}/group", new { group = "Goals" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await p.PostAsync($"/api/categories/{j.GroceriesId}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await p.PostAsync($"/api/categories/{j.GroceriesId}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var g = await H.QueryAsync(db => db.Categories.SingleAsync(c => c.Id == j.GroceriesId));
        g.Name.Should().Be("Food");
        g.Group.Should().Be(BudgetGroup.Goals);
        g.IsArchived.Should().BeFalse();
    }

    [Fact]
    public async Task Partner_transactions_crud_without_ownerId_targets_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba4");
        var p = await H.ClientForAsync(j.Partner);
        var l = await H.ClientForAsync(j.Ledger);

        var created = await JsonAsync(await p.PostAsJsonAsync("/api/transactions", Tx(j.GroceriesId, 25m)));
        var id = created.GetProperty("id").GetInt32();
        var tx = await H.QueryAsync(db => db.Transactions.SingleAsync(t => t.Id == id));
        tx.UserId.Should().Be(j.Ledger);
        tx.CreatedByUserId.Should().Be(j.Partner);

        var asPartner = (await JsonAsync(await p.GetAsync("/api/transactions"))).GetProperty("items").EnumerateArray().Single();
        asPartner.GetProperty("loggedBy").GetString().Should().Be("You");
        var asLedger = (await JsonAsync(await l.GetAsync("/api/transactions"))).GetProperty("items").EnumerateArray().Single();
        asLedger.GetProperty("loggedBy").GetString().Should().Be("Sam");

        (await p.PutAsJsonAsync($"/api/transactions/{id}", Tx(j.GroceriesId, 30m))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.Transactions.SingleAsync(t => t.Id == id))).AmountMinor.Should().Be(3000);

        (await p.DeleteAsync($"/api/transactions/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.Transactions.AnyAsync(t => t.Id == id))).Should().BeFalse();
    }

    [Fact]
    public async Task Explicit_own_ownerId_is_treated_as_default()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba5");
        var p = await H.ClientForAsync(j.Partner);
        await H.SeedAsync(db =>
        {
            db.Transactions.Add(new Transaction
            {
                UserId = j.Ledger, CategoryId = j.GroceriesId, AmountMinor = 1234, Date = new DateOnly(2026, 11, 3),
            });
            return Task.CompletedTask;
        });

        var report = await JsonAsync(await p.GetAsync($"/api/budget/report?year=2026&month=11&ownerId={j.Partner}"));
        report.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("categoryName").GetString())
            .Should().Contain("Groceries");

        var items = (await JsonAsync(await p.GetAsync($"/api/transactions?ownerId={j.Partner}")))
            .GetProperty("items").EnumerateArray().ToList();
        items.Should().ContainSingle(i => i.GetProperty("amountMinor").GetInt64() == 1234);
        items.Single().GetProperty("loggedBy").GetString().Should().Be("Alex");
    }

    [Fact]
    public async Task Stranger_explicit_ownerId_still_gets_403()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba6");
        var s = await H.ClientForAsync(j.Stranger);

        var get = await s.GetAsync($"/api/transactions?ownerId={j.Ledger}");
        get.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        get.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var cap = await s.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = j.GroceriesId, year = 2026, month = 11, limit = 1m, enableCarryOver = false, ownerId = j.Ledger });
        cap.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await H.QueryAsync(db => db.Budgets.AnyAsync(b => b.CategoryId == j.GroceriesId))).Should().BeFalse();
    }

    [Fact]
    public async Task Solo_user_is_unaffected()
    {
        const string solo = "jba7-solo";
        var cat = new Category { UserId = solo, Name = "Solo", Kind = CategoryKind.Expense };
        await H.SeedAsync(db =>
        {
            db.Users.Add(TestData.User(solo));
            db.Categories.Add(cat);
            return Task.CompletedTask;
        });
        var c = await H.ClientForAsync(solo);

        var cap = await c.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = cat.Id, year = 2026, month = 11, limit = 80m, enableCarryOver = false });

        cap.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.Budgets.SingleAsync(b => b.CategoryId == cat.Id))).UserId.Should().Be(solo);
    }

    [Fact]
    public async Task Mutation_without_csrf_header_is_rejected()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba8");
        var raw = H.RawClientFor(j.Partner);

        var res = await raw.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = j.GroceriesId, year = 2026, month = 11, limit = 600m, enableCarryOver = false });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("Invalid or missing antiforgery token.");
    }

    [Fact]
    public async Task Demoted_partner_cannot_create_category_in_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jba-demote");
        await H.SeedAsync(async db =>
            (await db.BudgetShares.SingleAsync(s => s.OwnerUserId == j.Ledger && s.MemberUserId == j.Partner))
                .Role = MyBudget.Features.Sharing.Domain.BudgetRole.Viewer);
        var before = await H.QueryAsync(db => db.Categories.CountAsync(c => c.UserId == j.Ledger));
        var p = await H.ClientForAsync(j.Partner);

        await p.PostAsJsonAsync("/api/categories", new { name = "Pets", kind = "Expense", group = "Essentials" });

        (await H.QueryAsync(db => db.Categories.CountAsync(c => c.UserId == j.Ledger))).Should().Be(before);
        (await H.QueryAsync(db => db.Categories.AnyAsync(c => c.UserId == j.Ledger && c.Name == "Pets"))).Should().BeFalse();
        // A demoted partner's default is their own ledger again, and /all no longer exposes the ledger's categories.
        var names = (await JsonAsync(await p.GetAsync("/api/categories/all"))).EnumerateArray()
            .Select(c => c.GetProperty("name").GetString()).ToList();
        names.Should().NotContain("Groceries");
    }

    [Fact]
    public async Task Anonymous_api_call_is_401_not_a_redirect()
    {
        var anon = H.RawClientFor("");
        anon.DefaultRequestHeaders.Remove(TestAuthHandler.UserHeader);

        var res = await anon.GetAsync("/api/budget/report?year=2026&month=11");

        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ── Task 4: recurring, upcoming bills, lock, accounts, reports, settings, /me ──

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private static object Recurring(int categoryId, decimal amount, DateOnly start, string? description = null) => new
    {
        categoryId, amount, frequency = "Monthly", startDate = start.ToString("yyyy-MM-dd"), description,
        savingsAccountId = (int?)null, savingsAllocationAmount = (decimal?)null, savingsAllocationPercentage = (decimal?)null,
        debtId = (int?)null, debtAllocationAmount = (decimal?)null,
    };

    [Fact]
    public async Task Partner_recurring_crud_operates_on_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-9");
        var p = await H.ClientForAsync(j.Partner);
        var l = await H.ClientForAsync(j.Ledger);

        var add = await p.PostAsJsonAsync("/api/recurring", Recurring(j.SalaryId, 2000m, Today.AddDays(5)));
        add.StatusCode.Should().Be(HttpStatusCode.NoContent, await add.Content.ReadAsStringAsync());
        var row = await H.QueryAsync(db => db.RecurringTransactions.SingleAsync(r => r.CategoryId == j.SalaryId));
        row.UserId.Should().Be(j.Ledger);

        foreach (var c in new[] { p, l })
        {
            var items = (await JsonAsync(await c.GetAsync("/api/recurring"))).GetProperty("items").EnumerateArray().ToList();
            items.Should().ContainSingle(i => i.GetProperty("id").GetInt32() == row.Id);
        }

        (await p.PutAsJsonAsync($"/api/recurring/{row.Id}", Recurring(j.SalaryId, 2500m, Today.AddDays(5))))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.RecurringTransactions.SingleAsync(r => r.Id == row.Id))).AmountMinor.Should().Be(250000);
        (await p.PostAsJsonAsync($"/api/recurring/{row.Id}/toggle", new { isActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.RecurringTransactions.SingleAsync(r => r.Id == row.Id))).IsActive.Should().BeFalse();
        (await p.DeleteAsync($"/api/recurring/{row.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.RecurringTransactions.AnyAsync(r => r.Id == row.Id))).Should().BeFalse();
    }

    [Fact]
    public async Task Partner_upcoming_bills_and_accounts_read_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-10");
        var p = await H.ClientForAsync(j.Partner);
        await H.SeedAsync(db =>
        {
            db.RecurringTransactions.Add(new RecurringTransaction
            {
                UserId = j.Ledger, CategoryId = j.GroceriesId, AmountMinor = 4200, Description = "Netflix",
                Frequency = RecurrenceFrequency.Monthly, StartDate = Today.AddDays(3), NextDueDate = Today.AddDays(3),
            });
            db.Transactions.Add(new Transaction
            {
                UserId = j.Ledger, CategoryId = j.SalaryId, AmountMinor = 100000, Date = Today.AddDays(-1),
            });
            return Task.CompletedTask;
        });

        var bills = (await JsonAsync(await p.GetAsync("/api/budget/upcoming-bills"))).EnumerateArray().ToList();
        bills.Should().ContainSingle(b => b.GetProperty("name").GetString() == "Netflix");

        var accounts = await JsonAsync(await p.GetAsync("/api/accounts"));
        accounts.GetProperty("checkingMinor").GetInt64().Should().Be(100000);
    }

    [Fact]
    public async Task Partner_reconcile_checking_writes_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-11");
        var p = await H.ClientForAsync(j.Partner);

        var res = await p.PostAsJsonAsync("/api/accounts/reconcile-checking",
            new { actualBalance = 50m, date = Today.ToString("yyyy-MM-dd") });

        res.StatusCode.Should().Be(HttpStatusCode.NoContent, await res.Content.ReadAsStringAsync());
        (await H.QueryAsync(db => db.Transactions.AnyAsync(t => t.UserId == j.Ledger && t.AmountMinor == 5000))).Should().BeTrue();
        (await H.QueryAsync(db => db.Transactions.AnyAsync(t => t.UserId == j.Partner))).Should().BeFalse();
    }

    [Fact]
    public async Task Partner_lock_and_autolock_write_the_ledgers_state()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-12");
        var p = await H.ClientForAsync(j.Partner);
        var l = await H.ClientForAsync(j.Ledger);

        (await JsonAsync(await p.PostAsJsonAsync("/api/budget/lock", new { @lock = true })))
            .GetProperty("locked").GetBoolean().Should().BeTrue();
        (await JsonAsync(await l.GetAsync("/api/budget/lock"))).GetProperty("locked").GetBoolean().Should().BeTrue();
        (await JsonAsync(await p.GetAsync("/api/budget/lock"))).GetProperty("locked").GetBoolean().Should().BeTrue();
        (await H.QueryAsync(db => db.BudgetMonthLocks.AnyAsync(x => x.UserId == j.Partner))).Should().BeFalse();

        (await JsonAsync(await p.PostAsJsonAsync("/api/settings/budget-autolock", new { enabled = true })))
            .GetProperty("autoLockEnabled").GetBoolean().Should().BeTrue();
        (await H.QueryAsync(db => db.Users.SingleAsync(u => u.Id == j.Ledger))).AutoLockNextMonthBudget.Should().BeTrue();
        (await H.QueryAsync(db => db.Users.SingleAsync(u => u.Id == j.Partner))).AutoLockNextMonthBudget.Should().BeFalse();
    }

    [Fact]
    public async Task Settings_while_joint_null_defaults_and_expose_joint_block()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-13");
        await H.SeedAsync(async db =>
        {
            var pu = await db.Users.SingleAsync(u => u.Id == j.Partner);
            pu.DefaultTransactionBudgetOwnerId = j.Ledger;
            pu.DefaultBudgetViewUserId = j.Ledger;
            var lu = await db.Users.SingleAsync(u => u.Id == j.Ledger);
            lu.AutoLockNextMonthBudget = true;
        });
        var p = await H.ClientForAsync(j.Partner);
        var l = await H.ClientForAsync(j.Ledger);

        var sp = await JsonAsync(await p.GetAsync("/api/settings"));
        sp.GetProperty("defaultTransactionBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        sp.GetProperty("defaultBudgetOwnerId").ValueKind.Should().Be(JsonValueKind.Null);
        sp.GetProperty("jointBudgets").GetArrayLength().Should().Be(0);
        sp.GetProperty("owners").GetArrayLength().Should().Be(1);
        sp.GetProperty("autoLockNextMonth").GetBoolean().Should().BeTrue();
        var jp = sp.GetProperty("joint");
        jp.GetProperty("status").GetString().Should().Be("Active");
        jp.GetProperty("partnerName").GetString().Should().Be("Alex");
        jp.GetProperty("ledgerIsMine").GetBoolean().Should().BeFalse();

        var jl = (await JsonAsync(await l.GetAsync("/api/settings"))).GetProperty("joint");
        jl.GetProperty("ledgerIsMine").GetBoolean().Should().BeTrue();
        jl.GetProperty("partnerName").GetString().Should().Be("Sam");
    }

    [Theory]
    [InlineData("   ", "Partner")]
    [InlineData("  Sam  ", "Sam")]
    public async Task Settings_joint_partner_name_falls_back_on_blank_and_is_trimmed(string displayName, string expected)
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-blank" + expected.Length + displayName.Length);
        await H.SeedAsync(async db => (await db.Users.SingleAsync(u => u.Id == j.Partner)).DisplayName = displayName);
        var l = await H.ClientForAsync(j.Ledger);

        var jl = (await JsonAsync(await l.GetAsync("/api/settings"))).GetProperty("joint");
        jl.GetProperty("partnerName").GetString().Should().Be(expected);
    }

    [Fact]
    public async Task Demoted_partner_settings_show_no_joint_block_and_own_autolock()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-16");
        await H.SeedAsync(async db =>
        {
            (await db.BudgetShares.SingleAsync(s => s.OwnerUserId == j.Ledger && s.MemberUserId == j.Partner))
                .Role = MyBudget.Features.Sharing.Domain.BudgetRole.Viewer;
            (await db.Users.SingleAsync(u => u.Id == j.Partner)).DefaultBudgetViewUserId = j.Ledger;
            (await db.Users.SingleAsync(u => u.Id == j.Ledger)).AutoLockNextMonthBudget = true;
        });
        var p = await H.ClientForAsync(j.Partner);

        var before = await JsonAsync(await p.GetAsync("/api/settings"));
        before.GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);
        before.GetProperty("defaultBudgetOwnerId").GetString().Should().Be(j.Ledger);   // a Viewer share keeps the pin
        before.GetProperty("autoLockNextMonth").GetBoolean().Should().BeFalse();       // P's own flag, not the ledger's

        (await JsonAsync(await p.PostAsJsonAsync("/api/settings/budget-autolock", new { enabled = true })))
            .GetProperty("autoLockEnabled").GetBoolean().Should().BeTrue();
        (await JsonAsync(await p.GetAsync("/api/settings"))).GetProperty("autoLockNextMonth").GetBoolean().Should().BeTrue();
        (await H.QueryAsync(db => db.Users.SingleAsync(u => u.Id == j.Partner))).AutoLockNextMonthBudget.Should().BeTrue();
    }

    [Fact]
    public async Task Settings_for_a_solo_user_has_null_joint_block()
    {
        const string solo = "jb4-14-solo";
        await H.SeedAsync(db => { db.Users.Add(TestData.User(solo)); return Task.CompletedTask; });
        var c = await H.ClientForAsync(solo);

        var s = await JsonAsync(await c.GetAsync("/api/settings"));

        s.TryGetProperty("joint", out var joint).Should().BeTrue();
        joint.ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Next_month_lock_state_reflects_the_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "jb4-15");
        var p = await H.ClientForAsync(j.Partner);
        var l = await H.ClientForAsync(j.Ledger);
        (await l.PostAsJsonAsync("/api/budget/lock", new { @lock = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        var state = await JsonAsync(await p.GetAsync("/api/budget/lock"));

        state.GetProperty("locked").GetBoolean().Should().BeTrue();
    }
}
