using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Budgeting;

public class CarryOverPlanPersistenceTests : IClassFixture<SqliteInMemoryFixture>
{
    private readonly SqliteInMemoryFixture _fx;
    public CarryOverPlanPersistenceTests(SqliteInMemoryFixture fx) => _fx = fx;

    private async Task<int> SeedCategoryAsync(string user, string name)
    {
        await using var ctx = _fx.NewContext();
        if (!await ctx.Users.AnyAsync(u => u.Id == user))
            ctx.Users.Add(TestData.User(user));
        var cat = new Category { UserId = user, Name = name, Kind = CategoryKind.Expense };
        ctx.Categories.Add(cat);
        await ctx.SaveChangesAsync();
        return cat.Id;
    }

    [Fact]
    public async Task Plan_with_months_round_trips()
    {
        var user = "u-plan-rt";
        var catId = await SeedCategoryAsync(user, "Groceries");
        int planId;
        await using (var ctx = _fx.NewContext())
        {
            var plan = new CarryOverPlan
            {
                UserId = user, CategoryId = catId, Mode = CarryOverMode.Pick, StartYear = 2026, StartMonth = 11,
                Months =
                {
                    new CarryOverPlanMonth { Year = 2026, Month = 9, Treatment = CarryMonthTreatment.Count },
                    new CarryOverPlanMonth { Year = 2026, Month = 10, Treatment = CarryMonthTreatment.Ignore },
                },
            };
            ctx.CarryOverPlans.Add(plan);
            await ctx.SaveChangesAsync();
            planId = plan.Id;
        }

        await using var read = _fx.NewContext();
        var loaded = await read.CarryOverPlans.Include(p => p.Months).SingleAsync(p => p.Id == planId);
        loaded.UserId.Should().Be(user);
        loaded.CategoryId.Should().Be(catId);
        loaded.Mode.Should().Be(CarryOverMode.Pick);
        loaded.StartYear.Should().Be(2026);
        loaded.StartMonth.Should().Be(11);
        loaded.RangeFromYear.Should().BeNull();
        loaded.RangeToMonth.Should().BeNull();
        loaded.Months.Should().HaveCount(2);
        loaded.Months.Single(m => m.Month == 9).Treatment.Should().Be(CarryMonthTreatment.Count);
        loaded.Months.Single(m => m.Month == 10).Treatment.Should().Be(CarryMonthTreatment.Ignore);
        loaded.Months.Should().OnlyContain(m => m.PlanId == planId && m.Year == 2026);
    }

    [Fact]
    public async Task Second_plan_for_same_category_violates_unique_index()
    {
        var user = "u-plan-uq";
        var catId = await SeedCategoryAsync(user, "Fuel");
        await using var ctx = _fx.NewContext();
        ctx.CarryOverPlans.Add(new CarryOverPlan { UserId = user, CategoryId = catId, Mode = CarryOverMode.Fresh, StartYear = 2026, StartMonth = 1 });
        await ctx.SaveChangesAsync();

        await using var ctx2 = _fx.NewContext();
        ctx2.CarryOverPlans.Add(new CarryOverPlan { UserId = user, CategoryId = catId, Mode = CarryOverMode.Range, StartYear = 2026, StartMonth = 2 });
        var act = () => ctx2.SaveChangesAsync();
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Deleting_category_deletes_plan_and_months()
    {
        var user = "u-plan-del";
        var catId = await SeedCategoryAsync(user, "Hobbies");
        int planId;
        await using (var ctx = _fx.NewContext())
        {
            var plan = new CarryOverPlan
            {
                UserId = user, CategoryId = catId, Mode = CarryOverMode.Pick, StartYear = 2026, StartMonth = 11,
                Months = { new CarryOverPlanMonth { Year = 2026, Month = 10, Treatment = CarryMonthTreatment.Count } },
            };
            ctx.CarryOverPlans.Add(plan);
            await ctx.SaveChangesAsync();
            planId = plan.Id;
        }

        await using (var ctx = _fx.NewContext())
        {
            ctx.Categories.Remove(await ctx.Categories.SingleAsync(c => c.Id == catId));
            await ctx.SaveChangesAsync();
        }

        await using var read = _fx.NewContext();
        (await read.CarryOverPlans.Where(p => p.CategoryId == catId).ToListAsync()).Should().BeEmpty();
        (await read.CarryOverPlanMonths.Where(m => m.PlanId == planId).ToListAsync()).Should().BeEmpty();
    }
}
