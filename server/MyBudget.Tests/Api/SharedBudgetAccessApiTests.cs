using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>
/// Who may read and write whose budget over the API: the budget owner, a family member by their role, and
/// a joint budget partner by the Editor share that backs the joint budget. Seeds a joint budget (Alex's
/// budget, partner Sam, an unrelated stranger) with <see cref="JointSeed"/>.
/// </summary>
[Collection(ApiHostCollection.Name)]
public sealed class SharedBudgetAccessApiTests : IDisposable
{
    private const string NoAccess = "You don't have access to that budget.";
    private static readonly string Today = DateTime.UtcNow.ToString("yyyy-MM-dd");

    private readonly ApiTestHost _host = new(createSchema: true);

    public void Dispose() => _host.Dispose();

    private async Task<HttpClient> ClientAsync(string userId)
    {
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    private async Task<AppDbContext> DbAsync() =>
        await _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    /// <summary>A family member who holds only a Viewer share on Alex's budget (no joint budget).</summary>
    private async Task<string> SeedViewerAsync(JointSeed.Joint j)
    {
        var viewer = $"{j.Ledger}-viewer";
        await _host.SeedAsync(db =>
        {
            var u = TestData.User(viewer); u.DisplayName = "Vic";
            db.Users.Add(u);
            db.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = j.Ledger, MemberUserId = viewer, Role = BudgetRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });
        return viewer;
    }

    private async Task<int> SeedLedgerTransactionAsync(JointSeed.Joint j)
    {
        Transaction tx = null!;
        await _host.SeedAsync(db =>
        {
            tx = new Transaction { UserId = j.Ledger, CategoryId = j.GroceriesId, AmountMinor = 1000, Date = DateOnly.Parse(Today) };
            db.Transactions.Add(tx);
            return Task.CompletedTask;
        });
        return tx.Id;
    }

    private static async Task AssertNoAccessAsync(HttpResponseMessage res)
    {
        res.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().Be(NoAccess);
    }

    /// <summary>Every write route that can name another owner's budget, aimed at <paramref name="owner"/>.</summary>
    private static Dictionary<string, Func<HttpClient, JointSeed.Joint, int, string, Task<HttpResponseMessage>>> OwnerWrites =>
        new()
        {
            ["cap"] = (c, j, _, o) => c.PostAsJsonAsync("/api/budget/cap",
                new { categoryId = j.GroceriesId, year = 2026, month = 11, limit = 50, enableCarryOver = false, ownerId = o }),
            ["default"] = (c, j, _, o) => c.PostAsJsonAsync("/api/budget/default",
                new { categoryId = j.GroceriesId, amount = 50, enableCarryOver = false, ownerId = o }),
            ["copy-previous"] = (c, _, _, o) => c.PostAsJsonAsync("/api/budget/copy-previous",
                new { year = 2026, month = 11, ownerId = o }),
            ["carry-plan"] = (c, j, _, o) => c.PostAsJsonAsync("/api/budget/carry-plan", new
            {
                categoryId = j.GroceriesId, year = 2026, month = 11, mode = "Fresh", months = Array.Empty<object>(),
                limit = 50, keepStart = false, ownerId = o,
            }),
            ["transaction-add"] = (c, j, _, o) => c.PostAsJsonAsync("/api/transactions",
                new { amount = 5, categoryId = j.GroceriesId, date = Today, ownerId = o }),
            ["transaction-edit"] = (c, j, txId, o) => c.PutAsJsonAsync($"/api/transactions/{txId}",
                new { amount = 99, categoryId = j.GroceriesId, date = Today, ownerId = o }),
            ["transaction-delete"] = (c, _, txId, o) => c.DeleteAsync($"/api/transactions/{txId}?ownerId={o}"),
        };

    public static TheoryData<string> OwnerWriteRoutes =>
        ["cap", "default", "copy-previous", "carry-plan", "transaction-add", "transaction-edit", "transaction-delete"];

    private async Task AssertLedgerUntouchedAsync(JointSeed.Joint j, int txId)
    {
        await using var db = await DbAsync();
        (await db.Budgets.AnyAsync(b => b.UserId == j.Ledger)).Should().BeFalse();
        (await db.CarryOverPlans.AnyAsync(p => p.UserId == j.Ledger)).Should().BeFalse();
        (await db.Categories.SingleAsync(c => c.Id == j.GroceriesId)).DefaultBudgetMinor.Should().Be(0);
        var txs = await db.Transactions.Where(t => t.UserId == j.Ledger).ToListAsync();
        txs.Should().ContainSingle().Which.Should().Match<Transaction>(t => t.Id == txId && t.AmountMinor == 1000);
    }

    [Theory]
    [MemberData(nameof(OwnerWriteRoutes))]
    public async Task Stranger_ownerId_gets_403_and_changes_nothing(string route)
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sa");
        var txId = await SeedLedgerTransactionAsync(j);
        var client = await ClientAsync(j.Stranger);

        await AssertNoAccessAsync(await OwnerWrites[route](client, j, txId, j.Ledger));

        await AssertLedgerUntouchedAsync(j, txId);
    }

