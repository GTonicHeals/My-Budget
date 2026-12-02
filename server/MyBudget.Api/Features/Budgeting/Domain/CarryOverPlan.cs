using MyBudget.Data;

namespace MyBudget.Features.Budgeting.Domain;

/// <summary>How a category's Carry-over history is seeded.</summary>
public enum CarryOverMode
{
    /// <summary>Carry-over starts clean from <see cref="CarryOverPlan.StartYear"/>/<see cref="CarryOverPlan.StartMonth"/>.</summary>
    Fresh = 0,
    /// <summary>Individually chosen months count or are ignored, per <see cref="CarryOverPlanMonth"/>.</summary>
    Pick = 1,
    /// <summary>A contiguous range of months (RangeFrom..RangeTo) feeds the Carry-over.</summary>
    Range = 2,
}

/// <summary>Whether a month in a plan feeds the Carry-over or is skipped.</summary>
public enum CarryMonthTreatment
{
    Count = 0,
    Ignore = 1,
}

/// <summary>A per-category Carry-over plan: which past months feed the Carry-over.</summary>
public class CarryOverPlan
{
    public int Id { get; set; }
    public string UserId { get; set; } = default!;
    public int CategoryId { get; set; }

    public CarryOverMode Mode { get; set; }

    public int StartYear { get; set; }
    public int StartMonth { get; set; }      // 1-12

    public int? RangeFromYear { get; set; }
    public int? RangeFromMonth { get; set; } // 1-12
    public int? RangeToYear { get; set; }
    public int? RangeToMonth { get; set; }   // 1-12

    public List<CarryOverPlanMonth> Months { get; set; } = new();

    public Category Category { get; set; } = default!;
    public AppUser User { get; set; } = default!;
}

/// <summary>A single month's treatment within a <see cref="CarryOverPlan"/>.</summary>
public class CarryOverPlanMonth
{
    public int Id { get; set; }
    public int PlanId { get; set; }

    public int Year { get; set; }
    public int Month { get; set; }           // 1-12

    public CarryMonthTreatment Treatment { get; set; }

    public CarryOverPlan Plan { get; set; } = default!;
}
