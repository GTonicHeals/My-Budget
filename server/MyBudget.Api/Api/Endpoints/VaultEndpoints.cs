using System.Security.Claims;
using MyBudget.Features.Vault.Domain;
using MyBudget.Features.Vault.Dtos;
using MyBudget.Features.Vault.Services;
using MyBudget.Security;

namespace MyBudget.Api;

public static partial class ApiEndpoints
{
    // The vault is always personal: never routed through a joint ledger or shared with family.
    private static void MapVault(RouteGroupBuilder api)
    {
        var vault = api.MapGroup("/vault");

        vault.MapGet("", async (ClaimsPrincipal user, UtilityAccountService svc, CancellationToken ct) =>
            Results.Ok((await svc.GetAllAsync(UserId(user), ct)).Select(ToResponse).ToList()));

        vault.MapPost("", async (SaveVaultEntryRequest req, ClaimsPrincipal user, UtilityAccountService svc, CancellationToken ct) =>
        {
            if (!TryVaultInput(req, out var input))
                return BadInput("Provider, label, and account number are required.");
            await svc.AddAsync(UserId(user), input, ct);
            return Results.NoContent();
        }).AddEndpointFilter<AntiforgeryFilter>();

        vault.MapPut("/{id:int}", async (int id, SaveVaultEntryRequest req, ClaimsPrincipal user, UtilityAccountService svc, CancellationToken ct) =>
        {
            if (!TryVaultInput(req, out var input))
                return BadInput("Provider, label, and account number are required.");
            return await svc.UpdateAsync(UserId(user), id, input, ct) ? Results.NoContent() : Results.NotFound();
        }).AddEndpointFilter<AntiforgeryFilter>();

        vault.MapDelete("/{id:int}", async (int id, ClaimsPrincipal user, UtilityAccountService svc, CancellationToken ct) =>
            await svc.DeleteAsync(UserId(user), id, ct) ? Results.NoContent() : Results.NotFound())
            .AddEndpointFilter<AntiforgeryFilter>();
    }

    private static bool TryVaultInput(SaveVaultEntryRequest req, out UtilityAccountInput input)
    {
        var provider = req.Provider?.Trim();
        var label = req.Label?.Trim();
        var account = req.AccountNumber?.Trim();
        input = null!;
        if (string.IsNullOrEmpty(provider) || string.IsNullOrEmpty(label) || string.IsNullOrEmpty(account))
            return false;
        input = new UtilityAccountInput(provider, label, account,
            string.IsNullOrWhiteSpace(req.ContractNumber) ? null : req.ContractNumber.Trim(),
            string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim());
        return true;
    }

    // An entry whose ciphertext can't be decrypted (lost key) comes back locked with blank secrets, never a 500.
    private static VaultEntryResponse ToResponse(UtilityAccount a)
    {
        var locked = a.AccountNumber == IFieldProtector.Unreadable
            || a.ContractNumber == IFieldProtector.Unreadable
            || a.Notes == IFieldProtector.Unreadable;
        return locked
            ? new VaultEntryResponse(a.Id, a.Provider, a.Label, "", null, null, a.UpdatedAt, true)
            : new VaultEntryResponse(a.Id, a.Provider, a.Label, a.AccountNumber, a.ContractNumber, a.Notes, a.UpdatedAt, false);
    }
}
