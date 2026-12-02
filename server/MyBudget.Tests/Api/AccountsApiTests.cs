using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class AccountsApiTests : IDisposable
{
    private readonly ApiTestHost _host = new(createSchema: true, configureServices: s =>
        s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero))));

    public void Dispose() => _host.Dispose();

    private static readonly string[] StateFields =
    [
        "checkingMinor", "lifetimeIncomeMinor", "lifetimeExpenseMinor", "netToSavingsMinor", "savingsTotalMinor",
        "totalAssetsMinor", "debtTotalMinor", "netWorthMinor", "owned", "shared",
    ];

    private async Task<HttpClient> CsrfClientAsync(string userId)
    {
        await _host.SeedAsync(db =>
        {
            if (!db.Users.Any(u => u.Id == userId))
                db.Users.Add(new AppUser { Id = userId, UserName = userId, NormalizedUserName = userId.ToUpperInvariant() });
            return Task.CompletedTask;
        });
        var client = await _host.CreateClientAsync(userId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    private async Task<AppDbContext> DbAsync() =>
        await _host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();

    private static async Task<JsonElement> AccountsAsync(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/accounts");

    private async Task SeedIncomeAsync(string userId, long minor)
    {
        await _host.SeedAsync(async db =>
        {
            var cat = new Category { UserId = userId, Name = "Salary", Kind = CategoryKind.Income };
            db.Categories.Add(cat);
            await db.SaveChangesAsync();
            db.Transactions.Add(new Transaction
            {
                UserId = userId, CategoryId = cat.Id, AmountMinor = minor, Currency = "CAD",
                Date = new DateOnly(2026, 11, 1), Type = TransactionType.Standard, Description = "Opening",
            });
            await db.SaveChangesAsync();
        });
    }

    private static async Task<int> CreateGoalAsync(HttpClient c, string name)
    {
        var res = await c.PostAsJsonAsync("/api/savings", new { name, target = (decimal?)null });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateDebtAsync(HttpClient c, string name, decimal principal)
    {
        var res = await c.PostAsJsonAsync("/api/debts", new { name, originalPrincipal = principal, currentBalance = (decimal?)null });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task Deposit(HttpClient c, int goalId, decimal amount)
    {
        var res = await c.PostAsJsonAsync($"/api/savings/{goalId}/adjust",
            new { amount, date = "2026-11-10", isWithdrawal = false, note = (string?)null });
        res.StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    private static Task<HttpResponseMessage> ReconcileAsync(HttpClient c, decimal actual) =>
        c.PostAsJsonAsync("/api/accounts/reconcile-checking", new { actualBalance = actual, date = "2026-11-12" });

    [Fact]
    public async Task Accounts_json_matches_contract()
    {
        var client = await CsrfClientAsync("acc-contract");
        await SeedIncomeAsync("acc-contract", 100_000);
        await CreateGoalAsync(client, "Trip");

        var state = await AccountsAsync(client);

        Names(state).Should().BeEquivalentTo(StateFields);
        Names(state.GetProperty("owned")[0]).Should().BeEquivalentTo(
            "id", "name", "balanceMinor", "targetMinor", "progress", "remainingMinor", "isOwned", "isArchived", "currency");
        state.GetProperty("shared").GetArrayLength().Should().Be(0);
        state.GetProperty("owned")[0].GetProperty("isOwned").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Net_worth_is_checking_plus_savings_minus_debts()
    {
        var client = await CsrfClientAsync("acc-networth");
        await SeedIncomeAsync("acc-networth", 100_000); // $1,000.00
        var goal = await CreateGoalAsync(client, "Trip");
        await Deposit(client, goal, 200m); // external deposit, Checking untouched
        await CreateDebtAsync(client, "Card", 150m);

        var s = await AccountsAsync(client);

        s.GetProperty("checkingMinor").GetInt64().Should().Be(100_000);
        s.GetProperty("lifetimeIncomeMinor").GetInt64().Should().Be(100_000);
        s.GetProperty("lifetimeExpenseMinor").GetInt64().Should().Be(0);
        s.GetProperty("netToSavingsMinor").GetInt64().Should().Be(0);
        s.GetProperty("savingsTotalMinor").GetInt64().Should().Be(20_000);
        s.GetProperty("totalAssetsMinor").GetInt64().Should().Be(120_000);
        s.GetProperty("debtTotalMinor").GetInt64().Should().Be(15_000);
        s.GetProperty("netWorthMinor").GetInt64().Should().Be(105_000);
    }

    [Fact]
    public async Task Other_users_goals_and_debts_do_not_count()
    {
        var other = await CsrfClientAsync("acc-other");
        await CreateGoalAsync(other, "Theirs");
        await CreateDebtAsync(other, "Theirs", 500m);
        var client = await CsrfClientAsync("acc-mine");

        var s = await AccountsAsync(client);

        s.GetProperty("savingsTotalMinor").GetInt64().Should().Be(0);
        s.GetProperty("debtTotalMinor").GetInt64().Should().Be(0);
        s.GetProperty("owned").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Checking_matches_between_savings_and_accounts_endpoints()
    {
        var client = await CsrfClientAsync("acc-match");
        await SeedIncomeAsync("acc-match", 100_000);
        var goal = await CreateGoalAsync(client, "Trip");
        var transfer = await client.PostAsJsonAsync("/api/savings/transfer",
            new { sourceKind = "Checking", fromAccountId = 0, toAccountId = goal, amount = 250m, memo = (string?)null });
        transfer.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var accounts = await AccountsAsync(client);
        var savings = await client.GetFromJsonAsync<JsonElement>("/api/savings");

        accounts.GetProperty("checkingMinor").GetInt64().Should().Be(75_000);
        savings.GetProperty("checkingMinor").GetInt64().Should().Be(75_000);
        accounts.GetProperty("netToSavingsMinor").GetInt64().Should().Be(25_000);
        accounts.GetProperty("savingsTotalMinor").GetInt64().Should().Be(25_000);
        // Net worth is unchanged by moving money between Checking and a goal.
        accounts.GetProperty("netWorthMinor").GetInt64().Should().Be(100_000);
    }

    [Fact]
    public async Task Reconcile_checking_up_and_down_posts_variance_and_hits_target()
    {
        var client = await CsrfClientAsync("acc-rec");
        await SeedIncomeAsync("acc-rec", 100_000);

        (await ReconcileAsync(client, 1_050m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AccountsAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(105_000);

        (await ReconcileAsync(client, 980.25m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await AccountsAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(98_025);

        // Checking may be negative (overdrawn).
        (await ReconcileAsync(client, -40.10m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var s = await AccountsAsync(client);
        s.GetProperty("checkingMinor").GetInt64().Should().Be(-4_010);

        // Re-running against the same figure is a no-op.
        (await ReconcileAsync(client, -40.10m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var db = await DbAsync();
        var rows = await db.Transactions.Include(t => t.Category)
            .Where(t => t.UserId == "acc-rec" && t.Description == "System Reconciliation True-Up")
            .OrderBy(t => t.Id).ToListAsync();
        rows.Select(r => (r.Category.Kind, r.AmountMinor)).Should().Equal(
            (CategoryKind.Income, 5_000L), (CategoryKind.Expense, 6_975L), (CategoryKind.Expense, 102_035L));
    }

    [Fact]
    public async Task Reconcile_checking_variance_category_is_archived_and_hidden_from_category_list()
    {
        var client = await CsrfClientAsync("acc-cat");
        await SeedIncomeAsync("acc-cat", 100_000);

        (await ReconcileAsync(client, 1_010m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReconcileAsync(client, 900m)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using (var db = await DbAsync())
        {
            var cats = await db.Categories.Where(c => c.UserId == "acc-cat" && c.Name.StartsWith("Reconciliation")).ToListAsync();
            cats.Select(c => (c.Name, c.Kind, c.IsArchived)).Should().BeEquivalentTo(new[]
            {
                ("Reconciliation (Credit)", CategoryKind.Income, true),
                ("Reconciliation (Debit)", CategoryKind.Expense, true),
            });
        }

        var list = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        list.EnumerateArray().Select(c => c.GetProperty("name").GetString())
            .Should().NotContain(n => n!.StartsWith("Reconciliation"));
        (await AccountsAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(90_000);
    }

    [Fact]
    public async Task Archived_goals_and_debts_excluded_from_totals_behaviour_is_pinned()
    {
        // The source sums the active lists only: archiving removes a goal's balance and a debt's balance from
        // the net-worth totals and from the "owned" list.
        var client = await CsrfClientAsync("acc-arch");
        var goal = await CreateGoalAsync(client, "Trip");
        await Deposit(client, goal, 100m);
        var debt = await CreateDebtAsync(client, "Card", 60m);
        (await AccountsAsync(client)).GetProperty("netWorthMinor").GetInt64().Should().Be(4_000);

        (await client.PostAsync($"/api/savings/{goal}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsync($"/api/debts/{debt}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var s = await AccountsAsync(client);
        s.GetProperty("savingsTotalMinor").GetInt64().Should().Be(0);
        s.GetProperty("debtTotalMinor").GetInt64().Should().Be(0);
        s.GetProperty("netWorthMinor").GetInt64().Should().Be(0);
        s.GetProperty("owned").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Reconcile_without_csrf_is_rejected()
    {
        await CsrfClientAsync("acc-csrf");
        var bare = await _host.CreateClientAsync("acc-csrf");

        var res = await ReconcileAsync(bare, 10m);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using var db = await DbAsync();
        (await db.Transactions.AnyAsync(t => t.UserId == "acc-csrf")).Should().BeFalse();
    }

    [Fact]
    public async Task Reconcile_with_more_than_two_decimals_is_a_400_and_changes_nothing()
    {
        var client = await CsrfClientAsync("acc-dec");
        await SeedIncomeAsync("acc-dec", 100_000);

        var res = await ReconcileAsync(client, 10.005m);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await AccountsAsync(client)).GetProperty("checkingMinor").GetInt64().Should().Be(100_000);
    }

    [Fact]
    public async Task Reconcile_variance_rows_count_in_the_budget_month_like_the_source()
    {
        // Pinned source behaviour: the variance rows are ordinary Standard transactions, so in the reconcile
        // date's month an upward true-up counts as income and a downward one as spend, and the archived
        // "Reconciliation (Debit)" category still shows as an expense row (the month report does not hide
        // archived categories). The credit category is income-kind, so it only feeds the income total.
        var client = await CsrfClientAsync("acc-month");
        await SeedIncomeAsync("acc-month", 100_000); // 2026-11-01, counts as income for November

        (await ReconcileAsync(client, 1_050m)).StatusCode.Should().Be(HttpStatusCode.NoContent); // +5_000 on 11-12
        var up = await client.GetFromJsonAsync<JsonElement>("/api/budget/month?year=2026&month=11");
        up.GetProperty("incomeMinor").GetInt64().Should().Be(105_000);
        up.GetProperty("spentMinor").GetInt64().Should().Be(0);
        SpentFor(up, "Reconciliation (Debit)").Should().BeNull();

        (await ReconcileAsync(client, 1_000m)).StatusCode.Should().Be(HttpStatusCode.NoContent); // -5_000 on 11-12
        var down = await client.GetFromJsonAsync<JsonElement>("/api/budget/month?year=2026&month=11");
        down.GetProperty("incomeMinor").GetInt64().Should().Be(105_000);
        down.GetProperty("spentMinor").GetInt64().Should().Be(5_000);
        SpentFor(down, "Reconciliation (Debit)").Should().Be(5_000);

        // Another month is untouched.
        var dec = await client.GetFromJsonAsync<JsonElement>("/api/budget/month?year=2026&month=12");
        dec.GetProperty("incomeMinor").GetInt64().Should().Be(0);
        SpentFor(dec, "Reconciliation (Debit)").Should().BeNull();
    }

    private static long? SpentFor(JsonElement month, string categoryName)
    {
        foreach (var group in month.GetProperty("groups").EnumerateArray())
            foreach (var row in group.GetProperty("categories").EnumerateArray())
                if (row.GetProperty("name").GetString() == categoryName)
                    return row.GetProperty("spentMinor").GetInt64();
        return null;
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"actualBalance\":\"abc\",\"date\":\"2026-11-12\"}")]
    [InlineData("{\"actualBalance\":50}")]
    [InlineData("{\"date\":\"2026-11-12\"}")]
    public async Task Reconcile_checking_with_missing_or_malformed_fields_is_a_400_and_writes_nothing(string json)
    {
        var client = await CsrfClientAsync("acc-bad-" + Math.Abs(json.GetHashCode()));
        var uid = "acc-bad-" + Math.Abs(json.GetHashCode());
        await SeedIncomeAsync(uid, 100_000);

        var res = await client.PostAsync("/api/accounts/reconcile-checking",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using var db = await DbAsync();
        (await db.Transactions.CountAsync(t => t.UserId == uid)).Should().Be(1, "only the seeded opening row exists");
        (await db.Categories.AnyAsync(c => c.UserId == uid && c.IsArchived)).Should().BeFalse();
    }

    [Fact]
    public async Task Goal_and_debt_reconcile_without_actual_balance_are_400_and_change_nothing()
    {
        var client = await CsrfClientAsync("acc-miss");
        var goal = await CreateGoalAsync(client, "Trip");
        await Deposit(client, goal, 80m);
        var debt = await CreateDebtAsync(client, "Card", 60m);

        var g = await client.PostAsJsonAsync($"/api/savings/{goal}/reconcile", new { date = "2026-11-12" });
        var d = await client.PostAsJsonAsync($"/api/debts/{debt}/reconcile", new { date = "2026-11-12" });

        g.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        d.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var s = await AccountsAsync(client);
        s.GetProperty("savingsTotalMinor").GetInt64().Should().Be(8_000);
        s.GetProperty("debtTotalMinor").GetInt64().Should().Be(6_000);
    }

    [Fact]
    public async Task Accounts_requires_authentication()
    {
        var anon = await _host.CreateClientAsync(null);
        (await anon.GetAsync("/api/accounts")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // ----- shared goals and debts, joint ledger -----

    [Fact]
    public async Task Shared_goals_are_listed_under_shared_and_shared_goals_and_debts_stay_out_of_net_worth()
    {
        var owner = await CsrfClientAsync("accs-owner");
        var goal = await CreateGoalAsync(owner, "Joint trip");
        await Deposit(owner, goal, 300m);
        var debt = await CreateDebtAsync(owner, "Mortgage", 800m);
        var member = await CsrfClientAsync("accs-member");
        await SeedIncomeAsync("accs-member", 100_000);
        var own = await CreateGoalAsync(member, "Mine");
        await Deposit(member, own, 50m);
        await _host.SeedAsync(db =>
        {
            db.SavingsAccountMembers.Add(new MyBudget.Features.Sharing.Domain.SavingsAccountMember
            {
                SavingsAccountId = goal, UserId = "accs-member",
                Role = MyBudget.Features.Sharing.Domain.SavingsAccountRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            db.DebtMembers.Add(new MyBudget.Features.Sharing.Domain.DebtMember
            {
                DebtId = debt, UserId = "accs-member",
                Role = MyBudget.Features.Sharing.Domain.DebtRole.Viewer, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });

        var s = await AccountsAsync(member);

        s.GetProperty("owned").EnumerateArray().Select(g => g.GetProperty("id").GetInt32()).Should().Equal(own);
        var shared = s.GetProperty("shared").EnumerateArray().ToList();
        shared.Should().ContainSingle().Which.GetProperty("id").GetInt32().Should().Be(goal);
        shared[0].GetProperty("isOwned").GetBoolean().Should().BeFalse();
        s.GetProperty("savingsTotalMinor").GetInt64().Should().Be(5_000);
        s.GetProperty("debtTotalMinor").GetInt64().Should().Be(0);
        s.GetProperty("netWorthMinor").GetInt64().Should().Be(105_000);
        var o = await AccountsAsync(owner);
        o.GetProperty("savingsTotalMinor").GetInt64().Should().Be(30_000);
        o.GetProperty("debtTotalMinor").GetInt64().Should().Be(80_000);
        o.GetProperty("shared").GetArrayLength().Should().Be(0);
    }

    private async Task<HttpClient> PartnerClientAsync(JointSeed.Joint j)
    {
        var client = await _host.CreateClientAsync(j.Partner);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await _host.GetCsrfTokenAsync(client));
        return client;
    }

    [Fact]
    public async Task A_joint_partner_sees_and_reconciles_the_joint_ledgers_checking()
    {
        var j = await JointSeed.SeedActiveAsync(_host, "accj");
        await _host.SeedAsync(db =>
        {
            db.Transactions.Add(new Transaction
            {
                UserId = j.Ledger, CategoryId = j.SalaryId, AmountMinor = 100_000, Currency = "CAD",
                Date = new DateOnly(2026, 11, 1), Type = TransactionType.Standard,
            });
            return Task.CompletedTask;
        });
        var partner = await PartnerClientAsync(j);

        (await AccountsAsync(partner)).GetProperty("checkingMinor").GetInt64().Should().Be(100_000);

        (await ReconcileAsync(partner, 1_050m)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AccountsAsync(partner)).GetProperty("checkingMinor").GetInt64().Should().Be(105_000);
        await using var db = await DbAsync();
        var row = await db.Transactions.SingleAsync(t => t.Description == "System Reconciliation True-Up");
        row.UserId.Should().Be(j.Ledger);
        row.CreatedByUserId.Should().Be(j.Partner);
        (await db.Transactions.AnyAsync(t => t.UserId == j.Partner)).Should().BeFalse("nothing lands in the partner's personal ledger");
    }
}
