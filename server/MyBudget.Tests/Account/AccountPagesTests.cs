using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyBudget.Data;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Account;

/// <summary>Hosts the app with the real Identity cookie (no <see cref="TestAuthHandler"/>) over a fresh schema.</summary>
public sealed class AccountHostFixture : IDisposable
{
    public ApiTestHost Host { get; } = new(useTestAuth: false, createSchema: true);

    public void Dispose() => Host.Dispose();
}

[Collection(ApiHostCollection.Name)]
public sealed class AccountPagesTests(AccountHostFixture fixture) : IClassFixture<AccountHostFixture>
{
    private const string Password = "Str0ng!Passw0rd";

    [Fact]
    public async Task Login_page_renders()
    {
        var client = await fixture.Host.CreateClientAsync(null);

        var res = await client.GetAsync("/Account/Login");

        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadAsStringAsync()).Should().Contain("<form");
    }

    [Theory]
    [InlineData("/Account/Register")]
    [InlineData("/Account/ForgotPassword")]
    [InlineData("/Account/ForgotPasswordConfirmation")]
    [InlineData("/Account/ResetPassword?code=abc")]
    [InlineData("/Account/ResetPasswordConfirmation")]
    [InlineData("/Account/ResendEmailConfirmation")]
    [InlineData("/Account/Lockout")]
    [InlineData("/Account/AccessDenied")]
    [InlineData("/Account/InvalidUser")]
    [InlineData("/Account/InvalidPasswordReset")]
    [InlineData("/Error")]
    public async Task Anonymous_account_pages_render_without_error(string path)
    {
        var client = await fixture.Host.CreateClientAsync(null);

        var res = await client.GetAsync(path);

        res.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Register_then_login_reaches_money()
    {
        var email = $"{Guid.NewGuid():N}@example.test";

        var register = await PostFormAsync(await fixture.Host.CreateClientAsync(null), "/Account/Register",
            "register", RegisterFields(email));
        // No SMTP configured, so registering signs the user straight in (no confirmation step).
        register.StatusCode.Should().Be(HttpStatusCode.Redirect);
        LocationPath(register).Should().Be("/money/");

        // A fresh client has no cookie, so this proves the login form itself works.
        var login = await PostFormAsync(await fixture.Host.CreateClientAsync(null), "/Account/Login",
            "login", new() { ["Input.Email"] = email, ["Input.Password"] = Password });

        login.StatusCode.Should().Be(HttpStatusCode.Redirect);
        LocationPath(login).Should().Be("/money/");
        login.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith(".AspNetCore.Identity.Application="));
    }

    [Theory]
    [InlineData("//evil.com")]
    [InlineData("https://evil.com")]
    [InlineData("/\\evil.com")]
    [InlineData("\\evil.com")]
    [InlineData("http:evil.com")]
    public async Task Login_ignores_off_site_return_url(string returnUrl)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        await PostFormAsync(await fixture.Host.CreateClientAsync(null), "/Account/Register", "register", RegisterFields(email));

        var login = await PostFormAsync(await fixture.Host.CreateClientAsync(null),
            "/Account/Login?ReturnUrl=" + Uri.EscapeDataString(returnUrl),
            "login", new() { ["Input.Email"] = email, ["Input.Password"] = Password });

        login.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = login.Headers.Location!;
        var path = location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
        // The framework may absolutise the Location; if so it must still point at this host (the test server).
        if (location.IsAbsoluteUri)
            location.Host.Should().Be("localhost", "a sign-in redirect must stay on this site");
        path.Should().StartWith("/").And.NotStartWith("//").And.NotStartWith("/\\");
        path.Should().Be("/money/");
    }

    [Fact]
    public async Task Login_honours_local_return_url()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        await PostFormAsync(await fixture.Host.CreateClientAsync(null), "/Account/Register", "register", RegisterFields(email));

        var login = await PostFormAsync(await fixture.Host.CreateClientAsync(null),
            "/Account/Login?ReturnUrl=" + Uri.EscapeDataString("/money/budget"),
            "login", new() { ["Input.Email"] = email, ["Input.Password"] = Password });

        LocationPath(login).Should().Be("/money/budget");
    }

    [Fact]
    public async Task Wrong_password_is_refused()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        await PostFormAsync(await fixture.Host.CreateClientAsync(null), "/Account/Register", "register", RegisterFields(email));

        var login = await PostFormAsync(await fixture.Host.CreateClientAsync(null), "/Account/Login",
            "login", new() { ["Input.Email"] = email, ["Input.Password"] = "Wr0ng!Passw0rd" });

        login.StatusCode.Should().Be(HttpStatusCode.OK);
        (await login.Content.ReadAsStringAsync()).Should().Contain("Invalid login attempt");
    }

    [Theory]
    [InlineData("/Account/Manage/Passkeys")]
    [InlineData("/Account/ExternalLogin")]
    public async Task Passkey_and_external_login_pages_are_gone(string path)
    {
        var client = await fixture.Host.CreateClientAsync(null);

        var res = await client.GetAsync(path);

        res.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Manage_pages_require_sign_in()
    {
        var client = await fixture.Host.CreateClientAsync(null);

        var res = await client.GetAsync("/Account/Manage");

        res.StatusCode.Should().Be(HttpStatusCode.Redirect);
        res.Headers.Location!.ToString().Should().Contain("/Account/Login");
    }

    [Fact]
    public async Task Registration_requires_confirmed_email_when_smtp_configured()
    {
        var sender = new RecordingEmailSender();
        using var host = new ApiTestHost(
            useTestAuth: false,
            settings: new Dictionary<string, string?> { ["Email:Smtp:Host"] = "smtp.example.test" },
            configureServices: s =>
            {
                s.RemoveAll<IEmailSender<AppUser>>();
                s.AddSingleton<IEmailSender<AppUser>>(sender);
            },
            createSchema: true);
        var email = $"{Guid.NewGuid():N}@example.test";

        var register = await PostFormAsync(await host.CreateClientAsync(null), "/Account/Register",
            "register", RegisterFields(email));
        register.StatusCode.Should().Be(HttpStatusCode.Redirect);
        LocationPath(register).Should().Be("/Account/RegisterConfirmation");
        register.Headers.Contains("Set-Cookie").Should().BeFalse("an unconfirmed account is not signed in");

        var beforeConfirm = await PostFormAsync(await host.CreateClientAsync(null), "/Account/Login",
            "login", new() { ["Input.Email"] = email, ["Input.Password"] = Password });
        beforeConfirm.StatusCode.Should().Be(HttpStatusCode.OK);
        (await beforeConfirm.Content.ReadAsStringAsync()).Should().Contain("Invalid login attempt");

        sender.ConfirmationLinks.Should().ContainSingle();
        var confirm = await (await host.CreateClientAsync(null)).GetAsync(WebUtility.HtmlDecode(sender.ConfirmationLinks[0]));
        confirm.StatusCode.Should().Be(HttpStatusCode.OK);

        var afterConfirm = await PostFormAsync(await host.CreateClientAsync(null), "/Account/Login",
            "login", new() { ["Input.Email"] = email, ["Input.Password"] = Password });
        afterConfirm.StatusCode.Should().Be(HttpStatusCode.Redirect);
        LocationPath(afterConfirm).Should().Be("/money/");
    }

    [Fact]
    public async Task Logout_with_the_antiforgery_token_redirects_and_clears_the_auth_cookie()
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var client = await fixture.Host.CreateClientAsync(null);
        var register = await PostFormAsync(client, "/Account/Register", "register", RegisterFields(email));
        register.Headers.GetValues("Set-Cookie").Should().Contain(c => c.StartsWith(".AspNetCore.Identity.Application="));
        // Same call the shell makes: fetch the token, then post it as a form field with returnUrl "/".
        var token = (await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/antiforgery/token"))
            .GetProperty("token").GetString()!;

        var res = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["returnUrl"] = "/",
        }));

        res.StatusCode.Should().Be(HttpStatusCode.Redirect);
        LocationPath(res).Should().Be("/");
        res.Headers.GetValues("Set-Cookie").Should().Contain(c =>
            c.StartsWith(".AspNetCore.Identity.Application=;") && c.Contains("expires=Thu, 01 Jan 1970"));
        (await client.GetAsync("/api/categories")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static Dictionary<string, string> RegisterFields(string email) => new()
    {
        ["Input.Email"] = email,
        ["Input.Password"] = Password,
        ["Input.ConfirmPassword"] = Password,
    };

    private static string LocationPath(HttpResponseMessage res) =>
        res.Headers.Location!.IsAbsoluteUri ? res.Headers.Location.AbsolutePath : res.Headers.Location.OriginalString;

    /// <summary>GETs the page, copies its hidden fields (antiforgery token, form handler) and POSTs the form.</summary>
    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, string formName, Dictionary<string, string> fields)
    {
        var html = await client.GetStringAsync(path);
        // Hidden inputs of the form being posted (token + _handler); several forms may exist on one page.
        var form = Regex.Matches(html, "<form[^>]*>.*?</form>", RegexOptions.Singleline)
            .Select(m => m.Value)
            .First(f => Regex.IsMatch(f, $"name=\"_handler\"[^>]*value=\"{formName}\"|value=\"{formName}\"[^>]*name=\"_handler\""));
        var body = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(form, "<input[^>]*type=\"hidden\"[^>]*>"))
        {
            var name = Regex.Match(m.Value, "name=\"([^\"]*)\"").Groups[1].Value;
            var value = Regex.Match(m.Value, "value=\"([^\"]*)\"").Groups[1].Value;
            body[name] = WebUtility.HtmlDecode(value);
        }
        foreach (var (k, v) in fields)
            body[k] = v;

        return await client.PostAsync(path, new FormUrlEncodedContent(body));
    }

    private sealed class RecordingEmailSender : IEmailSender<AppUser>
    {
        public List<string> ConfirmationLinks { get; } = [];

        public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink)
        {
            ConfirmationLinks.Add(confirmationLink);
            return Task.CompletedTask;
        }

        public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink) => Task.CompletedTask;

        public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode) => Task.CompletedTask;
    }
}