    [Theory]
    [MemberData(nameof(OwnerWriteRoutes))]
    public async Task Viewer_can_read_but_every_write_is_403(string route)
    {
        var j = await JointSeed.SeedActiveAsync(_host, "va");
        var txId = await SeedLedgerTransactionAsync(j);
        var viewer = await SeedViewerAsync(j);
        var client = await ClientAsync(viewer);

        (await client.GetAsync($"/api/budget/month?year=2026&month=11&ownerId={j.Ledger}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/budget/report?year=2026&month=11&ownerId={j.Ledger}");
        report.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await client.GetFromJsonAsync<JsonElement>($"/api/categories?ownerId={j.Ledger}"))
            .EnumerateArray().Select(c => c.GetProperty("name").GetString()).Should().Contain("Groceries");
        (await client.GetAsync($"/api/budget/carry-history?categoryId={j.GroceriesId}&year=2026&month=11&ownerId={j.Ledger}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var ledger = await client.GetFromJsonAsync<JsonElement>($"/api/transactions?ownerId={j.Ledger}");
        ledger.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        ledger.GetProperty("items").GetArrayLength().Should().Be(1);

        await AssertNoAccessAsync(await OwnerWrites[route](client, j, txId, j.Ledger));

        await AssertLedgerUntouchedAsync(j, txId);
    }

    [Fact]
    public async Task Stranger_cannot_read_another_budget()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sr");
        var client = await ClientAsync(j.Stranger);

        foreach (var path in new[]
        {
            $"/api/budget/month?year=2026&month=11&ownerId={j.Ledger}",
            $"/api/budget/report?year=2026&month=11&ownerId={j.Ledger}",
            $"/api/budget/carry-history?categoryId={j.GroceriesId}&year=2026&month=11&ownerId={j.Ledger}",
            $"/api/categories?ownerId={j.Ledger}",
            $"/api/transactions?ownerId={j.Ledger}",
        })
            await AssertNoAccessAsync(await client.GetAsync(path));
    }

    [Fact]
    public async Task Writes_without_ownerId_only_ever_touch_the_callers_own_budget()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "sw");
        var client = await ClientAsync(j.Stranger);

