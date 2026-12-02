using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Budgeting.Dtos;
using MyBudget.Features.Budgeting.Services;

namespace MyBudget.Tests.Budgeting;

public class CarryOverPlanServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    private static readonly FixedTimeProvider Clock = new(new DateTimeOffset(2026, 11, 14, 12, 0, 0, TimeSpan.Zero));

    private CarryOverPlanService Svc => new(fx);

    private async Task<int> SeedCategoryAsync(string user, long defaultMinor = 0, bool defaultCarry = false)
    {
        await using var ctx = fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == user))
            ctx.Users.Add(TestData.User(user));
        var cat = new Category
        {
            UserId = user, Name = "Groceries", Kind = CategoryKind.Expense,
            DefaultBudgetMinor = defaultMinor, DefaultBudgetCarryOver = defaultCarry,
        };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        return cat.Id;
    }

    private async Task AddBudgetAsync(string user, int cat, int year, int month, long limitMinor, bool carry = false)
    {
        await using var ctx = fx.NewContext();
        ctx.Budgets.Add(new Budget
        {
            UserId = user, CategoryId = cat, Year = year, Month = month, LimitMinor = limitMinor, EnableCarryOver = carry,
        });
        await ctx.SaveChangesAsync();
    }

    private async Task AddSpendAsync(string user, int cat, int year, int month, long amountMinor)
    {
        await using var ctx = fx.NewContext();
        ctx.Transactions.Add(new Transaction
        {
            UserId = user, CategoryId = cat, AmountMinor = amountMinor,
            Date = new DateOnly(year, month, 5), Type = TransactionType.Standard,
        });
        await ctx.SaveChangesAsync();
    }

    private async Task AddPlanAsync(string user, int cat, CarryOverMode mode, int sy, int sm,
        params (int Y, int M, CarryMonthTreatment T)[] months)
    {
        await using var ctx = fx.NewContext();
        var plan = new CarryOverPlan { UserId = user, CategoryId = cat, Mode = mode, StartYear = sy, StartMonth = sm };
        foreach (var m in months)
            plan.Months.Add(new CarryOverPlanMonth { Year = m.Y, Month = m.M, Treatment = m.T });
        ctx.CarryOverPlans.Add(plan);
        await ctx.SaveChangesAsync();
    }

    private async Task SetCarryAsync(string user, int cat, int year, int month, bool carry)
    {
        await using var ctx = fx.NewContext();
        (await ctx.Budgets.SingleAsync(b => b.UserId == user && b.CategoryId == cat && b.Year == year && b.Month == month))
            .EnableCarryOver = carry;
        await ctx.SaveChangesAsync();
    }

    private async Task<long> CarryAsync(string user, int cat, int year, int month) =>
        (await new BudgetingService(fx, Clock).GetMonthlyReportAsync(user, year, month))
            .Single(r => r.CategoryId == cat).CarryOverMinor;

    private async Task<CarryHistory> HistoryAsync(string user, int cat, int year, int month, YearMonth? before = null) =>
        (await Svc.GetHistoryAsync(user, cat, year, month, before))!;

    private static SaveCarryPlan SaveFrom(int cat, int year, int month, CarryPrefill p, decimal limit) =>
        new(cat, year, month, p.Mode, p.RangeFrom, p.RangeTo, p.Picks, limit, p.KeepStart);

    private static SaveCarryPlan Save(int cat, IReadOnlyList<CarryPick> months, CarryOverMode mode = CarryOverMode.Pick,
        decimal limit = 100m, YearMonth? from = null, YearMonth? to = null, bool keepStart = false) =>
        new(cat, 2026, 11, mode, from, to, months, limit, keepStart);

    [Fact]
    public async Task History_lists_12_months_newest_first_with_leftovers()
    {
        const string user = "cps-12";
        var cat = await SeedCategoryAsync(user);
        for (var i = 0; i < 17; i++) // Jun 2025 .. Oct 2026
            await AddBudgetAsync(user, cat, 2025 + (5 + i) / 12, (5 + i) % 12 + 1, 10_000);
        await AddSpendAsync(user, cat, 2026, 10, 4_000);

        var h = await HistoryAsync(user, cat, 2026, 11);

        h.Months.Should().HaveCount(12);
        h.Months[0].Should().Match<CarryHistoryMonth>(m =>
            m.Year == 2026 && m.Month == 10 && m.BudgetMinor == 10_000 && m.SpentMinor == 4_000
            && m.LeftoverMinor == 6_000 && m.HasBudget);
        h.Months[^1].Should().Match<CarryHistoryMonth>(m => m.Year == 2025 && m.Month == 11);
        h.HasOlder.Should().BeTrue();
    }

    [Fact]
    public async Task History_marks_no_budget_months()
    {
        const string user = "cps-nobudget";
        var cat = await SeedCategoryAsync(user);
        await AddSpendAsync(user, cat, 2026, 7, 21_000);
        await AddBudgetAsync(user, cat, 2026, 8, 10_000);

        var h = await HistoryAsync(user, cat, 2026, 11);

        var jul = h.Months.Single(m => m.Month == 7);
        jul.HasBudget.Should().BeFalse();
        jul.BudgetMinor.Should().BeNull();
        jul.SpentMinor.Should().Be(21_000);
        jul.LeftoverMinor.Should().Be(-21_000);
        h.Months.Single(m => m.Month == 8).HasBudget.Should().BeTrue();
    }

    [Fact]
    public async Task History_stops_at_earliest_activity_and_sets_HasOlder()
    {
        const string user = "cps-earliest";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 9, 10_000);
        await AddBudgetAsync(user, cat, 2026, 10, 10_000);

        var h = await HistoryAsync(user, cat, 2026, 11);
        h.Months.Select(m => m.Month).Should().Equal(10, 9);
        h.HasOlder.Should().BeFalse();

        (await HistoryAsync(user, cat, 2026, 11, new YearMonth(2026, 9))).Months.Should().BeEmpty();

        const string user2 = "cps-earliest2";
        var cat2 = await SeedCategoryAsync(user2);
        await AddBudgetAsync(user2, cat2, 2025, 6, 10_000);
        var page2 = await HistoryAsync(user2, cat2, 2026, 11, new YearMonth(2025, 11));
        page2.Months.Should().HaveCount(5);
        page2.Months[^1].Should().Match<CarryHistoryMonth>(m => m.Year == 2025 && m.Month == 6);
        page2.HasOlder.Should().BeFalse();
    }

    [Fact]
    public async Task History_with_no_activity_is_empty()
    {
        const string user = "cps-empty";
        var cat = await SeedCategoryAsync(user);
        var h = await HistoryAsync(user, cat, 2026, 11);
        h.Months.Should().BeEmpty();
        h.HasOlder.Should().BeFalse();
    }

    [Fact]
    public async Task Prefill_fresh_when_no_plan_and_off()
    {
        const string user = "cps-fresh";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 10, 10_000);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000);

        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;

        p.Mode.Should().Be(CarryOverMode.Fresh);
        p.KeepStart.Should().BeFalse();
        p.Start.Should().Be(new YearMonth(2026, 11));
        p.Picks.Should().BeEmpty();
    }

    [Fact]
    public async Task Prefill_keepStart_when_plan_and_on()
    {
        const string user = "cps-keep";
        var cat = await SeedCategoryAsync(user);
        foreach (var m in new[] { 7, 8, 9, 10 })
            await AddBudgetAsync(user, cat, 2026, m, 10_000, carry: m >= 9);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000, carry: true);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 9, (2026, 7, CarryMonthTreatment.Count));

        var h = await HistoryAsync(user, cat, 2026, 11);
        var p = h.Prefill;

        p.KeepStart.Should().BeTrue();
        p.Start.Should().Be(new YearMonth(2026, 9));
        p.Mode.Should().Be(CarryOverMode.Pick);
        p.Picks.Should().ContainSingle().Which.Should().Be(new CarryPick(2026, 7, CarryMonthTreatment.Count));
        p.PickFacts.Should().ContainSingle().Which.Month.Should().Be(7);
        p.AutoMonths.Select(m => m.Month).Should().Equal(10, 9);
        h.Months.First().Month.Should().Be(8, "the list starts before Start when the start is kept");
    }

    [Fact]
    public async Task Prefill_reenable_adds_carry_on_months_as_Count()
    {
        const string user = "cps-reenable";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 7, 10_000);
        await AddBudgetAsync(user, cat, 2026, 8, 10_000, carry: false);
        await AddBudgetAsync(user, cat, 2026, 9, 10_000, carry: true);
        await AddBudgetAsync(user, cat, 2026, 10, 10_000, carry: true);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000, carry: false);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 9, (2026, 7, CarryMonthTreatment.Count));

        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;

        p.KeepStart.Should().BeFalse();
        p.Start.Should().Be(new YearMonth(2026, 11));
        p.Mode.Should().Be(CarryOverMode.Pick);
        p.Picks.Select(x => x.Month).Should().BeEquivalentTo(new[] { 7, 9, 10 });
        p.Picks.Should().OnlyContain(x => x.Treatment == CarryMonthTreatment.Count);
        p.AutoMonths.Should().BeEmpty();
    }

    [Fact]
    public async Task Prefill_legacy_ticks_all_months_since_first_budget()
    {
        const string user = "cps-legacy";
        var cat = await SeedCategoryAsync(user);
        foreach (var m in new[] { 8, 9, 10, 11 })
            await AddBudgetAsync(user, cat, 2026, m, 10_000, carry: true);

        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;

        p.Mode.Should().Be(CarryOverMode.Pick);
        p.KeepStart.Should().BeFalse();
        p.Start.Should().Be(new YearMonth(2026, 11));
        p.Picks.Select(x => x.Month).Should().Equal(8, 9, 10);
        p.Picks.Should().OnlyContain(x => x.Treatment == CarryMonthTreatment.Count);
    }

    [Fact]
    public async Task Legacy_prefill_saved_unchanged_keeps_amount()
    {
        const string user = "cps-legacy-keep";
        var cat = await SeedCategoryAsync(user);
        foreach (var m in new[] { 8, 9, 10, 11 })
            await AddBudgetAsync(user, cat, 2026, m, 10_000, carry: true);
        await AddSpendAsync(user, cat, 2026, 8, 4_000);
        await AddSpendAsync(user, cat, 2026, 9, 12_000);
        var before = await CarryAsync(user, cat, 2026, 11);
        before.Should().Be(14_000);

        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;
        await Svc.SaveAsync(user, SaveFrom(cat, 2026, 11, p, 100m));

        (await CarryAsync(user, cat, 2026, 11)).Should().Be(before);
    }

    [Fact]
    public async Task Reenable_prefill_saved_unchanged_keeps_amount()
    {
        const string user = "cps-reenable-keep";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 7, 10_000);
        await AddBudgetAsync(user, cat, 2026, 8, 10_000);
        await AddBudgetAsync(user, cat, 2026, 9, 10_000, carry: true);
        await AddBudgetAsync(user, cat, 2026, 10, 10_000, carry: true);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000, carry: true);
        await AddSpendAsync(user, cat, 2026, 7, 3_000);
        await AddSpendAsync(user, cat, 2026, 9, 2_000);
        await AddSpendAsync(user, cat, 2026, 10, 15_000);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 9, (2026, 7, CarryMonthTreatment.Count));
        var before = await CarryAsync(user, cat, 2026, 11);
        before.Should().Be(10_000); // Jul +7000, Sep +8000, Oct -5000

        await SetCarryAsync(user, cat, 2026, 11, false);
        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;
        await Svc.SaveAsync(user, SaveFrom(cat, 2026, 11, p, 100m));

        (await CarryAsync(user, cat, 2026, 11)).Should().Be(before);
    }

    [Fact]
    public async Task Legacy_save_does_not_change_earlier_months_carry()
    {
        const string user = "cps-legacy-earlier";
        var cat = await SeedCategoryAsync(user);
        foreach (var m in new[] { 8, 9, 10, 11 })
            await AddBudgetAsync(user, cat, 2026, m, 10_000, carry: true);
        await AddSpendAsync(user, cat, 2026, 8, 4_000);
        await AddSpendAsync(user, cat, 2026, 9, 12_000);
        var octBefore = await CarryAsync(user, cat, 2026, 10);
        octBefore.Should().Be(4_000);

        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;
        await Svc.SaveAsync(user, SaveFrom(cat, 2026, 11, p, 100m));

        (await CarryAsync(user, cat, 2026, 10)).Should().Be(octBefore);
    }

    [Fact]
    public async Task Reenable_save_does_not_change_earlier_months_carry()
    {
        const string user = "cps-reenable-earlier";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 7, 10_000);
        await AddBudgetAsync(user, cat, 2026, 8, 10_000);
        await AddBudgetAsync(user, cat, 2026, 9, 10_000, carry: true);
        await AddBudgetAsync(user, cat, 2026, 10, 10_000, carry: true);
        await AddBudgetAsync(user, cat, 2026, 11, 10_000, carry: true);
        await AddSpendAsync(user, cat, 2026, 7, 3_000);
        await AddSpendAsync(user, cat, 2026, 9, 2_000);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 9, (2026, 7, CarryMonthTreatment.Count));
        var octBefore = await CarryAsync(user, cat, 2026, 10);
        octBefore.Should().Be(15_000); // Jul +7000, Sep +8000

        await SetCarryAsync(user, cat, 2026, 11, false);
        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;
        await Svc.SaveAsync(user, SaveFrom(cat, 2026, 11, p, 100m));

        (await CarryAsync(user, cat, 2026, 10)).Should().Be(octBefore);
    }

    [Fact]
    public async Task Save_rejects_month_not_before_start()
    {
        const string user = "cps-notbefore";
        var cat = await SeedCategoryAsync(user);
        var act = () => Svc.SaveAsync(user, Save(cat, [new(2026, 11, CarryMonthTreatment.Count)]));
        (await act.Should().ThrowAsync<CarryPlanException>()).WithMessage("Pick months before the start month.");
    }

    [Fact]
    public async Task Save_rejects_duplicates()
    {
        const string user = "cps-dupes";
        var cat = await SeedCategoryAsync(user);
        var act = () => Svc.SaveAsync(user,
            Save(cat, [new(2026, 9, CarryMonthTreatment.Count), new(2026, 9, CarryMonthTreatment.Ignore)]));
        (await act.Should().ThrowAsync<CarryPlanException>()).WithMessage("Each month can only be picked once.");
    }

    [Fact]
    public async Task Save_rejects_mismatched_range()
    {
        const string user = "cps-range";
        var cat = await SeedCategoryAsync(user);
        var act = () => Svc.SaveAsync(user,
            Save(cat, [new(2026, 7, CarryMonthTreatment.Count), new(2026, 9, CarryMonthTreatment.Count)],
                CarryOverMode.Range, from: new YearMonth(2026, 7), to: new YearMonth(2026, 9)));
        (await act.Should().ThrowAsync<CarryPlanException>()).WithMessage("The range doesn't match the months picked.");
    }

    [Fact]
    public async Task Save_accepts_matching_range_and_stores_it()
    {
        const string user = "cps-range-ok";
        var cat = await SeedCategoryAsync(user);
        await Svc.SaveAsync(user,
            Save(cat, [new(2026, 8, CarryMonthTreatment.Count), new(2026, 9, CarryMonthTreatment.Ignore)],
                CarryOverMode.Range, from: new YearMonth(2026, 8), to: new YearMonth(2026, 9)));

        var p = (await HistoryAsync(user, cat, 2026, 11)).Prefill;
        p.Mode.Should().Be(CarryOverMode.Range);
        p.RangeFrom.Should().Be(new YearMonth(2026, 8));
        p.RangeTo.Should().Be(new YearMonth(2026, 9));
        p.Picks.Should().HaveCount(2);
    }

    [Fact]
    public async Task Save_rejects_fresh_with_months()
    {
        const string user = "cps-fresh-months";
        var cat = await SeedCategoryAsync(user);
        var act = () => Svc.SaveAsync(user,
            Save(cat, [new(2026, 9, CarryMonthTreatment.Count)], CarryOverMode.Fresh));
        (await act.Should().ThrowAsync<CarryPlanException>()).WithMessage("Start fresh can't include months.");
    }

    [Fact]
    public async Task Save_rejects_zero_limit()
    {
        const string user = "cps-zero";
        var cat = await SeedCategoryAsync(user);
        var act = () => Svc.SaveAsync(user, Save(cat, [], CarryOverMode.Fresh, limit: 0m));
        (await act.Should().ThrowAsync<CarryPlanException>()).WithMessage("Set a budget before turning on Carry-over.");
    }

    [Fact]
    public async Task Save_sets_budget_row_carry_on()
    {
        const string user = "cps-row";
        var cat = await SeedCategoryAsync(user);
        await AddBudgetAsync(user, cat, 2026, 11, 5_000, carry: false);

        await Svc.SaveAsync(user, Save(cat, [], CarryOverMode.Fresh, limit: 80m));

        await using var ctx = fx.NewContext();
        var row = await ctx.Budgets.SingleAsync(b => b.UserId == user && b.CategoryId == cat && b.Year == 2026 && b.Month == 11);
        row.LimitMinor.Should().Be(8_000);
        row.EnableCarryOver.Should().BeTrue();
        (await ctx.CarryOverPlans.SingleAsync(p => p.UserId == user && p.CategoryId == cat)).Mode.Should().Be(CarryOverMode.Fresh);
    }

    [Fact]
    public async Task Save_keepStart_preserves_start()
    {
        const string user = "cps-keepstart";
        var cat = await SeedCategoryAsync(user);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 9, (2026, 6, CarryMonthTreatment.Count));

        await Svc.SaveAsync(user,
            Save(cat, [new(2026, 7, CarryMonthTreatment.Ignore)], keepStart: true));

        await using var ctx = fx.NewContext();
        var plan = await ctx.CarryOverPlans.Include(p => p.Months).SingleAsync(p => p.UserId == user && p.CategoryId == cat);
        (plan.StartYear, plan.StartMonth).Should().Be((2026, 9));
        plan.Months.Should().ContainSingle().Which.Month.Should().Be(7, "saving replaces the picks");
    }

    [Fact]
    public async Task Save_without_keepStart_moves_start_to_viewed_month()
    {
        const string user = "cps-movestart";
        var cat = await SeedCategoryAsync(user);
        await AddPlanAsync(user, cat, CarryOverMode.Pick, 2026, 9);

        await Svc.SaveAsync(user, Save(cat, [new(2026, 10, CarryMonthTreatment.Count)]));

        await using var ctx = fx.NewContext();
        var plan = await ctx.CarryOverPlans.SingleAsync(p => p.UserId == user && p.CategoryId == cat);
        (plan.StartYear, plan.StartMonth).Should().Be((2026, 11));
    }

    [Fact]
    public async Task Another_users_category_is_rejected_on_save_and_null_on_history()
    {
        const string owner = "cps-owner", stranger = "cps-stranger";
        var cat = await SeedCategoryAsync(owner);
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User(stranger));
            await ctx.SaveChangesAsync();
        }

        (await Svc.GetHistoryAsync(stranger, cat, 2026, 11, null)).Should().BeNull();
        var act = () => Svc.SaveAsync(stranger, Save(cat, [], CarryOverMode.Fresh));
        await act.Should().ThrowAsync<CarryPlanException>();
        await using var read = fx.NewContext();
        (await read.CarryOverPlans.AnyAsync(p => p.CategoryId == cat)).Should().BeFalse();
    }
}
