using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>GET /api/reports: the SpendingAnalysis JSON, with "today" pinned to 2026-11-15 (UTC).</summary>
[Collection(ApiHostCollection.Name)]
public sealed class ReportsApiTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true, configureServices: s =>
        s.AddSingleton<TimeProvider>(new FixedTimeProvider(new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero))));

    public void Dispose() => H.Dispose();

    private static readonly string[] AnalysisFields =
    [
        "months", "asOf", "summary", "trend", "pace", "categories", "merchants", "weekdayAvgMinor", "insights",
        "subscriptions", "monthlyDripMinor", "habits", "monthlyHabitsMinor", "baselineReady",
    ];

    private async Task<(HttpClient client, int expense, int income)> UserWithCategoriesAsync(string id)
    {
        Category expense = null!, income = null!;
        await H.SeedAsync(db =>
        {
            db.Users.Add(TestData.User(id));
            expense = new Category { UserId = id, Name = "Food", Kind = CategoryKind.Expense };
            income = new Category { UserId = id, Name = "Salary", Kind = CategoryKind.Income };
            db.Categories.AddRange(expense, income);
            return Task.CompletedTask;
        });
        return (await H.CreateClientAsync(id), expense.Id, income.Id);
    }

    private Task AddTxAsync(string user, int cat, long minor, DateOnly date, string? description = null) =>
        H.SeedAsync(db =>
        {
            db.Transactions.Add(new Transaction
            {
                UserId = user, CategoryId = cat, AmountMinor = minor, Date = date, Description = description,
            });
            return Task.CompletedTask;
        });

    private static async Task<JsonElement> GetReportAsync(HttpClient c, string query = "")
    {
        var res = await c.GetAsync("/api/reports" + query);
        res.StatusCode.Should().Be(HttpStatusCode.OK, await res.Content.ReadAsStringAsync());
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Reports_requires_auth()
    {
        var anon = await H.CreateClientAsync(null);

        (await anon.GetAsync("/api/reports")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("?months=2", 3)]
    [InlineData("?months=20", 12)]
    [InlineData("", 6)]
    public async Task Months_is_clamped(string query, int expected)
    {
        var (c, _, _) = await UserWithCategoriesAsync("rep-clamp");

        var r = await GetReportAsync(c, query);

        r.GetProperty("months").GetInt32().Should().Be(expected);
        r.GetProperty("trend").GetArrayLength().Should().Be(expected);
    }

    [Fact]
    public async Task Empty_user_gets_zeroed_report()
    {
        var (c, _, _) = await UserWithCategoriesAsync("rep-empty");

        var r = await GetReportAsync(c);

        r.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(AnalysisFields);
        r.GetProperty("asOf").GetString().Should().Be("2026-11-15");
        var summary = r.GetProperty("summary");
        summary.GetProperty("incomeMinor").GetInt64().Should().Be(0);
        summary.GetProperty("spentMinor").GetInt64().Should().Be(0);
        summary.GetProperty("netMinor").GetInt64().Should().Be(0);
        summary.GetProperty("savingsRatePct").GetInt32().Should().Be(0);
        summary.GetProperty("avgMonthlySpendMinor").ValueKind.Should().Be(JsonValueKind.Null);
        summary.GetProperty("avgMonths").GetInt32().Should().Be(0);
        var trend = r.GetProperty("trend");
        trend.GetArrayLength().Should().Be(6);
        trend[5].GetProperty("label").GetString().Should().Be("Nov");
        trend[5].GetProperty("month").GetInt32().Should().Be(11);
        r.GetProperty("categories").GetArrayLength().Should().Be(0);
        r.GetProperty("merchants").GetArrayLength().Should().Be(0);
        r.GetProperty("insights").GetArrayLength().Should().Be(0);
        r.GetProperty("subscriptions").GetArrayLength().Should().Be(0);
        r.GetProperty("habits").GetArrayLength().Should().Be(0);
        r.GetProperty("weekdayAvgMinor").EnumerateArray().Select(v => v.GetInt64()).Should().Equal(0, 0, 0, 0, 0, 0, 0);
        r.GetProperty("monthlyDripMinor").GetInt64().Should().Be(0);
        r.GetProperty("monthlyHabitsMinor").GetInt64().Should().Be(0);
        r.GetProperty("baselineReady").GetBoolean().Should().BeFalse();
        var pace = r.GetProperty("pace");
        pace.GetProperty("dayOfMonth").GetInt32().Should().Be(15);
        pace.GetProperty("daysInMonth").GetInt32().Should().Be(30);
        pace.GetProperty("usualMinor").ValueKind.Should().Be(JsonValueKind.Null);
        pace.GetProperty("categories").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Income_only_user_gets_200()
    {
        var (c, _, income) = await UserWithCategoriesAsync("rep-income");
        await AddTxAsync("rep-income", income, 300_000, new DateOnly(2026, 11, 1));

        var r = await GetReportAsync(c);

        r.GetProperty("summary").GetProperty("incomeMinor").GetInt64().Should().Be(300_000);
        r.GetProperty("summary").GetProperty("spentMinor").GetInt64().Should().Be(0);
        r.GetProperty("summary").GetProperty("savingsRatePct").GetInt32().Should().Be(100);
        r.GetProperty("categories").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Categories_serialise_group_as_a_string_and_a_null_change()
    {
        var (c, food, _) = await UserWithCategoriesAsync("rep-shape");
        await AddTxAsync("rep-shape", food, 2_000, new DateOnly(2026, 11, 3), "Lunch");

        var cat = (await GetReportAsync(c)).GetProperty("categories")[0];

        cat.GetProperty("group").ValueKind.Should().Be(JsonValueKind.String);
        cat.GetProperty("changePct").ValueKind.Should().Be(JsonValueKind.Null);
        cat.GetProperty("totalMinor").GetInt64().Should().Be(2_000);
        cat.GetProperty("monthlyMinor").GetArrayLength().Should().Be(6);
    }

    [Fact]
    public async Task Stranger_transactions_never_appear()
    {
        var (c, food, _) = await UserWithCategoriesAsync("rep-me");
        var (_, otherFood, _) = await UserWithCategoriesAsync("rep-other");
        await AddTxAsync("rep-me", food, 1_000, new DateOnly(2026, 11, 2));
        await AddTxAsync("rep-other", otherFood, 99_000, new DateOnly(2026, 11, 2), "Secret");

        var r = await GetReportAsync(c);

        r.GetProperty("summary").GetProperty("spentMinor").GetInt64().Should().Be(1_000);
        r.GetProperty("categories").GetArrayLength().Should().Be(1);
        r.GetRawText().Should().NotContain("Secret");
    }

    [Fact]
    public async Task Joint_partner_reads_joint_ledger()
    {
        var j = await JointSeed.SeedActiveAsync(H, "rep-joint");
        await AddTxAsync(j.Ledger, j.GroceriesId, 12_300, new DateOnly(2026, 11, 4));
        var partnerCat = await H.QueryAsync(db => Task.FromResult(db.Categories.Single(x => x.UserId == j.Partner).Id));
        await AddTxAsync(j.Partner, partnerCat, 777, new DateOnly(2026, 11, 4));
        var partner = await H.CreateClientAsync(j.Partner);
        var stranger = await H.CreateClientAsync(j.Stranger);

        var asPartner = await GetReportAsync(partner);
        var asStranger = await GetReportAsync(stranger);

        asPartner.GetProperty("summary").GetProperty("spentMinor").GetInt64().Should().Be(12_300);
        asPartner.GetProperty("categories")[0].GetProperty("name").GetString().Should().Be("Groceries");
        asStranger.GetProperty("summary").GetProperty("spentMinor").GetInt64().Should().Be(0);
    }

    [Fact]
    public async Task Subscriptions_normalise_to_monthly()
    {
        var (c, food, income) = await UserWithCategoriesAsync("rep-subs");
        await H.SeedAsync(db =>
        {
            RecurringTransaction R(string desc, long minor, RecurrenceFrequency f, int cat = 0, bool active = true) => new()
            {
                UserId = "rep-subs", CategoryId = cat == 0 ? food : cat, AmountMinor = minor, Description = desc,
                Frequency = f, StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = active,
            };
            db.RecurringTransactions.AddRange(
                R("Weekly thing", 1000, RecurrenceFrequency.Weekly),
                R("Biweekly thing", 1000, RecurrenceFrequency.BiWeekly),
                R("Annual thing", 1200, RecurrenceFrequency.Annually),
                R("Paused", 5000, RecurrenceFrequency.Monthly, active: false),
                R("Paycheque", 90000, RecurrenceFrequency.BiWeekly, income));
            return Task.CompletedTask;
        });

        var r = await GetReportAsync(c);

        var subs = r.GetProperty("subscriptions").EnumerateArray()
            .ToDictionary(s => s.GetProperty("name").GetString()!, s => (s.GetProperty("monthlyCostMinor").GetInt64(), s.GetProperty("frequencyLabel").GetString()));
        subs.Should().BeEquivalentTo(new Dictionary<string, (long, string?)>
        {
            ["Weekly thing"] = (4333, "Weekly"),
            ["Biweekly thing"] = (2167, "Bi-weekly"),
            ["Annual thing"] = (100, "Annually"),
        });
        r.GetProperty("monthlyDripMinor").GetInt64().Should().Be(4333 + 2167 + 100);
    }

    [Fact]
    public async Task Habits_report_cheap_frequent_expenses_over_the_last_90_days()
    {
        var (c, food, _) = await UserWithCategoriesAsync("rep-habit");
        for (var i = 0; i < 30; i++)
            await AddTxAsync("rep-habit", food, 500, new DateOnly(2026, 11, 15).AddDays(-2 * i), "Coffee");
        for (var i = 0; i < 12; i++)
            await AddTxAsync("rep-habit", food, 5_000, new DateOnly(2026, 11, 15).AddDays(-i), "Steakhouse");

        var r = await GetReportAsync(c);

        var habit = r.GetProperty("habits").EnumerateArray().Should().ContainSingle().Subject;
        habit.GetProperty("description").GetString().Should().Be("Coffee");
        habit.GetProperty("occurrences").GetInt32().Should().Be(30);
        habit.GetProperty("annualCostMinor").GetInt64().Should().Be(60_833);
        habit.GetProperty("monthlyCostMinor").GetInt64().Should().Be(5_069);
        r.GetProperty("monthlyHabitsMinor").GetInt64().Should().Be(5_069);
    }

    [Fact]
    public async Task Habits_ignore_future_dated_rows()
    {
        var (c, food, _) = await UserWithCategoriesAsync("rep-habit-future");
        for (var i = 0; i < 12; i++)
            await AddTxAsync("rep-habit-future", food, 500, new DateOnly(2026, 11, 16).AddDays(i), "Future latte");

        var r = await GetReportAsync(c);

        r.GetProperty("habits").GetArrayLength().Should().Be(0);
    }
}
