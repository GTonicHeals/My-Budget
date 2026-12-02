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

    /// <summary>Largest absolute dollar amount accepted from input (keeps SUMs of many rows far from overflow).</summary>
    public const decimal MaxInputMajor = 10_000_000_000m;

    /// <summary>
    /// Validated conversion for user input: rejects sub-cent precision (never silently rounds) and
    /// out-of-range values. On failure <paramref name="error"/> is a message safe to show the user.
    /// </summary>
    public static bool TryToMinor(decimal value, out long minor, out string error)
    {
        minor = 0;
        if (Math.Abs(value) > MaxInputMajor)
        {
            error = $"Amount must be between -{MaxInputMajor:N0} and {MaxInputMajor:N0}.";
            return false;
        }
        if (decimal.Round(value, 2, MidpointRounding.AwayFromZero) != value)
        {
            error = "Amount can have at most two decimal places.";
            return false;
        }
        minor = ToMinor(value);
        error = string.Empty;
        return true;
    }

    /// <summary>Converts integer minor units back to a decimal amount.</summary>
    public static decimal FromMinor(long minor) => minor / 100m;
}
