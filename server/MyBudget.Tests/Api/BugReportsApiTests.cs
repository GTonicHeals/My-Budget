using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.BugReports.Domain;
using MyBudget.Features.Versioning;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>/api/bugreports: owner-only list, file and delete; server-stamped version and status.</summary>
[Collection(ApiHostCollection.Name)]
public sealed class BugReportsApiTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    private async Task<HttpClient> ClientAsync(string id)
    {
        await H.SeedAsync(db => { db.Users.Add(TestData.User(id)); return Task.CompletedTask; });
        return await H.ClientForAsync(id);
    }

    private static object Body(string title = "Chart will not open", string description = "Nothing happens.",
        string severity = "High", string? page = "/reports") =>
        new { title, description, severity, page };

    [Fact]
    public async Task List_shows_only_mine()
    {
        var a = await ClientAsync("b1");
        var b = await ClientAsync("b2");
        await a.PostAsJsonAsync("/api/bugreports", Body(title: "Older"));
        await a.PostAsJsonAsync("/api/bugreports", Body(title: "Newer"));
        await b.PostAsJsonAsync("/api/bugreports", Body(title: "Theirs"));

        var list = await a.GetFromJsonAsync<JsonElement>("/api/bugreports");
        list.EnumerateArray().Select(e => e.GetProperty("title").GetString()).Should().Equal("Newer", "Older");
        list[0].EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            ["id", "title", "description", "severity", "status", "page", "appVersion", "createdAt"]);
        list[0].GetProperty("severity").GetString().Should().Be("High");
        list[0].GetProperty("status").GetString().Should().Be("Open");
    }

    [Fact]
    public async Task Foreign_delete_is_404_and_unchanged()
    {
        var a = await ClientAsync("b3");
        var b = await ClientAsync("b4");
        var created = await (await b.PostAsJsonAsync("/api/bugreports", Body())).Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt32();

        (await a.DeleteAsync($"/api/bugreports/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await H.QueryAsync(db => db.BugReports.CountAsync(r => r.Id == id))).Should().Be(1);

        (await b.DeleteAsync($"/api/bugreports/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await H.QueryAsync(db => db.BugReports.CountAsync(r => r.Id == id))).Should().Be(0);
    }

    [Fact]
    public async Task Missing_title_is_400()
    {
        var c = await ClientAsync("b5");
        var res = await c.PostAsJsonAsync("/api/bugreports", Body(title: "  "));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Title and description are required.");

        (await c.PostAsJsonAsync("/api/bugreports", Body(description: "")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Over_length_is_400()
    {
        var c = await ClientAsync("b6");
        var res = await c.PostAsJsonAsync("/api/bugreports",
            Body(title: new string('a', BugReport.TitleMaxLength + 1)));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await H.QueryAsync(db => db.BugReports.CountAsync())).Should().Be(0);

        (await c.PostAsJsonAsync("/api/bugreports",
            Body(description: new string('b', BugReport.DescriptionMaxLength + 1))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await c.PostAsJsonAsync("/api/bugreports",
            Body(page: new string('p', BugReport.PageMaxLength + 1))))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task App_version_is_server_stamped()
    {
        var c = await ClientAsync("b7");
        var res = await c.PostAsJsonAsync("/api/bugreports", new
        {
            title = "T", description = "D", severity = "Low", page = "/", appVersion = "9.9.9-spoofed",
        });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("appVersion").GetString()
            .Should().Be(AppChangelog.CurrentVersion);
        (await H.QueryAsync(db => db.BugReports.SingleAsync())).AppVersion
            .Should().Be(AppChangelog.CurrentVersion);
    }

    [Fact]
    public async Task Status_is_Open_on_create_and_not_settable()
    {
        var c = await ClientAsync("b8");
        var res = await c.PostAsJsonAsync("/api/bugreports", new
        {
            title = "T", description = "D", severity = "Medium", page = (string?)null, status = "Fixed",
        });
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString().Should().Be("Open");
        (await H.QueryAsync(db => db.BugReports.SingleAsync())).Status.Should().Be(BugReportStatus.Open);
    }
}
