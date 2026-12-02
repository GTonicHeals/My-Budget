using Microsoft.AspNetCore.Antiforgery;

namespace MyBudget.Api;

/// <summary>
/// Validates the antiforgery token on a mutating API endpoint. The SPA fetches a token from
/// <c>GET /api/antiforgery/token</c> and echoes it in the <c>X-CSRF-TOKEN</c> header on every
/// POST/PUT/DELETE; this filter rejects any mutation whose token is missing or invalid.
/// Defence-in-depth alongside the <c>SameSite=Lax</c> application cookie.
/// </summary>
internal sealed class AntiforgeryFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.Problem(
                "Invalid or missing antiforgery token.", statusCode: StatusCodes.Status400BadRequest);
        }

        return await next(context);
    }
}
