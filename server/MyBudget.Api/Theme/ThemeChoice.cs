namespace MyBudget.Data;

/// <summary>The user's saved appearance choice: a skin family crossed with light/dark. Names are a frozen frontend contract.</summary>
public enum ThemeChoice
{
    PokeDaylight,
    PokeMidnight,
    BudgetLight,
    BudgetDark,
}

public static class ThemeChoiceExtensions
{
    /// <summary>Name of the cookie the SPA and the server shell share.</summary>
    public const string CookieName = "pm-theme";

    /// <summary>Choice for a user who has never chosen (no stored value, no cookie): light, matching the shipped index.html.</summary>
    public const ThemeChoice Default = ThemeChoice.BudgetLight;

    /// <summary>True when the choice is a dark mode.</summary>
    public static bool IsDark(this ThemeChoice c) => c is ThemeChoice.PokeMidnight or ThemeChoice.BudgetDark;

    /// <summary>The SPA's <c>data-theme</c> token (light/dark) for this choice.</summary>
    public static string DataTheme(this ThemeChoice c) => c.IsDark() ? "dark" : "light";

    /// <summary>Parse a stored token (cookie / DB), tolerant of case; unknown / null gives <see cref="Default"/>.</summary>
    public static ThemeChoice ParseOrDefault(string? value) =>
        Enum.TryParse<ThemeChoice>(value, ignoreCase: true, out var c) && Enum.IsDefined(c) ? c : Default;

    /// <summary>Parse a stored token, returning null (not the default) when missing/unknown.</summary>
    public static ThemeChoice? TryParse(string? value) =>
        Enum.TryParse<ThemeChoice>(value, ignoreCase: true, out var c) && Enum.IsDefined(c) ? c : null;

    /// <summary>Write the JS-readable, 1-year <c>pm-theme</c> cookie the SPA bootstrap reads.</summary>
    public static void AppendThemeCookie(HttpResponse res, ThemeChoice choice, bool isHttps) =>
        res.Cookies.Append(CookieName, choice.ToString(), new CookieOptions
        {
            Path = "/",
            MaxAge = TimeSpan.FromDays(365),
            HttpOnly = false, // the frontend reads it from document.cookie
            SameSite = SameSiteMode.Lax,
            Secure = isHttps,
        });
}
