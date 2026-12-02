namespace MyBudget.Tests.Infrastructure;

/// <summary>One <see cref="ApiTestHost"/> per test class (xUnit class fixture). Tests isolate by user id.</summary>
public sealed class ApiTestHostFixture : IDisposable
{
    public ApiTestHost Host { get; } = new();

    public void Dispose() => Host.Dispose();
}
