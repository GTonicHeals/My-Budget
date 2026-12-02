using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Vault.Domain;
using MyBudget.Features.Vault.Dtos;
using MyBudget.Security;

namespace MyBudget.Features.Vault.Services;

/// <summary>
/// Owner-scoped CRUD for the account-number vault. Encryption of the sensitive columns is handled by the
/// EF value converters; this service owns the encryption metadata and the audit timestamps, and exposes a
/// display-masking helper. A short-lived context is created per operation via the factory.
/// </summary>
public sealed class UtilityAccountService(
    IDbContextFactory<AppDbContext> dbFactory, IFieldProtector protector, TimeProvider clock)
{
    public async Task<List<UtilityAccount>> GetAllAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.UtilityAccounts
            .Where(a => a.UserId == userId)
            .OrderBy(a => a.Provider)
            .ThenBy(a => a.Label)
            .ToListAsync(ct);
    }

    public async Task<UtilityAccount?> GetAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.UtilityAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
    }

    public async Task<UtilityAccount> AddAsync(string userId, UtilityAccountInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var now = clock.GetUtcNow();
        var entity = new UtilityAccount
        {
            UserId = userId,
            Provider = input.Provider,
            Label = input.Label,
            AccountNumber = input.AccountNumber,
            ContractNumber = input.ContractNumber,
            Notes = input.Notes,
            EncKeyId = protector.KeyId,
            EncSchemeVersion = 1,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.UtilityAccounts.Add(entity);
        await db.SaveChangesAsync(ct);
        return entity;
    }

    public async Task<bool> UpdateAsync(string userId, int id, UtilityAccountInput input, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.UtilityAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
        if (entity is null)
            return false;

        entity.Provider = input.Provider;
        entity.Label = input.Label;
        entity.AccountNumber = input.AccountNumber;
        entity.ContractNumber = input.ContractNumber;
        entity.Notes = input.Notes;
        entity.EncKeyId = protector.KeyId;       // re-stamp in case the active key rotated
        entity.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAsync(string userId, int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entity = await db.UtilityAccounts.FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId, ct);
        if (entity is null)
            return false;

        db.UtilityAccounts.Remove(entity);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Masks a sensitive value for display, revealing only the last 4 characters.</summary>
    public static string Mask(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        var last = value.Length <= 4 ? value : value[^4..];
        return "•••• " + last;
    }
}
