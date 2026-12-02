namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>One upcoming bill. Serialises (camelCase) to the frontend's <c>UpcomingBill</c>: name, category, date (yyyy-MM-dd), amountMinor.</summary>
public sealed record UpcomingBillDto(string Name, string Category, DateOnly Date, long AmountMinor);
