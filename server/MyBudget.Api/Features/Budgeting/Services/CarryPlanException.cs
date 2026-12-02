namespace MyBudget.Features.Budgeting.Services
{
    /// <summary>Invalid Carry-over plan input; the message is safe to show to the user verbatim.</summary>
    public sealed class CarryPlanException(string message) : Exception(message);
}
