namespace MyBudget.Common;

/// <summary>
/// Converts between the API-facing <see cref="decimal"/> dollar amounts and the integer minor units
/// (cents) stored in SQLite. Money is persisted as <c>INTEGER</c> rather than <c>decimal</c> because EF
/// Core maps <c>decimal</c> to <c>TEXT</c> in SQLite, which would make <c>SUM</c>/<c>ORDER BY</c> operate
/// lexicographically and corrupt aggregates.
/// </summary>
public static class Money
{
    /// <summary>Converts a decimal amount to integer minor units (away-from-zero).</summary>
    public static long ToMinor(decimal value)
        => (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero);

    /// <summary>Converts integer minor units back to a decimal amount.</summary>
    public static decimal FromMinor(long minor) => minor / 100m;
}
