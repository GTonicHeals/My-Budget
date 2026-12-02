using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class RecurringApiTests : IDisposable
{
    // "Today" for these tests: 2026-11-15 (UTC).
    private readonly ApiTestHost _host = new(createSchema: true, configureServices: s =>
        s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero))));

    public void Dispose() => _host.Dispose();

    private static readonly string[] StateFields = ["items", "savingsOptions", "debtOptions"];

    private static readonly string[] ItemFields =
    [
        "id", "categoryId", "categoryName", "kind", "amountMinor", "frequency", "startDate", "nextDueDate",
        "isActive", "description", "savingsAccountId", "savingsAccountName", "savingsAllocationAmountMinor",
        "savingsAllocationPercentage", "debtId", "debtName", "debtAllocationAmountMinor",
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

    private static async Task<int> CategoryIdAsync(HttpClient client, string name)
    {
        var list = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        return list.EnumerateArray().Single(c => c.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();
    }

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).ToArray();

    // The frontend's SaveRecurringInput, field for field.
    private static object Body(
        int categoryId, decimal amount = 25m, string frequency = "Monthly", string startDate = "2026-12-01",
        string? description = null, int? savingsAccountId = null, int? debtId = null) => new
        {
            categoryId,
            amount,
            frequency,
            startDate,
            description,
            savingsAccountId,
            savingsAllocationAmount = (decimal?)null,
            savingsAllocationPercentage = (decimal?)null,
            debtId,
            debtAllocationAmount = (decimal?)null,
        };

    private static async Task<JsonElement> StateAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/recurring");

    private static async Task<List<JsonElement>> ItemsAsync(HttpClient client) =>
        (await StateAsync(client)).GetProperty("items").EnumerateArray().ToList();

    private async Task<AppDbContext> DbAsync() =>
        await ((IDbContextFactory<AppDbContext>)_host.Services.GetService(typeof(IDbContextFactory<AppDbContext>))!).CreateDbContextAsync();

    [Fact]
    public async Task State_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        (await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "BiWeekly", "2026-12-01", "Rent")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var state = await StateAsync(client);

        Names(state).Should().BeEquivalentTo(StateFields);
        var item = state.GetProperty("items").EnumerateArray().Single();
        Names(item).Should().BeEquivalentTo(ItemFields);
        item.GetProperty("frequency").ValueKind.Should().Be(JsonValueKind.String);
        item.GetProperty("frequency").GetString().Should().Be("BiWeekly");
        item.GetProperty("kind").GetString().Should().Be("Expense");
        item.GetProperty("startDate").GetString().Should().Be("2026-12-01");
        item.GetProperty("nextDueDate").GetString().Should().Be("2026-12-01");
        foreach (var f in new[]
        {
            "savingsAccountId", "savingsAccountName", "savingsAllocationAmountMinor",
            "savingsAllocationPercentage", "debtId", "debtName", "debtAllocationAmountMinor",
        })
            item.GetProperty(f).ValueKind.Should().Be(JsonValueKind.Null, f);
        state.GetProperty("savingsOptions").ValueKind.Should().Be(JsonValueKind.Array);
        state.GetProperty("savingsOptions").GetArrayLength().Should().Be(0);
        state.GetProperty("debtOptions").ValueKind.Should().Be(JsonValueKind.Array);
        state.GetProperty("debtOptions").GetArrayLength().Should().Be(0);
    }

    [Theory]
    [InlineData("Weekly")]
    [InlineData("BiWeekly")]
    [InlineData("Monthly")]
    [InlineData("Annually")]
    public async Task Frequency_uses_the_frontend_spelling_both_ways(string frequency)
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");

        (await client.PostAsJsonAsync("/api/recurring", Body(housing, frequency: frequency)))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await ItemsAsync(client)).Single().GetProperty("frequency").GetString().Should().Be(frequency);
    }

    [Fact]
    public async Task Unknown_frequency_is_400_and_saves_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");

        (await client.PostAsJsonAsync("/api/recurring", Body(housing, frequency: "Fortnightly")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await ItemsAsync(client)).Should().BeEmpty();
    }

    [Fact]
    public async Task Integer_frequency_is_400_and_saves_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        var json = $$"""{"categoryId":{{housing}},"amount":25,"frequency":9,"startDate":"2026-12-01"}""";

        var res = await client.PostAsync("/api/recurring", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ItemsAsync(client)).Should().BeEmpty();
        await using var db = await DbAsync();
        (await db.RecurringTransactions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Missing_or_too_old_start_date_is_400_and_a_year_ago_is_allowed()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        var missing = $$"""{"categoryId":{{housing}},"amount":25,"frequency":"Monthly"}""";

        var res = await client.PostAsync("/api/recurring", new StringContent(missing, System.Text.Encoding.UTF8, "application/json"));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Pick a start date within the last year.");

        (await client.PostAsJsonAsync("/api/recurring", Body(housing, startDate: "2024-11-15")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ItemsAsync(client)).Should().BeEmpty();

        (await client.PostAsJsonAsync("/api/recurring", Body(housing, startDate: "2025-11-15")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Put_on_an_old_item_that_keeps_its_start_date_is_allowed()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "Monthly", "2026-12-01"));
        var id = (await ItemsAsync(client)).Single().GetProperty("id").GetInt32();
        await using (var db = await DbAsync())
            await db.Database.ExecuteSqlRawAsync("UPDATE RecurringTransactions SET StartDate = '2020-12-01', NextDueDate = '2026-12-01'");

        (await client.PutAsJsonAsync($"/api/recurring/{id}", Body(housing, 99m, "Monthly", "2020-12-01")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.PutAsJsonAsync($"/api/recurring/{id}", Body(housing, 99m, "Monthly", "2020-12-02")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Upcoming_bills_generates_whatever_is_due_first()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "Monthly", "2026-12-14", "Rent"));
        // Make it due yesterday without going through the API, as the passage of time would.
        await using (var db = await DbAsync())
            await db.Database.ExecuteSqlRawAsync("UPDATE RecurringTransactions SET NextDueDate = '2026-11-14'");

        var bills = await client.GetFromJsonAsync<JsonElement>("/api/budget/upcoming-bills?days=45");

        bills.EnumerateArray().Select(b => b.GetProperty("date").GetString()).Should().Equal("2026-12-14");
        await using var after = await DbAsync();
        (await after.Transactions.Select(t => t.Date).ToListAsync()).Should().Equal(new DateOnly(2026, 11, 14));
    }

    [Fact]
    public async Task Create_then_list_round_trips()
    {
        var client = await CsrfClientAsync("user-a");
        var salary = await CategoryIdAsync(client, "Salary");

        (await client.PostAsJsonAsync("/api/recurring", Body(salary, 1234.56m, "Weekly", "2026-12-07", "Pay")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var item = (await ItemsAsync(client)).Single();
        item.GetProperty("categoryId").GetInt32().Should().Be(salary);
        item.GetProperty("categoryName").GetString().Should().Be("Salary");
        item.GetProperty("kind").GetString().Should().Be("Income");
        item.GetProperty("amountMinor").GetInt64().Should().Be(123456);
        item.GetProperty("description").GetString().Should().Be("Pay");
        item.GetProperty("isActive").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Update_changes_the_item_and_toggle_pauses_it()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        var utilities = await CategoryIdAsync(client, "Utilities");
        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "Monthly", "2026-12-01"));
        var id = (await ItemsAsync(client)).Single().GetProperty("id").GetInt32();

        (await client.PutAsJsonAsync($"/api/recurring/{id}", Body(utilities, 40.5m, "Weekly", "2026-12-02", "Power")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PostAsJsonAsync($"/api/recurring/{id}/toggle", new { isActive = false }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var item = (await ItemsAsync(client)).Single();
        item.GetProperty("categoryName").GetString().Should().Be("Utilities");
        item.GetProperty("amountMinor").GetInt64().Should().Be(4050);
        item.GetProperty("frequency").GetString().Should().Be("Weekly");
        item.GetProperty("description").GetString().Should().Be("Power");
        item.GetProperty("isActive").GetBoolean().Should().BeFalse();

        (await client.DeleteAsync($"/api/recurring/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ItemsAsync(client)).Should().BeEmpty();
    }

    private async Task<(int Goal, int Debt)> SeedTargetsAsync(string userId, bool archived = false)
    {
        int goal = 0, debt = 0;
        await _host.SeedAsync(db =>
        {
            var g = new MyBudget.Features.Savings.Domain.SavingsAccount { UserId = userId, Name = "Trip", IsArchived = archived };
            var d = new MyBudget.Features.Debts.Domain.Debt
            {
                UserId = userId, Name = "Loan", OriginalPrincipalMinor = 50_000, CurrentBalanceMinor = 50_000, IsArchived = archived,
            };
            db.AddRange(g, d);
            return Task.CompletedTask;
        });
        await using var ctx = await DbAsync();
        goal = await ctx.SavingsAccounts.Where(x => x.UserId == userId).OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync();
        debt = await ctx.Debts.Where(x => x.UserId == userId).OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync();
        return (goal, debt);
    }

    private static object AllocBody(int categoryId, int? goal, decimal? flat, decimal? pct, int? debt, decimal? debtFlat,
        string startDate = "2026-12-01") => new
        {
            categoryId, amount = 3000m, frequency = "Monthly", startDate, description = "Pay",
            savingsAccountId = goal, savingsAllocationAmount = flat, savingsAllocationPercentage = pct,
            debtId = debt, debtAllocationAmount = debtFlat,
        };

    [Fact]
    public async Task Create_with_foreign_or_archived_savings_goal_is_400_and_saves_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        await CsrfClientAsync("user-b");
        var (foreignGoal, _) = await SeedTargetsAsync("user-b");
        var (archivedGoal, _) = await SeedTargetsAsync("user-a", archived: true);
        var salary = await CategoryIdAsync(client, "Salary");

        foreach (var id in new[] { foreignGoal, archivedGoal, 9999 })
        {
            var res = await client.PostAsJsonAsync("/api/recurring", AllocBody(salary, id, 100m, null, null, null));
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
                .Should().Be("That savings goal isn't available.");
        }
        await using var db = await DbAsync();
        (await db.RecurringTransactions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Create_with_foreign_or_archived_debt_is_400_and_saves_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        await CsrfClientAsync("user-b");
        var (_, foreignDebt) = await SeedTargetsAsync("user-b");
        var (_, archivedDebt) = await SeedTargetsAsync("user-a", archived: true);
        var salary = await CategoryIdAsync(client, "Salary");

        foreach (var id in new[] { foreignDebt, archivedDebt, 9999 })
        {
            var res = await client.PostAsJsonAsync("/api/recurring", AllocBody(salary, null, null, null, id, 50m));
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
                .Should().Be("That debt isn't available.");
        }
        (await ItemsAsync(client)).Should().BeEmpty();
    }

    [Fact]
    public async Task Update_to_foreign_goal_or_debt_is_400_and_changes_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        await CsrfClientAsync("user-b");
        var (foreignGoal, foreignDebt) = await SeedTargetsAsync("user-b");
        var housing = await CategoryIdAsync(client, "Housing");
        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m));
        var id = (await ItemsAsync(client)).Single().GetProperty("id").GetInt32();

        (await client.PutAsJsonAsync($"/api/recurring/{id}", AllocBody(housing, foreignGoal, 1m, null, null, null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync($"/api/recurring/{id}", AllocBody(housing, null, null, null, foreignDebt, 1m)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var item = (await ItemsAsync(client)).Single();
        item.GetProperty("amountMinor").GetInt64().Should().Be(2500);
        item.GetProperty("savingsAccountId").ValueKind.Should().Be(JsonValueKind.Null);
        item.GetProperty("debtId").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Allocation_on_an_expense_item_or_with_bad_amounts_is_400_and_saves_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var (goal, debt) = await SeedTargetsAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        var salary = await CategoryIdAsync(client, "Salary");

        (await client.PostAsJsonAsync("/api/recurring", AllocBody(housing, goal, 10m, null, null, null)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var expenseDebt = await client.PostAsJsonAsync("/api/recurring", AllocBody(housing, null, null, null, debt, 10m));
        expenseDebt.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await expenseDebt.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Only income can be split to a savings goal or debt.");
        foreach (var body in new[]
        {
            AllocBody(salary, goal, null, -1m, null, null),
            AllocBody(salary, goal, null, 101m, null, null),
            AllocBody(salary, goal, -5m, null, null, null),
            AllocBody(salary, null, null, null, debt, -5m),
        })
            (await client.PostAsJsonAsync("/api/recurring", body)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await ItemsAsync(client)).Should().BeEmpty();
    }

    [Fact]
    public async Task Recurring_state_lists_options_and_allocation_names()
    {
        var client = await CsrfClientAsync("user-a");
        await CsrfClientAsync("user-b");
        var (goal, debt) = await SeedTargetsAsync("user-a");
        await SeedTargetsAsync("user-b");
        await SeedTargetsAsync("user-a", archived: true);
        var salary = await CategoryIdAsync(client, "Salary");
        (await client.PostAsJsonAsync("/api/recurring", AllocBody(salary, goal, null, 10m, debt, 50m, "2026-12-20")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var state = await StateAsync(client);

        Names(state).Should().BeEquivalentTo(StateFields);
        var item = state.GetProperty("items").EnumerateArray().Single();
        Names(item).Should().BeEquivalentTo(ItemFields);
        item.GetProperty("savingsAccountId").GetInt32().Should().Be(goal);
        item.GetProperty("savingsAccountName").GetString().Should().Be("Trip");
        item.GetProperty("savingsAllocationAmountMinor").ValueKind.Should().Be(JsonValueKind.Null);
        item.GetProperty("savingsAllocationPercentage").GetDecimal().Should().Be(10m);
        item.GetProperty("debtId").GetInt32().Should().Be(debt);
        item.GetProperty("debtName").GetString().Should().Be("Loan");
        item.GetProperty("debtAllocationAmountMinor").GetInt64().Should().Be(5000);

        var goals = state.GetProperty("savingsOptions").EnumerateArray().ToList();
        goals.Should().ContainSingle();
        Names(goals[0]).Should().BeEquivalentTo(["id", "name"]);
        goals[0].GetProperty("id").GetInt32().Should().Be(goal);
        var debts = state.GetProperty("debtOptions").EnumerateArray().ToList();
        debts.Should().ContainSingle();
        Names(debts[0]).Should().BeEquivalentTo(["id", "name", "balanceMinor"]);
        debts[0].GetProperty("balanceMinor").GetInt64().Should().Be(50_000);
    }

    [Fact]
    public async Task Creating_a_due_allocated_income_item_posts_the_allocation()
    {
        var client = await CsrfClientAsync("user-a");
        var (goal, debt) = await SeedTargetsAsync("user-a");
        var salary = await CategoryIdAsync(client, "Salary");

        (await client.PostAsJsonAsync("/api/recurring", AllocBody(salary, goal, 200m, null, debt, 100m, "2026-11-15")))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using var db = await DbAsync();
        (await db.Transactions.SingleAsync(t => t.UserId == "user-a")).AmountMinor.Should().Be(270_000);
        (await db.SavingsAccounts.SingleAsync(g => g.Id == goal)).CurrentBalanceMinor.Should().Be(20_000);
        (await db.Debts.SingleAsync(d => d.Id == debt)).CurrentBalanceMinor.Should().Be(40_000);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1.005)]
    public async Task Create_with_sub_cent_or_non_positive_amount_is_400(double amount)
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");

        var res = await client.PostAsJsonAsync("/api/recurring", Body(housing, (decimal)amount));

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString().Should().NotBeNullOrWhiteSpace();
        (await ItemsAsync(client)).Should().BeEmpty();
    }

    [Fact]
    public async Task Create_in_another_users_category_is_400()
    {
        var a = await CsrfClientAsync("user-a");
        var aCategory = await CategoryIdAsync(a, "Housing");
        var b = await CsrfClientAsync("user-b");

        var res = await b.PostAsJsonAsync("/api/recurring", Body(aCategory));

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await using var db = await DbAsync();
        (await db.RecurringTransactions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Toggle_update_delete_on_another_users_item_is_404_and_changes_nothing()
    {
        var a = await CsrfClientAsync("user-a");
        var aCategory = await CategoryIdAsync(a, "Housing");
        await a.PostAsJsonAsync("/api/recurring", Body(aCategory, 25m));
        var id = (await ItemsAsync(a)).Single().GetProperty("id").GetInt32();
        var b = await CsrfClientAsync("user-b");
        var bCategory = await CategoryIdAsync(b, "Housing");

        (await b.PostAsJsonAsync($"/api/recurring/{id}/toggle", new { isActive = false })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.PutAsJsonAsync($"/api/recurring/{id}", Body(bCategory, 99m))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.DeleteAsync($"/api/recurring/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.PostAsJsonAsync("/api/recurring/99999/toggle", new { isActive = false })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var item = (await ItemsAsync(a)).Single();
        item.GetProperty("amountMinor").GetInt64().Should().Be(2500);
        item.GetProperty("isActive").GetBoolean().Should().BeTrue();
        (await ItemsAsync(b)).Should().BeEmpty();
    }

    [Fact]
    public async Task Mutations_without_csrf_are_rejected()
    {
        var csrf = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(csrf, "Housing");
        await csrf.PostAsJsonAsync("/api/recurring", Body(housing, 25m));
        var id = (await ItemsAsync(csrf)).Single().GetProperty("id").GetInt32();
        var client = await _host.CreateClientAsync("user-a");
        await _host.GetCsrfTokenAsync(client); // cookie only, no header

        (await client.PostAsJsonAsync("/api/recurring", Body(housing))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PutAsJsonAsync($"/api/recurring/{id}", Body(housing, 99m))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsJsonAsync($"/api/recurring/{id}/toggle", new { isActive = false })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.DeleteAsync($"/api/recurring/{id}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var items = await ItemsAsync(csrf);
        items.Should().ContainSingle();
        items[0].GetProperty("amountMinor").GetInt64().Should().Be(2500);
        items[0].GetProperty("isActive").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Unauthenticated_get_is_401()
    {
        var client = await _host.CreateClientAsync(null);

        (await client.GetAsync("/api/recurring")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Create_starting_today_generates_one_transaction_and_get_does_not_repeat_it()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");

        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "Monthly", "2026-11-15"));
        await StateAsync(client);
        await StateAsync(client);

        await using var db = await DbAsync();
        var tx = await db.Transactions.ToListAsync();
        tx.Should().ContainSingle();
        tx[0].Date.Should().Be(new DateOnly(2026, 11, 15));
        tx[0].AmountMinor.Should().Be(2500);
        (await ItemsAsync(client)).Single().GetProperty("nextDueDate").GetString().Should().Be("2026-12-15");
    }

    [Fact]
    public async Task Create_in_the_past_catches_up_once_and_get_is_idempotent()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");

        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "Weekly", "2026-11-01"));
        await StateAsync(client);
        await StateAsync(client);

        await using var db = await DbAsync();
        (await db.Transactions.Select(t => t.Date).OrderBy(d => d).ToListAsync())
            .Should().Equal(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 15));
    }

    [Fact]
    public async Task Get_generates_occurrences_that_became_due_since_the_last_read()
    {
        var client = await CsrfClientAsync("user-a");
        var housing = await CategoryIdAsync(client, "Housing");
        await client.PostAsJsonAsync("/api/recurring", Body(housing, 25m, "Monthly", "2026-11-20")); // future: nothing yet
        await using (var before = await DbAsync())
            (await before.Transactions.CountAsync()).Should().Be(0);
        // Make it due without going through the API, as the passage of time would.
        await using (var db = await DbAsync())
            await db.Database.ExecuteSqlRawAsync("UPDATE RecurringTransactions SET NextDueDate = '2026-11-10'");

        await StateAsync(client);
        await StateAsync(client);

        await using var after = await DbAsync();
        (await after.Transactions.CountAsync()).Should().Be(1);
    }

    // The 409 mapping for DbUpdateConcurrencyException ("That recurring item just changed. Please try again.")
    // is not exercised here: forcing a NextDueDate race through HTTP needs a mid-request SaveChanges hook the
    // test host does not offer. It is a single catch clause shared by PUT and toggle, reviewed by reading.
}
