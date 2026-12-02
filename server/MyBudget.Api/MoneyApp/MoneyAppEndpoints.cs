using MyBudget.Data;

namespace MyBudget.MoneyApp;

/// <summary>Serves the React SPA (built into wwwroot/money) with a history-API fallback.</summary>
public static class MoneyAppEndpoints
{
    public const string BasePath = "/money";

    public static IResult ServeShell(string indexPath, HttpContext http)
    {
        if (!File.Exists(indexPath))
            return Results.Text(
                "The frontend hasn't been built. Run npm run build at the repo root.",
                "text/plain", statusCode: 503);

        // Always revalidate the shell so a new build's fingerprinted assets are picked up immediately.
        http.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";

        // Stamp the saved theme's mode onto <html> so first paint matches it (no flash before the
        // bundle runs). Done server-side so no inline script is needed (CSP-safe).
        var theme = ThemeChoiceExtensions.ParseOrDefault(http.Request.Cookies[ThemeChoiceExtensions.CookieName]);
        var html = File.ReadAllText(indexPath)
            .Replace("data-theme=\"light\"", $"data-theme=\"{theme.DataTheme()}\"", StringComparison.Ordinal);
        return Results.Text(html, "text/html; charset=utf-8");
    }

    /// <summary>Fingerprinted build assets are immutable; other /money static files revalidate.</summary>
    public static string? AssetCacheControl(PathString path)
    {
        if (path.StartsWithSegments($"{BasePath}/assets"))
            return "public, max-age=31536000, immutable";
        if (path.StartsWithSegments(BasePath))
            return "no-cache";
        return null;
    }

    /// <summary>
    /// History-fallback route. The <c>nonfile</c> constraint means file-like paths (/money/assets/index-abc.js)
    /// match no endpoint, so UseStaticFiles serves them (or they 404) instead of the shell.
    /// </summary>
    public const string FallbackPattern = BasePath + "/{**path:nonfile}";

    public static WebApplication MapMoneyApp(this WebApplication app)
    {
        var index = Path.Combine(
            app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "money", "index.html");

        app.MapGet("/", () => Results.Redirect(BasePath + "/")).AllowAnonymous();
        // The theme picker's "classic" choices reload to /app; send them to the SPA.
        app.MapGet("/app", () => Results.Redirect(BasePath + "/")).AllowAnonymous();
        app.MapGet("/app/{**rest}", () => Results.Redirect(BasePath + "/")).AllowAnonymous();
        app.MapGet(BasePath, (HttpContext http) => ServeShell(index, http)).RequireAuthorization();
        app.MapGet(FallbackPattern, (HttpContext http) => ServeShell(index, http)).RequireAuthorization();
        return app;
    }
}
