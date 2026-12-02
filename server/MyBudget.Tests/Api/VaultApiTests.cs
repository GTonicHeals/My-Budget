using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using MyBudget.Features.Vault.Domain;
using MyBudget.Security;
using MyBudget.Tests.Infrastructure;

namespace MyBudget.Tests.Api;

/// <summary>/api/vault: owner-only CRUD over encrypted account numbers.</summary>
[Collection(ApiHostCollection.Name)]
public sealed class VaultApiTests : IDisposable
{
    private readonly ApiTestHost H = new(createSchema: true);

    public void Dispose() => H.Dispose();

    private const string Secret = "ACCT-9876-5432";

    private static object Body(string account = Secret, string provider = "Power Co", string label = "Home",
        string? contract = "C-1", string? notes = "meter in garage") =>
        new { provider, label, accountNumber = account, contractNumber = contract, notes };

    private async Task<HttpClient> ClientAsync(string id)
    {
        await H.SeedAsync(db => { db.Users.Add(TestData.User(id)); return Task.CompletedTask; });
        return await H.ClientForAsync(id);
    }

    [Fact]
    public async Task Ciphertext_at_rest()
    {
        var c = await ClientAsync("v1");
        (await c.PostAsJsonAsync("/api/vault", Body())).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var raw = await H.QueryAsync(db => db.Database
            .SqlQuery<string>($"SELECT AccountNumber AS Value FROM UtilityAccounts").SingleAsync());
        raw.Should().NotBe(Secret).And.NotContain(Secret);
        var rawNotes = await H.QueryAsync(db => db.Database
            .SqlQuery<string>($"SELECT Notes AS Value FROM UtilityAccounts").SingleAsync());
        rawNotes.Should().NotContain("garage");

        var list = await c.GetFromJsonAsync<JsonElement>("/api/vault");
        var e = list[0];
        e.GetProperty("accountNumber").GetString().Should().Be(Secret);
        e.GetProperty("contractNumber").GetString().Should().Be("C-1");
        e.GetProperty("notes").GetString().Should().Be("meter in garage");
        e.GetProperty("locked").GetBoolean().Should().BeFalse();
        e.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(
            ["id", "provider", "label", "accountNumber", "contractNumber", "notes", "updatedAt", "locked"]);
    }

    [Fact]
    public async Task Lost_key_returns_locked_entry_not_500()
    {
        var c = await ClientAsync("v2");
        await c.PostAsJsonAsync("/api/vault", Body(label: "Locked"));
        await c.PostAsJsonAsync("/api/vault", Body(label: "Fine", account: "OK-1"));

        // Re-encrypt one row's fields under a key ring that this host has never seen: the key is "lost".
        var foreign = new EphemeralDataProtectionProvider().CreateProtector(DataProtectionFieldProtector.Purpose);
        var lostCipher = foreign.Protect(Secret);
        await H.QueryAsync(db => db.Database.ExecuteSqlAsync(
            $"UPDATE UtilityAccounts SET AccountNumber = {lostCipher} WHERE Label = 'Locked'"));

        var res = await c.GetAsync("/api/vault");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = (await res.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().ToList();
        var locked = list.Single(e => e.GetProperty("label").GetString() == "Locked");
        locked.GetProperty("locked").GetBoolean().Should().BeTrue();
        locked.GetProperty("accountNumber").GetString().Should().BeEmpty();
        locked.GetProperty("contractNumber").ValueKind.Should().Be(JsonValueKind.Null);
        locked.GetProperty("notes").ValueKind.Should().Be(JsonValueKind.Null);
        JsonSerializer.Serialize(locked).Should().NotContain(IFieldProtector.Unreadable.Trim());
        var fine = list.Single(e => e.GetProperty("label").GetString() == "Fine");
        fine.GetProperty("locked").GetBoolean().Should().BeFalse();
        fine.GetProperty("accountNumber").GetString().Should().Be("OK-1");

        // A locked entry can be re-saved with fresh values, which unlocks it.
        var id = locked.GetProperty("id").GetInt32();
        (await c.PutAsJsonAsync($"/api/vault/{id}", Body(label: "Locked", account: "NEW-1"))).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        var after = (await c.GetFromJsonAsync<JsonElement>("/api/vault")).EnumerateArray()
            .Single(e => e.GetProperty("id").GetInt32() == id);
        after.GetProperty("locked").GetBoolean().Should().BeFalse();
        after.GetProperty("accountNumber").GetString().Should().Be("NEW-1");
    }

    [Fact]
    public async Task Foreign_vault_id_put_and_delete_are_404_and_unchanged()
    {
        var owner = await ClientAsync("owner");
        var other = await ClientAsync("other");
        await owner.PostAsJsonAsync("/api/vault", Body());
        var id = (await owner.GetFromJsonAsync<JsonElement>("/api/vault"))[0].GetProperty("id").GetInt32();

        (await other.PutAsJsonAsync($"/api/vault/{id}", Body(account: "HACKED"))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.DeleteAsync($"/api/vault/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.GetFromJsonAsync<JsonElement>("/api/vault")).GetArrayLength().Should().Be(0);

        var row = (await owner.GetFromJsonAsync<JsonElement>("/api/vault"))[0];
        row.GetProperty("accountNumber").GetString().Should().Be(Secret);
    }

    [Theory]
    [InlineData("", "Home", "A-1")]
    [InlineData("Power Co", "  ", "A-1")]
    [InlineData("Power Co", "Home", "")]
    public async Task Missing_required_fields_is_400(string provider, string label, string account)
    {
        var c = await ClientAsync("v4");
        var post = await c.PostAsJsonAsync("/api/vault", Body(account, provider, label));
        post.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await post.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()
            .Should().Be("Provider, label, and account number are required.");

        await c.PostAsJsonAsync("/api/vault", Body());
        var id = (await c.GetFromJsonAsync<JsonElement>("/api/vault"))[0].GetProperty("id").GetInt32();
        (await c.PutAsJsonAsync($"/api/vault/{id}", Body(account, provider, label))).StatusCode
            .Should().Be(HttpStatusCode.BadRequest);
        (await c.GetFromJsonAsync<JsonElement>("/api/vault")).GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Vault_requires_auth_and_antiforgery()
    {
        using var anon = await H.CreateClientAsync(null);
        (await anon.GetAsync("/api/vault")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anon.PostAsJsonAsync("/api/vault", Body())).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await H.SeedAsync(db => { db.Users.Add(TestData.User("v5")); return Task.CompletedTask; });
        var noToken = H.RawClientFor("v5");
        (await noToken.PostAsJsonAsync("/api/vault", Body())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await noToken.PutAsJsonAsync("/api/vault/1", Body())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await noToken.DeleteAsync("/api/vault/1")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await H.QueryAsync(db => db.UtilityAccounts.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Update_and_delete_round_trip()
    {
        var c = await ClientAsync("v6");
        await c.PostAsJsonAsync("/api/vault", Body());
        var id = (await c.GetFromJsonAsync<JsonElement>("/api/vault"))[0].GetProperty("id").GetInt32();

        (await c.PutAsJsonAsync($"/api/vault/{id}", Body(account: "NEW-2", contract: null, notes: null))).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        var e = (await c.GetFromJsonAsync<JsonElement>("/api/vault"))[0];
        e.GetProperty("accountNumber").GetString().Should().Be("NEW-2");
        e.GetProperty("contractNumber").ValueKind.Should().Be(JsonValueKind.Null);

        (await c.DeleteAsync($"/api/vault/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await c.GetFromJsonAsync<JsonElement>("/api/vault")).GetArrayLength().Should().Be(0);
    }
}
