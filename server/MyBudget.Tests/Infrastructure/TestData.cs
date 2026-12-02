using MyBudget.Data;

namespace MyBudget.Tests.Infrastructure;

public static class TestData
{
    public static AppUser User(string id) =>
        new() { Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant() };
}
