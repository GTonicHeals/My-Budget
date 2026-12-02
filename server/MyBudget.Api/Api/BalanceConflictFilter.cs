using Microsoft.EntityFrameworkCore;

namespace MyBudget.Api;

/// <summary>Maps a lost balance race (<see cref="DbUpdateConcurrencyException"/>) to 409 ProblemDetails.</summary>
internal sealed class BalanceConflictFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Results.Problem(detail: "That balance just changed. Please try again.", statusCode: StatusCodes.Status409Conflict);
        }
    }
}
