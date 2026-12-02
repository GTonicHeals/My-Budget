namespace MyBudget.Features.Sharing.Domain;

/// <summary>What a share, grant or invitation refers to. Serialized as a string.</summary>
public enum ResourceType
{
    SavingsAccount = 0,
    Budget = 1,
    Debt = 2,
}