        // Another budget's category or schedule id is simply not found in the stranger's own budget.
        (await client.PutAsJsonAsync($"/api/categories/{j.GroceriesId}", new { name = "Hacked", colorHex = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsync($"/api/categories/{j.GroceriesId}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync("/api/categories", new { name = "Mine", kind = "Expense" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/budget/lock", new { @lock = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        await using var db = await DbAsync();
        (await db.Categories.Where(c => c.UserId == j.Ledger).Select(c => new { c.Name, c.IsArchived }).ToListAsync())
            .Should().BeEquivalentTo([new { Name = "Groceries", IsArchived = false }, new { Name = "Salary", IsArchived = false }]);
        (await db.Categories.AnyAsync(c => c.UserId == j.Stranger && c.Name == "Mine")).Should().BeTrue();
        (await db.BudgetMonthLocks.AnyAsync(l => l.UserId == j.Ledger)).Should().BeFalse();
        (await db.BudgetMonthLocks.AnyAsync(l => l.UserId == j.Stranger)).Should().BeTrue();
    }

    [Fact]
    public async Task Partner_writes_into_the_joint_budget_and_is_stamped()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "pw");
        var client = await ClientAsync(j.Partner);

        (await client.PostAsJsonAsync("/api/transactions", new { amount = 12, categoryId = j.GroceriesId, date = Today }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/categories", new { name = "Fun", kind = "Expense" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/recurring", new
        {
            categoryId = j.SalaryId, amount = 100, frequency = "Monthly", startDate = Today,
        })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = j.GroceriesId, year = 2026, month = 12, limit = 80, enableCarryOver = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/budget/lock", new { @lock = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        await using var db = await DbAsync();
        var spent = await db.Transactions.SingleAsync(t => t.CategoryId == j.GroceriesId);
        (spent.UserId, spent.CreatedByUserId).Should().Be((j.Ledger, j.Partner));
        (await db.Categories.AnyAsync(c => c.UserId == j.Ledger && c.Name == "Fun")).Should().BeTrue();
        (await db.RecurringTransactions.SingleAsync()).Should().Match<RecurringTransaction>(r => r.UserId == j.Ledger && r.CreatedByUserId == j.Partner);
        (await db.Budgets.SingleAsync()).UserId.Should().Be(j.Ledger);
        (await db.BudgetMonthLocks.SingleAsync()).Should().Match<BudgetMonthLock>(l => l.UserId == j.Ledger && l.LockedByUserId == j.Partner);

        // The generated paycheck row is stamped too; read the grocery row's logger as each side sees it.
        static string? LoggedBy(JsonElement page) => page.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("categoryName").GetString() == "Groceries").GetProperty("loggedBy").GetString();
        LoggedBy(await (await ClientAsync(j.Ledger)).GetFromJsonAsync<JsonElement>("/api/transactions")).Should().Be("Sam");
        LoggedBy(await client.GetFromJsonAsync<JsonElement>("/api/transactions")).Should().Be("You");
    }

    [Fact]
    public async Task Partner_demoted_to_viewer_falls_back_to_own_budget()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "pd");
        var txId = await SeedLedgerTransactionAsync(j);
        int partnerCategory;
        await using (var db = await DbAsync())
        {
            partnerCategory = (await db.Categories.SingleAsync(c => c.UserId == j.Partner)).Id;
            (await db.BudgetShares.SingleAsync(s => s.MemberUserId == j.Partner)).Role = BudgetRole.Viewer;
            await db.SaveChangesAsync();
        }
        var client = await ClientAsync(j.Partner);

        // Defaults resolve to the partner's own budget again: no joint routing, no write access to Alex's.
        (await client.PostAsJsonAsync("/api/transactions", new { amount = 7, categoryId = partnerCategory, date = Today }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/transactions", new { amount = 7, categoryId = j.GroceriesId, date = Today }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AssertNoAccessAsync(await client.PostAsJsonAsync("/api/transactions",
            new { amount = 7, categoryId = j.GroceriesId, date = Today, ownerId = j.Ledger }));
        await AssertNoAccessAsync(await client.DeleteAsync($"/api/transactions/{txId}?ownerId={j.Ledger}"));
        (await client.GetFromJsonAsync<JsonElement>("/api/categories/all"))
            .EnumerateArray().Select(c => c.GetProperty("name").GetString()).Should().Equal("P-Food");
        var own = await client.GetFromJsonAsync<JsonElement>("/api/transactions");
        own.GetProperty("items").GetArrayLength().Should().Be(1);
        var asViewer = await client.GetFromJsonAsync<JsonElement>($"/api/transactions?ownerId={j.Ledger}");
        asViewer.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await client.GetFromJsonAsync<JsonElement>("/api/settings")).GetProperty("joint").ValueKind.Should().Be(JsonValueKind.Null);

        await using var check = await DbAsync();
        (await check.Transactions.CountAsync(t => t.UserId == j.Ledger)).Should().Be(1);
    }

    [Fact]
    public async Task Revoked_share_takes_effect_on_the_very_next_request()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "rv");
        var viewer = await SeedViewerAsync(j);
        var client = await ClientAsync(viewer);
        (await client.GetAsync($"/api/transactions?ownerId={j.Ledger}")).StatusCode.Should().Be(HttpStatusCode.OK);

        await using (var db = await DbAsync())
        {
            db.BudgetShares.Remove(await db.BudgetShares.SingleAsync(s => s.MemberUserId == viewer));
            await db.SaveChangesAsync();
        }

        await AssertNoAccessAsync(await client.GetAsync($"/api/transactions?ownerId={j.Ledger}"));
    }

    [Fact]
    public async Task Editor_member_writes_to_the_owners_budget_through_ownerId_without_a_joint_budget()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "em");
        var editor = $"{j.Ledger}-editor";
        await _host.SeedAsync(db =>
        {
            db.Users.Add(TestData.User(editor));
            db.BudgetShares.Add(new BudgetShare
            {
                OwnerUserId = j.Ledger, MemberUserId = editor, Role = BudgetRole.Editor, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });
        var client = await ClientAsync(editor);

        (await client.PostAsJsonAsync("/api/budget/cap",
            new { categoryId = j.GroceriesId, year = 2026, month = 11, limit = 60, enableCarryOver = false, ownerId = j.Ledger }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync("/api/transactions",
            new { amount = 5, categoryId = j.GroceriesId, date = Today, ownerId = j.Ledger })).StatusCode.Should().Be(HttpStatusCode.OK);
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/budget/report?year=2026&month=11&ownerId={j.Ledger}");
        report.GetProperty("canEdit").GetBoolean().Should().BeTrue();

        await using var db = await DbAsync();
        (await db.Budgets.SingleAsync()).Should().Match<Budget>(b => b.UserId == j.Ledger && b.LimitMinor == 6000);
        (await db.Transactions.SingleAsync()).Should().Match<Transaction>(t => t.UserId == j.Ledger && t.CreatedByUserId == editor);
    }
}
