using Microsoft.AspNetCore.Identity;
using MyBudget.Data;

namespace MyBudget.Features.Sharing.Services;

/// <summary>
/// Two-method facade over <see cref="UserManager{TUser}"/> so the sharing service can resolve users
/// without taking a hard dependency on Identity's heavyweight constructor; tests substitute a trivial
/// in-memory implementation.
/// </summary>
public interface IUserLookup
{
    Task<UserSummary?> FindByIdAsync(string userId, CancellationToken ct = default);
    Task<UserSummary?> FindByEmailAsync(string email, CancellationToken ct = default);
}

public sealed record UserSummary(string Id, string? Email, string? DisplayName = null);

internal sealed class IdentityUserLookup(UserManager<AppUser> userManager) : IUserLookup
{
    public async Task<UserSummary?> FindByIdAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        return user is null ? null : new UserSummary(user.Id, user.Email, user.DisplayName);
    }

    public async Task<UserSummary?> FindByEmailAsync(string email, CancellationToken ct = default)
    {
        var user = await userManager.FindByEmailAsync(email);
        return user is null ? null : new UserSummary(user.Id, user.Email, user.DisplayName);
    }
}
