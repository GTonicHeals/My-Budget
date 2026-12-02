using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Debts.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

[Collection(ApiHostCollection.Name)]
public sealed class DebtApiTests : IDisposable
{
    // "Today" for these tests: 2026-11-15 (UTC).
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly ApiTestHost _host = new(createSchema: true, configureServices: s =>
        s.AddSingleton<TimeProvider>(new FixedTimeProvider(Now)));

    public void Dispose() => _host.Dispose();

    private static readonly string[] StateFields = ["owned", "shared", "archived"];
    private static readonly string[] DebtFields =
        ["id", "name", "balanceMinor", "originalMinor", "paidOffMinor", "progress", "isPaidOff", "milestone",
         "estimatedPayoffDate", "isOwned", "isArchived", "currency"];
    private static readonly string[] PaymentFields = ["id", "amountMinor", "date", "source", "note"];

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

    private static async Task<JsonElement> StateAsync(HttpClient c) => await c.GetFromJsonAsync<JsonElement>("/api/debts");

    private static async Task<string> DetailAsync(HttpResponseMessage res) =>
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()!;

    private static async Task<int> CreateDebtAsync(HttpClient client, string name, decimal principal, decimal? balance = null)
    {
        var res = await client.PostAsJsonAsync("/api/debts", new { name, originalPrincipal = principal, currentBalance = balance });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static Task<HttpResponseMessage> Pay(HttpClient c, int id, decimal amount, string date = "2026-11-12") =>
        c.PostAsJsonAsync($"/api/debts/{id}/pay", new { amount, date, note = (string?)null });

    private static async Task<JsonElement> DebtAsync(HttpClient c, int id)
    {
        var s = await StateAsync(c);
        return s.GetProperty("owned").EnumerateArray().Concat(s.GetProperty("archived").EnumerateArray())
            .Single(d => d.GetProperty("id").GetInt32() == id);
    }

    private static async Task<JsonElement> PaymentsAsync(HttpClient c, int id) =>
        await c.GetFromJsonAsync<JsonElement>($"/api/debts/{id}/payments");

    // Newest first, so this is the most recently dated (then created) payment.
    private static async Task<int> FirstPaymentIdAsync(HttpClient c, int debtId) =>
        (await PaymentsAsync(c, debtId)).EnumerateArray().First().GetProperty("id").GetInt32();

    private async Task AssertBalanceIsOriginalMinusPaymentsAsync(int debtId)
    {
        await using var db = await DbAsync();
        var debt = await db.Debts.SingleAsync(d => d.Id == debtId);
        var paid = await db.DebtPayments.Where(p => p.DebtId == debtId).SumAsync(p => (long?)p.AmountMinor) ?? 0;
        debt.CurrentBalanceMinor.Should().Be(Math.Max(0, debt.OriginalPrincipalMinor - paid));
    }

    private async Task AddAllocationAsync(string userId, int debtId, long allocMinor, RecurrenceFrequency freq, bool active = true)
    {
        await using var db = await DbAsync();
        var cat = new Category { UserId = userId, Name = "Pay " + Guid.NewGuid().ToString("N"), Kind = CategoryKind.Income };
        db.Categories.Add(cat);
        await db.SaveChangesAsync();
        db.RecurringTransactions.Add(new RecurringTransaction
        {
            UserId = userId, CategoryId = cat.Id, AmountMinor = 500_000, Currency = "CAD", Frequency = freq,
            StartDate = new DateOnly(2026, 11, 1), NextDueDate = new DateOnly(2026, 12, 1), IsActive = active,
            DebtId = debtId, DebtAllocationAmountMinor = allocMinor, CreatedAt = Now,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Pay_and_edit_payment_without_a_date_are_400_and_write_nothing()
    {
        var client = await CsrfClientAsync("nodate-debt");
        var debt = await CreateDebtAsync(client, "Card", 500m);
        (await Pay(client, debt, 100m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var paymentId = await FirstPaymentIdAsync(client, debt);

        var pay = await client.PostAsJsonAsync($"/api/debts/{debt}/pay", new { amount = 50m });
        var edit = await client.PutAsJsonAsync($"/api/debts/payments/{paymentId}", new { amount = 10m });

        pay.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(pay)).Should().Be("Pick a date.");
        edit.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(edit)).Should().Be("Pick a date.");
        (await DebtAsync(client, debt)).GetProperty("balanceMinor").GetInt64().Should().Be(40_000);
        var payments = await PaymentsAsync(client, debt);
        payments.GetArrayLength().Should().Be(1);
        payments[0].GetProperty("amountMinor").GetInt64().Should().Be(10_000);
        await AssertBalanceIsOriginalMinusPaymentsAsync(debt);
    }

    [Fact]
    public async Task Debt_state_json_matches_contract()
    {
        var client = await CsrfClientAsync("user-a");
        var loan = await CreateDebtAsync(client, "Loan", 400m);
        await Pay(client, loan, 100m);
        await AddAllocationAsync("user-a", loan, 10_000, RecurrenceFrequency.Monthly);
        var old = await CreateDebtAsync(client, "Old", 50m);
        (await client.PostAsync($"/api/debts/{old}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await CreateDebtAsync(client, "Plain", 10m);

        var state = await StateAsync(client);

        Names(state).Should().BeEquivalentTo(StateFields);
        state.GetProperty("shared").GetArrayLength().Should().Be(0);
        var d = state.GetProperty("owned").EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Loan");
        Names(d).Should().BeEquivalentTo(DebtFields);
        d.GetProperty("balanceMinor").GetInt64().Should().Be(30_000);
        d.GetProperty("originalMinor").GetInt64().Should().Be(40_000);
        d.GetProperty("paidOffMinor").GetInt64().Should().Be(10_000);
        d.GetProperty("progress").GetDouble().Should().Be(0.25);
        d.GetProperty("isPaidOff").GetBoolean().Should().BeFalse();
        d.GetProperty("milestone").ValueKind.Should().Be(JsonValueKind.String);
        d.GetProperty("milestone").GetString().Should().Be("Quarter");
        d.GetProperty("estimatedPayoffDate").GetString().Should().MatchRegex(@"^\d{4}-\d{2}-\d{2}$");
        d.GetProperty("isOwned").GetBoolean().Should().BeTrue();
        d.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        d.GetProperty("currency").GetString().Should().Be("CAD");
        var plain = state.GetProperty("owned").EnumerateArray().Single(x => x.GetProperty("name").GetString() == "Plain");
        plain.GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.Null);
        plain.GetProperty("milestone").GetString().Should().Be("None");
        state.GetProperty("archived").EnumerateArray().Single().GetProperty("isArchived").GetBoolean().Should().BeTrue();

        await Pay(client, loan, 50m, "2026-11-13");
        var rows = await PaymentsAsync(client, loan);
        rows.GetArrayLength().Should().Be(2);
        Names(rows[0]).Should().BeEquivalentTo(PaymentFields);
        rows[0].GetProperty("source").ValueKind.Should().Be(JsonValueKind.String);
        rows[0].GetProperty("source").GetString().Should().Be("Manual");
        rows[0].GetProperty("date").GetString().Should().Be("2026-11-13");
        rows[0].GetProperty("note").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Create_validates_name_and_amounts_with_source_messages()
    {
        var client = await CsrfClientAsync("user-a");

        var noName = await client.PostAsJsonAsync("/api/debts", new { name = " ", originalPrincipal = 10m, currentBalance = (decimal?)null });
        noName.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(noName)).Should().Be("Give the debt a name.");

        var zero = await client.PostAsJsonAsync("/api/debts", new { name = "X", originalPrincipal = 0m, currentBalance = (decimal?)null });
        zero.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(zero)).Should().Be("Enter the original amount owed.");

        var cents = await client.PostAsJsonAsync("/api/debts", new { name = "X", originalPrincipal = 10.005m, currentBalance = (decimal?)null });
        cents.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var badBalance = await client.PostAsJsonAsync("/api/debts", new { name = "X", originalPrincipal = 10m, currentBalance = 1.001m });
        badBalance.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await StateAsync(client)).GetProperty("owned").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Create_with_a_current_balance_seeds_a_partly_paid_debt_and_put_rebaselines()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "  Car  ", 1_000m, 400m);
        var d = await DebtAsync(client, id);
        d.GetProperty("name").GetString().Should().Be("Car");
        d.GetProperty("balanceMinor").GetInt64().Should().Be(40_000);
        d.GetProperty("paidOffMinor").GetInt64().Should().Be(60_000);

        (await client.PutAsJsonAsync($"/api/debts/{id}", new { name = "Car 2", originalPrincipal = 2_000m, currentBalance = (decimal?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        d = await DebtAsync(client, id);
        d.GetProperty("name").GetString().Should().Be("Car 2");
        d.GetProperty("originalMinor").GetInt64().Should().Be(200_000);
        d.GetProperty("balanceMinor").GetInt64().Should().Be(40_000, "a null balance leaves it alone");

        (await client.PutAsJsonAsync($"/api/debts/{id}", new { name = "Car 2", originalPrincipal = 2_000m, currentBalance = 100m }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(10_000);

        var blank = await client.PutAsJsonAsync($"/api/debts/{id}", new { name = "", originalPrincipal = 5m, currentBalance = (decimal?)null });
        blank.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(blank)).Should().Be("Give the debt a name.");
        (await client.PutAsJsonAsync($"/api/debts/{id}", new { name = "Car 2", originalPrincipal = 0m, currentBalance = (decimal?)null }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Pay_more_than_balance_is_clamped_and_marks_paid_off()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Small", 100m);

        (await Pay(client, id, 999m)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var d = await DebtAsync(client, id);
        d.GetProperty("balanceMinor").GetInt64().Should().Be(0);
        d.GetProperty("isPaidOff").GetBoolean().Should().BeTrue();
        d.GetProperty("progress").GetDouble().Should().Be(1);
        d.GetProperty("milestone").GetString().Should().Be("Complete");
        var rows = await PaymentsAsync(client, id);
        rows.GetArrayLength().Should().Be(1);
        rows[0].GetProperty("amountMinor").GetInt64().Should().Be(10_000, "only what was owed is recorded");
        await using var db = await DbAsync();
        (await db.Transactions.SingleAsync(t => t.UserId == "user-a")).AmountMinor.Should().Be(10_000);

        var again = await Pay(client, id, 5m);
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(again)).Should().Be("Couldn't record that — the debt may be cleared or unavailable.");
        (await PaymentsAsync(client, id)).GetArrayLength().Should().Be(1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Pay_with_a_non_positive_amount_is_400_and_changes_nothing(int amount)
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);

        var res = await Pay(client, id, amount);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Enter a positive amount.");
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(10_000);
        (await PaymentsAsync(client, id)).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Pay_with_more_than_two_decimals_is_400_and_changes_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);

        var res = await Pay(client, id, 1.234m);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Amount can have at most two decimal places.");
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(10_000);
    }

    [Fact]
    public async Task Payment_keeps_balance_equal_to_original_minus_payments()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 1_000m);

        await Pay(client, id, 250m);
        await AssertBalanceIsOriginalMinusPaymentsAsync(id);
        await Pay(client, id, 100.50m, "2026-11-13");
        await AssertBalanceIsOriginalMinusPaymentsAsync(id);
        var first = (await PaymentsAsync(client, id)).EnumerateArray().Last().GetProperty("id").GetInt32();
        (await client.PutAsJsonAsync($"/api/debts/payments/{first}", new { amount = 300m, date = "2026-11-13", note = "fixed" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        await AssertBalanceIsOriginalMinusPaymentsAsync(id);
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(59_950);
        await Pay(client, id, 5_000m);
        await AssertBalanceIsOriginalMinusPaymentsAsync(id);

        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(0);
    }

    [Fact]
    public async Task Payment_posts_debt_payment_transfer_mirror_and_budget_month_is_unchanged()
    {
        var client = await CsrfClientAsync("user-a");
        var cats = await client.GetFromJsonAsync<JsonElement>("/api/categories");
        int Id(string n) => cats.EnumerateArray().Single(c => c.GetProperty("name").GetString() == n).GetProperty("id").GetInt32();
        await client.PostAsJsonAsync("/api/transactions", new { amount = 1000m, categoryId = Id("Salary"), date = "2026-11-10" });
        var groceries = Id("Groceries");
        await client.PostAsJsonAsync("/api/transactions", new { amount = 100m, categoryId = groceries, date = "2026-11-11" });
        await client.PostAsJsonAsync("/api/budget/cap", new { categoryId = groceries, year = 2026, month = 11, limit = 400m, enableCarryOver = true, ownerId = (string?)null });
        var id = await CreateDebtAsync(client, "Loan", 1_000m);
        var before = JsonDocument.Parse(await client.GetStringAsync("/api/budget/month?year=2026&month=11")).RootElement.Clone();

        (await Pay(client, id, 250m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.PutAsJsonAsync($"/api/debts/payments/{await FirstPaymentIdAsync(client, id)}",
            new { amount = 300m, date = "2026-11-12", note = (string?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var month = JsonDocument.Parse(await client.GetStringAsync("/api/budget/month?year=2026&month=11")).RootElement;
        month.GetProperty("incomeMinor").GetInt64().Should().Be(100_000);
        month.GetProperty("spentMinor").GetInt64().Should().Be(10_000);
        foreach (var field in new[] { "netMinor", "budgetedMinor", "leftToSpendMinor", "unbudgetedSpentMinor" })
            month.GetProperty(field).GetInt64().Should().Be(before.GetProperty(field).GetInt64(), field);
        static Dictionary<string, string> Rows(JsonElement m) => m.GetProperty("groups").EnumerateArray()
            .SelectMany(g => g.GetProperty("categories").EnumerateArray())
            .ToDictionary(r => r.GetProperty("name").GetString()!, r => r.GetRawText());
        var rowsBefore = Rows(before);
        var rowsAfter = Rows(month);
        foreach (var (name, row) in rowsBefore)
            rowsAfter[name].Should().Be(row, name);
        foreach (var name in rowsAfter.Keys.Except(rowsBefore.Keys))
            JsonDocument.Parse(rowsAfter[name]).RootElement.GetProperty("spentMinor").GetInt64().Should().Be(0, name);

        await using var db = await DbAsync();
        var category = await db.Categories.SingleAsync(c => c.UserId == "user-a" && c.Name == "Debt Payment");
        var mirror = await db.Transactions.SingleAsync(t => t.CategoryId == category.Id);
        mirror.Type.Should().Be(TransactionType.Transfer);
        mirror.AmountMinor.Should().Be(30_000, "the edit re-points the mirror");
        mirror.Date.Should().Be(new DateOnly(2026, 11, 12));
    }

    [Theory]
    [InlineData(10_000, "None")]
    [InlineData(7_600, "None")]
    [InlineData(7_500, "Quarter")]
    [InlineData(5_000, "Half")]
    [InlineData(2_500, "ThreeQuarter")]
    [InlineData(0, "Complete")]
    public async Task Milestones_at_25_50_75_100_percent(long balanceMinor, string expected)
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);
        var toPay = 10_000 - balanceMinor;
        if (toPay > 0)
            (await Pay(client, id, toPay / 100m)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await DebtAsync(client, id)).GetProperty("milestone").GetString().Should().Be(expected);
    }

    [Fact]
    public async Task Create_with_a_balance_above_the_principal_clamps_to_the_principal()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 400m, 500m);

        var d = await DebtAsync(client, id);
        d.GetProperty("balanceMinor").GetInt64().Should().Be(40_000);
        d.GetProperty("progress").GetDouble().Should().Be(0);
    }

    [Fact]
    public async Task Pay_archived_debt_is_400_and_changes_nothing()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);
        await client.PostAsync($"/api/debts/{id}/archive", null);

        var res = await Pay(client, id, 10m);

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("This debt is archived. Restore it before paying.");
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(10_000);
        (await PaymentsAsync(client, id)).GetArrayLength().Should().Be(0);
        await using var db = await DbAsync();
        (await db.Transactions.CountAsync(t => t.UserId == "user-a")).Should().Be(0);
    }

    [Fact]
    public async Task Edit_payment_on_an_archived_debt_still_works()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);
        await Pay(client, id, 10m);
        var pay = await FirstPaymentIdAsync(client, id);
        await client.PostAsync($"/api/debts/{id}/archive", null);

        (await client.PutAsJsonAsync($"/api/debts/payments/{pay}", new { amount = 20m, date = "2026-11-12", note = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(8_000);
        await AssertBalanceIsOriginalMinusPaymentsAsync(id);
    }

    [Fact]
    public async Task Another_users_recurring_allocation_does_not_forecast_my_debt()
    {
        var client = await CsrfClientAsync("user-a");
        await CsrfClientAsync("user-b");
        var id = await CreateDebtAsync(client, "Loan", 1_000m);
        await AddAllocationAsync("user-b", id, 10_000, RecurrenceFrequency.Monthly);

        (await DebtAsync(client, id)).GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Original_zero_has_no_progress_and_no_crash()
    {
        var client = await CsrfClientAsync("user-a");
        int id;
        await using (var db = await DbAsync())
        {
            var debt = new Debt { UserId = "user-a", Name = "Legacy", OriginalPrincipalMinor = 0, CurrentBalanceMinor = 500, CreatedAt = Now };
            db.Debts.Add(debt);
            await db.SaveChangesAsync();
            id = debt.Id;
        }

        var d = await DebtAsync(client, id);

        d.GetProperty("progress").ValueKind.Should().Be(JsonValueKind.Null);
        d.GetProperty("milestone").GetString().Should().Be("None");
        d.GetProperty("paidOffMinor").GetInt64().Should().Be(0);
        d.GetProperty("isPaidOff").GetBoolean().Should().BeFalse();
        (await Pay(client, id, 2m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(300);
    }

    [Fact]
    public async Task Payoff_date_from_monthly_recurring_allocation()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 1_000m);
        (await DebtAsync(client, id)).GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.Null);

        await AddAllocationAsync("user-a", id, 10_000, RecurrenceFrequency.Monthly);
        await AddAllocationAsync("user-a", id, 99_999, RecurrenceFrequency.Monthly, active: false);

        // $1000 owed at $100 per month: ten months on from 2026-11-15.
        (await DebtAsync(client, id)).GetProperty("estimatedPayoffDate").GetString().Should().Be("2027-09-15");

        await Pay(client, id, 1_000m);
        (await DebtAsync(client, id)).GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.Null, "paid off");
    }

    [Fact]
    public async Task Payoff_date_is_null_when_the_only_allocation_is_zero()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 1_000m);
        await AddAllocationAsync("user-a", id, 0, RecurrenceFrequency.Monthly);

        (await DebtAsync(client, id)).GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Archive_and_restore_move_a_debt_between_lists()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);

        (await client.PostAsync($"/api/debts/{id}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var state = await StateAsync(client);
        state.GetProperty("owned").GetArrayLength().Should().Be(0);
        state.GetProperty("archived").GetArrayLength().Should().Be(1);

        (await client.PostAsync($"/api/debts/{id}/restore", null)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StateAsync(client)).GetProperty("owned").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Reconcile_sets_the_balance_with_a_signed_row_and_clamps_a_negative_figure()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 1_000m);

        (await client.PostAsJsonAsync($"/api/debts/{id}/reconcile", new { actualBalance = 800m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(80_000);
        var row = (await PaymentsAsync(client, id)).EnumerateArray().Single();
        row.GetProperty("source").GetString().Should().Be("Reconciliation");
        row.GetProperty("amountMinor").GetInt64().Should().Be(20_000);
        await using (var db = await DbAsync())
            (await db.Transactions.CountAsync(t => t.UserId == "user-a")).Should().Be(0, "a reconcile moves no cash");

        (await client.PostAsJsonAsync($"/api/debts/{id}/reconcile", new { actualBalance = -5m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(0);

        (await client.PostAsJsonAsync($"/api/debts/{id}/reconcile", new { actualBalance = 1.001m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Edit_system_payment_is_400()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 1_000m);
        await client.PostAsJsonAsync($"/api/debts/{id}/reconcile", new { actualBalance = 800m, date = "2026-11-12" });
        var recon = await FirstPaymentIdAsync(client, id);

        var res = await client.PutAsJsonAsync($"/api/debts/payments/{recon}", new { amount = 5m, date = "2026-11-12", note = "x" });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Couldn't update that — the payment may be system-generated or unavailable.");
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(80_000);
        (await PaymentsAsync(client, id))[0].GetProperty("amountMinor").GetInt64().Should().Be(20_000);

        await using var db = await DbAsync();
        var paycheck = new DebtPayment { UserId = "user-a", DebtId = id, AmountMinor = 1_000, Date = new DateOnly(2026, 11, 1), Source = DebtPaymentSource.Paycheck, CreatedAt = Now };
        db.DebtPayments.Add(paycheck);
        await db.SaveChangesAsync();
        (await client.PutAsJsonAsync($"/api/debts/payments/{paycheck.Id}", new { amount = 5m, date = "2026-11-12", note = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Edit_payment_with_a_non_positive_amount_is_400()
    {
        var client = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(client, "Loan", 100m);
        await Pay(client, id, 10m);
        var pay = await FirstPaymentIdAsync(client, id);

        var res = await client.PutAsJsonAsync($"/api/debts/payments/{pay}", new { amount = 0m, date = "2026-11-12", note = (string?)null });

        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await DetailAsync(res)).Should().Be("Enter a positive amount.");
        (await DebtAsync(client, id)).GetProperty("balanceMinor").GetInt64().Should().Be(9_000);
    }

    [Fact]
    public async Task Foreign_debt_on_every_route_is_404_or_400_and_changes_nothing()
    {
        var owner = await CsrfClientAsync("user-b");
        var debt = await CreateDebtAsync(owner, "Theirs", 100m);
        await Pay(owner, debt, 40m);
        var payment = await FirstPaymentIdAsync(owner, debt);
        var mine = await CsrfClientAsync("user-a");
        await CreateDebtAsync(mine, "Mine", 50m);

        foreach (var (d, p) in new[] { (debt, payment), (99_998, 99_999) })
        {
            var results = new (string Route, HttpResponseMessage Res, HttpStatusCode Expected)[]
            {
                ("GET payments", await mine.GetAsync($"/api/debts/{d}/payments"), HttpStatusCode.NotFound),
                ("PUT debt", await mine.PutAsJsonAsync($"/api/debts/{d}", new { name = "Hacked", originalPrincipal = 1m, currentBalance = (decimal?)null }), HttpStatusCode.NotFound),
                ("POST pay", await Pay(mine, d, 10m), HttpStatusCode.BadRequest),
                ("PUT payment", await mine.PutAsJsonAsync($"/api/debts/payments/{p}", new { amount = 99m, date = "2026-11-12", note = "x" }), HttpStatusCode.BadRequest),
                ("POST reconcile", await mine.PostAsJsonAsync($"/api/debts/{d}/reconcile", new { actualBalance = 1m, date = "2026-11-12" }), HttpStatusCode.NotFound),
                ("POST archive", await mine.PostAsync($"/api/debts/{d}/archive", null), HttpStatusCode.NotFound),
                ("POST restore", await mine.PostAsync($"/api/debts/{d}/restore", null), HttpStatusCode.NotFound),
            };
            foreach (var (route, res, expected) in results)
                res.StatusCode.Should().Be(expected, route);
        }

        var theirs = await DebtAsync(owner, debt);
        theirs.GetProperty("name").GetString().Should().Be("Theirs");
        theirs.GetProperty("balanceMinor").GetInt64().Should().Be(6_000);
        theirs.GetProperty("originalMinor").GetInt64().Should().Be(10_000);
        theirs.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        await using var db = await DbAsync();
        (await db.DebtPayments.CountAsync()).Should().Be(1);
        (await db.DebtPayments.SingleAsync()).AmountMinor.Should().Be(4_000);
        (await db.Debts.CountAsync()).Should().Be(2);
        (await db.Transactions.CountAsync(t => t.UserId == "user-a")).Should().Be(0);
    }

    [Fact]
    public async Task Mutations_without_csrf_are_rejected()
    {
        var setup = await CsrfClientAsync("user-a");
        var id = await CreateDebtAsync(setup, "Loan", 100m);
        await Pay(setup, id, 10m);
        var payment = await FirstPaymentIdAsync(setup, id);
        var client = await _host.CreateClientAsync("user-a");
        await _host.GetCsrfTokenAsync(client); // cookie only, no header

        (await client.GetAsync("/api/debts")).StatusCode.Should().Be(HttpStatusCode.OK);
        var attempts = new[]
        {
            await client.PostAsJsonAsync("/api/debts", new { name = "New", originalPrincipal = 5m, currentBalance = (decimal?)null }),
            await client.PutAsJsonAsync($"/api/debts/{id}", new { name = "Renamed", originalPrincipal = 5m, currentBalance = (decimal?)null }),
            await Pay(client, id, 10m),
            await client.PutAsJsonAsync($"/api/debts/payments/{payment}", new { amount = 99m, date = "2026-11-12", note = (string?)null }),
            await client.PostAsJsonAsync($"/api/debts/{id}/reconcile", new { actualBalance = 1m, date = "2026-11-12" }),
            await client.PostAsync($"/api/debts/{id}/archive", null),
            await client.PostAsync($"/api/debts/{id}/restore", null),
        };

        attempts.Should().AllSatisfy(r => r.StatusCode.Should().Be(HttpStatusCode.BadRequest));
        var state = await StateAsync(setup);
        state.GetProperty("owned").GetArrayLength().Should().Be(1);
        var loan = await DebtAsync(setup, id);
        loan.GetProperty("balanceMinor").GetInt64().Should().Be(9_000);
        loan.GetProperty("name").GetString().Should().Be("Loan");
    }

    [Fact]
    public async Task Debt_routes_require_authentication()
    {
        var anon = await _host.CreateClientAsync(null);
        (await anon.GetAsync("/api/debts")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.GetAsync("/api/debts/1/payments")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    // The 409 mapping: a writer whose debt balance changed between its read and its save gets
    // "That balance just changed. Please try again." and nothing is saved. Covers every debt writer.
    [Theory]
    [InlineData("update")]
    [InlineData("pay")]
    [InlineData("edit-payment")]
    [InlineData("reconcile")]
    [InlineData("archive")]
    [InlineData("restore")]
    public async Task Writer_when_the_balance_changed_underneath_is_409_and_saves_nothing(string writer)
    {
        var rival = new BumpAnyDebtBalanceBeforeSave();
        using var host = new ApiTestHost(createSchema: true, configureServices: s =>
        {
            s.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
            s.AddSingleton<IDbContextFactory<AppDbContext>>(sp =>
                new RivalFactory(sp.GetRequiredService<DbContextOptions<AppDbContext>>(), rival, sp.GetRequiredService<MyBudget.Security.IFieldProtector>()));
        });
        await host.SeedAsync(db => { db.Users.Add(new AppUser { Id = "user-a", UserName = "user-a", NormalizedUserName = "USER-A" }); return Task.CompletedTask; });
        var client = await host.CreateClientAsync("user-a");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await host.GetCsrfTokenAsync(client));
        var id = await CreateDebtAsync(client, "Loan", 1_000m);
        await Pay(client, id, 100m);
        var payment = await FirstPaymentIdAsync(client, id);
        var archived = await CreateDebtAsync(client, "Archived", 500m);
        await client.PostAsync($"/api/debts/{archived}/archive", null);
        rival.Armed = true;

        var res = writer switch
        {
            "update" => await client.PutAsJsonAsync($"/api/debts/{id}", new { name = "Renamed", originalPrincipal = 1_000m, currentBalance = (decimal?)null }),
            "pay" => await Pay(client, id, 10m),
            "edit-payment" => await client.PutAsJsonAsync($"/api/debts/payments/{payment}", new { amount = 5m, date = "2026-11-12", note = (string?)null }),
            "reconcile" => await client.PostAsJsonAsync($"/api/debts/{id}/reconcile", new { actualBalance = 500m, date = "2026-11-12" }),
            "archive" => await client.PostAsync($"/api/debts/{id}/archive", null),
            "restore" => await client.PostAsync($"/api/debts/{archived}/restore", null),
            _ => throw new ArgumentOutOfRangeException(nameof(writer)),
        };

        res.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DetailAsync(res)).Should().Be("That balance just changed. Please try again.");
        rival.Armed = false;
        var loan = await DebtAsync(client, id);
        loan.GetProperty("name").GetString().Should().Be("Loan");
        loan.GetProperty("isArchived").GetBoolean().Should().BeFalse();
        (await DebtAsync(client, archived)).GetProperty("isArchived").GetBoolean().Should().BeTrue();
        await using var db = await host.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var row = await db.DebtPayments.SingleAsync();
        row.AmountMinor.Should().Be(10_000, "only the setup payment, unedited");
        (await db.Transactions.CountAsync(t => t.Type == TransactionType.Transfer)).Should().Be(1);
    }

    private sealed class RivalFactory(DbContextOptions<AppDbContext> options, IInterceptor interceptor, MyBudget.Security.IFieldProtector protector) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<AppDbContext>(options).AddInterceptors(interceptor).Options, protector);
    }

    private sealed class BumpAnyDebtBalanceBeforeSave : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (Armed)
            {
                Armed = false;
                // Autocommits on the context's connection before SaveChanges opens its own transaction.
                await eventData.Context!.Database.ExecuteSqlRawAsync("UPDATE Debts SET CurrentBalanceMinor = 777", ct);
            }
            return result;
        }
    }

    // ----- shared debts (family members) -----

    private async Task ShareDebtAsync(int debt, string member, DebtRole role) =>
        await _host.SeedAsync(db =>
        {
            db.DebtMembers.Add(new MyBudget.Features.Sharing.Domain.DebtMember
            {
                DebtId = debt, UserId = member, Role = role, GrantedAt = DateTimeOffset.UnixEpoch,
            });
            return Task.CompletedTask;
        });

    [Fact]
    public async Task A_shared_debt_is_listed_under_shared_for_the_member_and_archived_shared_debts_stay_with_the_owner()
    {
        var owner = await CsrfClientAsync("dsh-owner");
        var shared = await CreateDebtAsync(owner, "Mortgage", 1_000m);
        var archived = await CreateDebtAsync(owner, "Old", 50m);
        await owner.PostAsync($"/api/debts/{archived}/archive", null);
        var member = await CsrfClientAsync("dsh-member");
        var own = await CreateDebtAsync(member, "Mine", 10m);
        await ShareDebtAsync(shared, "dsh-member", DebtRole.Viewer);
        await ShareDebtAsync(archived, "dsh-member", DebtRole.Viewer);

        var state = await StateAsync(member);

        state.GetProperty("owned").EnumerateArray().Select(d => d.GetProperty("id").GetInt32()).Should().Equal(own);
        var sharedRows = state.GetProperty("shared").EnumerateArray().ToList();
        sharedRows.Should().ContainSingle().Which.GetProperty("isOwned").GetBoolean().Should().BeFalse();
        sharedRows[0].GetProperty("id").GetInt32().Should().Be(shared);
        state.GetProperty("archived").GetArrayLength().Should().Be(0);
        var ownerState = await StateAsync(owner);
        ownerState.GetProperty("shared").GetArrayLength().Should().Be(0);
        ownerState.GetProperty("owned").EnumerateArray().Single().GetProperty("isOwned").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task An_Editor_pays_and_corrects_payments_on_a_shared_debt_but_cannot_rename_reconcile_or_archive()
    {
        var owner = await CsrfClientAsync("de-owner");
        var debt = await CreateDebtAsync(owner, "Mortgage", 1_000m);
        (await Pay(owner, debt, 100m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var editor = await CsrfClientAsync("de-editor");
        await ShareDebtAsync(debt, "de-editor", DebtRole.Editor);

        (await Pay(editor, debt, 50m)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var payments = await editor.GetFromJsonAsync<JsonElement>($"/api/debts/{debt}/payments");
        payments.GetArrayLength().Should().Be(2);
        var ownersPayment = payments.EnumerateArray().Single(p => p.GetProperty("amountMinor").GetInt64() == 10_000).GetProperty("id").GetInt32();
        (await editor.PutAsJsonAsync($"/api/debts/payments/{ownersPayment}", new { amount = 200m, date = "2026-11-12", note = "fix" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await DebtAsync(owner, debt)).GetProperty("balanceMinor").GetInt64().Should().Be(75_000);
        (await editor.PutAsJsonAsync($"/api/debts/{debt}", new { name = "Hacked", originalPrincipal = 1m, currentBalance = (decimal?)null }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await editor.PostAsJsonAsync($"/api/debts/{debt}/reconcile", new { actualBalance = 1m, date = "2026-11-12" }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await editor.PostAsync($"/api/debts/{debt}/archive", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await using var db = await DbAsync();
        (await db.Debts.SingleAsync(d => d.Id == debt)).Name.Should().Be("Mortgage");
        (await db.Transactions.CountAsync(t => t.UserId == "de-editor" && t.Type == TransactionType.Transfer)).Should().Be(1);
        (await db.Transactions.CountAsync(t => t.UserId == "de-owner" && t.Type == TransactionType.Transfer)).Should().Be(1);
    }

    [Fact]
    public async Task A_Viewer_reads_the_payment_history_but_cannot_pay_or_edit_and_nothing_changes()
    {
        var owner = await CsrfClientAsync("dv-owner");
        var debt = await CreateDebtAsync(owner, "Mortgage", 1_000m);
        await Pay(owner, debt, 100m);
        var payment = (await owner.GetFromJsonAsync<JsonElement>($"/api/debts/{debt}/payments"))
            .EnumerateArray().Single().GetProperty("id").GetInt32();
        var viewer = await CsrfClientAsync("dv-viewer");
        await ShareDebtAsync(debt, "dv-viewer", DebtRole.Viewer);

        (await viewer.GetAsync($"/api/debts/{debt}/payments")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Pay(viewer, debt, 10m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await viewer.PutAsJsonAsync($"/api/debts/payments/{payment}", new { amount = 5m, date = "2026-11-12", note = (string?)null }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await DebtAsync(owner, debt)).GetProperty("balanceMinor").GetInt64().Should().Be(90_000);
        await using var db = await DbAsync();
        (await db.DebtPayments.CountAsync(p => p.DebtId == debt)).Should().Be(1);
        (await db.Transactions.AnyAsync(t => t.UserId == "dv-viewer")).Should().BeFalse();
    }

    [Fact]
    public async Task A_stranger_gets_404_on_a_shared_debts_history_and_cannot_pay_it()
    {
        var owner = await CsrfClientAsync("dst-owner");
        var debt = await CreateDebtAsync(owner, "Mortgage", 1_000m);
        var member = await CsrfClientAsync("dst-member");
        await ShareDebtAsync(debt, "dst-member", DebtRole.Editor);
        var stranger = await CsrfClientAsync("dst-stranger");

        (await stranger.GetAsync($"/api/debts/{debt}/payments")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Pay(stranger, debt, 10m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var state = await StateAsync(stranger);
        state.GetProperty("shared").GetArrayLength().Should().Be(0);
        (await member.GetAsync($"/api/debts/{debt}/payments")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await DebtAsync(owner, debt)).GetProperty("balanceMinor").GetInt64().Should().Be(100_000);
    }

    [Fact]
    public async Task A_member_revoked_mid_session_gets_404_on_the_next_read_and_cannot_pay()
    {
        var owner = await CsrfClientAsync("dr-owner");
        var debt = await CreateDebtAsync(owner, "Mortgage", 1_000m);
        var member = await CsrfClientAsync("dr-member");
        await ShareDebtAsync(debt, "dr-member", DebtRole.Editor);
        (await Pay(member, debt, 10m)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await _host.SeedAsync(db =>
        {
            db.DebtMembers.RemoveRange(db.DebtMembers.Where(m => m.DebtId == debt));
            return Task.CompletedTask;
        });

        (await member.GetAsync($"/api/debts/{debt}/payments")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Pay(member, debt, 10m)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StateAsync(member)).GetProperty("shared").GetArrayLength().Should().Be(0);
        (await DebtAsync(owner, debt)).GetProperty("balanceMinor").GetInt64().Should().Be(99_000);
    }

    [Fact]
    public async Task A_shared_debt_forecast_counts_the_members_recurring_allocation_but_not_a_strangers()
    {
        var owner = await CsrfClientAsync("df-owner");
        var debt = await CreateDebtAsync(owner, "Mortgage", 1_000m);
        await CsrfClientAsync("df-member");
        await CsrfClientAsync("df-stranger");
        await ShareDebtAsync(debt, "df-member", DebtRole.Editor);

        await AddAllocationAsync("df-stranger", debt, 10_000, RecurrenceFrequency.Monthly);
        (await DebtAsync(owner, debt)).GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.Null);

        await AddAllocationAsync("df-member", debt, 10_000, RecurrenceFrequency.Monthly);
        (await DebtAsync(owner, debt)).GetProperty("estimatedPayoffDate").ValueKind.Should().Be(JsonValueKind.String);
    }
}
