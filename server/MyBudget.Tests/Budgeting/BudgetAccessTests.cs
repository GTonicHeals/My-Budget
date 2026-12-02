using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using MyBudget.Features.Budgeting;

namespace MyBudget.Tests.Budgeting;

public class BudgetAccessTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("u1")]
    public void Own_budget_when_owner_is_absent_or_the_caller(string? ownerId) =>
        Assert.True(BudgetAccess.IsOwnBudget("u1", ownerId));

    [Fact]
    public void Another_users_budget_is_not_own() =>
        Assert.False(BudgetAccess.IsOwnBudget("u1", "u2"));

    [Fact]
    public async Task Forbidden_is_a_403_problem_details()
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider() };
        http.Response.Body = new MemoryStream();
        await BudgetAccess.Forbidden().ExecuteAsync(http);

        Assert.Equal(403, http.Response.StatusCode);
        http.Response.Body.Position = 0;
        var body = await System.Text.Json.JsonDocument.ParseAsync(http.Response.Body);
        Assert.Equal("Forbidden", body.RootElement.GetProperty("title").GetString());
        Assert.Equal("You don't have access to that budget.", body.RootElement.GetProperty("detail").GetString());
    }
}
