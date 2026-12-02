namespace MyBudget.Tests.Infrastructure;

/// <summary>
/// Every test class that boots the real host (via <see cref="ApiTestHost"/>) joins this collection so
/// hosts run one at a time and never alongside other collections.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ApiHostCollection
{
    public const string Name = "ApiHost";
}
