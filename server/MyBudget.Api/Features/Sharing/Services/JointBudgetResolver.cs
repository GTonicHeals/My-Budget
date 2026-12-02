using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Sharing.Domain;

namespace MyBudget.Features.Sharing.Services;

public interface IJointBudgetResolver
{
    /// <summary>The ledger user when <paramref name="userId"/> is the Active partner of a joint budget, else <paramref name="userId"/>.</summary>
    Task<string> GetLedgerUserIdAsync(string userId, CancellationToken ct = default);

    /// <summary>The Active joint budget the user is in, from either side; null otherwise.</summary>
    Task<JointBudget?> GetActiveAsync(string userId, CancellationToken ct = default);

    /// <summary>The Active joint budget only while it is in effect for <paramref name="userId"/>: always for the
    /// ledger user; for the partner only while <see cref="GetLedgerUserIdAsync"/> resolves to that ledger (an
    /// Editor/Owner share). Null otherwise. Use this, not <see cref="GetActiveAsync"/>, to decide joint-ness.</summary>
    Task<JointBudget?> GetEffectiveActiveAsync(string userId, CancellationToken ct = default);
}

/// <summary>Each call opens its own context; no per-request caching.</summary>
public sealed class JointBudgetResolver(IDbContextFactory<AppDbContext> dbFactory) : IJointBudgetResolver
{
    public async Task<string> GetLedgerUserIdAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await JointLedger.ResolveLedgerAsync(db, userId, ct);
    }

    public async Task<JointBudget?> GetActiveAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await JointLedger.FindActiveAsync(db, userId, ct);
    }

    public async Task<JointBudget?> GetEffectiveActiveAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var active = await JointLedger.FindActiveAsync(db, userId, ct);
        if (active is null || active.LedgerUserId == userId) return active;
        // Partner side: in effect only while the resolver would route them to this ledger (same share test).
        return await JointLedger.ResolveLedgerAsync(db, userId, ct) == active.LedgerUserId ? active : null;
    }
}
