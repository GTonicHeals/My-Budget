using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MyBudget.Api;
using MyBudget.Components;
using MyBudget.Components.Account;
using MyBudget.Data;

var builder = WebApplication.CreateBuilder(args);

// Behind a TLS-terminating reverse proxy the app sees plain HTTP; honour X-Forwarded-For/-Proto so the
// request scheme is https (Secure cookies, antiforgery, https redirects and links). Proxies are not
// pinned: the app must only be reachable through the proxy, otherwise a client could spoof these headers.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

// Cookies are Secure-only by default outside Development. A deployment that serves plain HTTP (for example
// the Docker image on localhost, before a TLS reverse proxy is put in front) sets Cookies:RequireHttps=false,
// otherwise the browser would drop the sign-in and antiforgery cookies. The "__Host-" cookie-name prefix
// requires Secure, so the plain name is used whenever Secure is not enforced.
var requireHttpsCookies = builder.Configuration.GetValue<bool?>("Cookies:RequireHttps")
    ?? !builder.Environment.IsDevelopment();
var secureCookiePolicy = requireHttpsCookies
    ? CookieSecurePolicy.Always
    : CookieSecurePolicy.SameAsRequest;
var antiforgeryCookieName = requireHttpsCookies
    ? "__Host-MyBudgetAntiforgery"
    : ".AspNetCore.Antiforgery.MyBudget";

// SameSite=Lax (not Strict): following a link or launching the installed app is a cross-site top-level
// navigation, on which a Strict cookie is withheld. Lax still withholds it on cross-site POSTs/fetches,
// and every mutation is antiforgery-validated.
builder.Services.ConfigureApplicationCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = secureCookiePolicy;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    // SPA-friendly: an unauthenticated/forbidden call under /api gets a status code, not a 302 to the
    // login page (which a fetch() can't act on). Other routes keep the normal redirect.
    o.Events.OnRedirectToLogin = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        else
            ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
    o.Events.OnRedirectToAccessDenied = ctx =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        else
            ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    };
});
builder.Services.ConfigureExternalCookie(o =>
{
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = secureCookiePolicy;
    o.Cookie.SameSite = SameSiteMode.Lax;
});

builder.Services.AddAntiforgery(o =>
{
    o.Cookie.Name = antiforgeryCookieName;
    o.Cookie.HttpOnly = true;
    o.Cookie.SecurePolicy = secureCookiePolicy;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.HeaderName = "X-CSRF-TOKEN";
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

// Ensure the directory backing the SQLite file exists before EF tries to open it.
var sqliteDataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource;
if (!string.IsNullOrEmpty(sqliteDataSource))
{
    var dbDirectory = Path.GetDirectoryName(Path.Combine(builder.Environment.ContentRootPath, sqliteDataSource));
    if (!string.IsNullOrEmpty(dbDirectory))
        Directory.CreateDirectory(dbDirectory);
}

// Data Protection keys live outside the SQLite file, in App_Data/keys.
var dataProtection = builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys")))
    // Do not change this name, or DataProtectionFieldProtector.Purpose: either one permanently locks existing vault entries.
    .SetApplicationName("MyBudget");
// DPAPI is Windows-only; elsewhere protect App_Data/keys with filesystem permissions instead.
if (OperatingSystem.IsWindows())
    dataProtection.ProtectKeysWithDpapi();

// Injectable clock so month-boundary logic is deterministic under test.
builder.Services.AddSingleton(TimeProvider.System);
// Caches each user's last-synced time zone (TimeZoneSyncFilter).
builder.Services.AddMemoryCache();
// One protector for the whole app; EF value converters capture it, so it must not vary by instance.
builder.Services.AddSingleton<MyBudget.Security.IFieldProtector, MyBudget.Security.DataProtectionFieldProtector>();
builder.Services.AddScoped<MyBudget.Features.Vault.Services.UtilityAccountService>();
builder.Services.AddScoped<MyBudget.Features.Versioning.MoneyWhatsNewService>();
builder.Services.AddScoped<MyBudget.Features.BugReports.Services.BugReportService>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.IJointBudgetResolver, MyBudget.Features.Sharing.Services.JointBudgetResolver>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.IUserLookup, MyBudget.Features.Sharing.Services.IdentityUserLookup>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.IJointBudgetService, MyBudget.Features.Sharing.Services.JointBudgetService>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.AccountDeletionService>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.ISharingService, MyBudget.Features.Sharing.Services.SharingService>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.IBudgetNotificationWriter, MyBudget.Features.Sharing.Services.BudgetNotificationWriter>();
builder.Services.AddScoped<MyBudget.Features.Sharing.Services.BudgetNotificationService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.CategoryService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.TransactionService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.BudgetingService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.SpendingAnalysisService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.CarryOverPlanService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.BudgetMonthService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.BudgetLockService>();
builder.Services.AddScoped<MyBudget.Features.Budgeting.Services.RecurringTransactionService>();
builder.Services.AddScoped<MyBudget.Features.Savings.Services.SavingsService>();
builder.Services.AddScoped<MyBudget.Features.Savings.Services.ITransferService, MyBudget.Features.Savings.Services.TransferService>();
builder.Services.AddScoped<MyBudget.Features.Debts.Services.DebtService>();
builder.Services.AddHostedService<MyBudget.Features.Budgeting.Services.RecurringTransactionGenerator>();


// API JSON: camelCase (the default for web) with enums as their names.
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false)));

builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();

// Factory-based registration: services create a short-lived context per operation.
builder.Services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
// Identity expects a scoped AppDbContext; resolve it from the factory so there is a single configuration.
builder.Services.AddScoped<AppDbContext>(sp =>
    sp.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());

// Mail is optional. With an SMTP host configured, accounts must confirm their email before signing in;
// without one, nothing could deliver the link, so confirmation is not required.
var smtpConfigured = !string.IsNullOrWhiteSpace(builder.Configuration[$"{EmailOptions.SectionName}:Host"]);
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.SectionName));
if (smtpConfigured)
{
    builder.Services.AddSingleton<SmtpEmailSender>();
    builder.Services.AddSingleton<IEmailSender<AppUser>>(sp => sp.GetRequiredService<SmtpEmailSender>());
    builder.Services.AddSingleton<MyBudget.Features.Sharing.Services.IAppEmailSender>(sp => sp.GetRequiredService<SmtpEmailSender>());
}
else
{
    builder.Services.AddSingleton<IEmailSender<AppUser>, IdentityNoOpEmailSender>();
    builder.Services.AddSingleton<MyBudget.Features.Sharing.Services.IAppEmailSender, UnconfiguredAppEmailSender>();
}

builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = smtpConfigured;
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;

        options.Password.RequiredLength = 10;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredUniqueChars = 4;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

// Server-rendered Identity pages (static SSR; the budgeting UI is the separate SPA).
builder.Services.AddRazorComponents();
builder.Services.AddScoped<IdentityRedirectManager>();

var app = builder.Build();

// Fail fast on a malformed changelog.json instead of on the first request.
_ = MyBudget.Features.Versioning.AppChangelog.Releases;

// Apply pending migrations at startup (the SQLite directory was created above).
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
    app.UseExceptionHandler();

app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        var cache = MyBudget.MoneyApp.MoneyAppEndpoints.AssetCacheControl(ctx.Context.Request.Path);
        if (cache is not null)
            ctx.Context.Response.Headers.CacheControl = cache;
    },
});
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapApi();
MyBudget.MoneyApp.MoneyAppEndpoints.MapMoneyApp(app);
app.MapRazorComponents<App>();
app.MapAdditionalIdentityEndpoints();

app.Run();

// Exposed so integration tests can host the app with WebApplicationFactory<Program>.
public partial class Program;
