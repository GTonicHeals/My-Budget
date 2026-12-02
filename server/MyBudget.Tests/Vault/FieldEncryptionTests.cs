using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Vault.Domain;

namespace MyBudget.Tests.Vault;

public class FieldEncryptionTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    [Fact]
    public async Task AccountNumber_is_ciphertext_at_rest_and_plaintext_when_read()
    {
        const string secret = "HQ-3001-554-221";

        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User("u1"));
            ctx.UtilityAccounts.Add(new UtilityAccount
            {
                UserId = "u1",
                Provider = "Power Co",
                Label = "Home",
                AccountNumber = secret,
                EncKeyId = fx.Protector.KeyId
            });
            await ctx.SaveChangesAsync();
        }

        // Raw read, bypassing the value converter, must NOT contain the plaintext.
        await using (var ctx = fx.NewContext())
        {
            var raw = await ctx.Database
                .SqlQuery<string>($"SELECT AccountNumber AS Value FROM UtilityAccounts LIMIT 1")
                .SingleAsync();

            raw.Should().NotContain(secret);
            raw.Should().StartWith("enc:");
        }

        // Materialized entity is transparently decrypted.
        await using (var ctx = fx.NewContext())
        {
            var account = await ctx.UtilityAccounts.SingleAsync();
            account.AccountNumber.Should().Be(secret);
        }
    }

    [Fact]
    public async Task Null_optional_encrypted_fields_round_trip_as_null()
    {
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User("u2"));
            ctx.UtilityAccounts.Add(new UtilityAccount
            {
                UserId = "u2",
                Provider = "Net Co",
                Label = "Internet",
                AccountNumber = "VL-001",
                ContractNumber = null,
                Notes = null,
                EncKeyId = fx.Protector.KeyId
            });
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = fx.NewContext())
        {
            var account = await ctx.UtilityAccounts.SingleAsync(a => a.UserId == "u2");
            account.ContractNumber.Should().BeNull();
            account.Notes.Should().BeNull();
        }
    }
}

public class DataProtectionNamesTests
{
    [Fact]
    public void Purpose_is_pinned_because_changing_it_locks_existing_vault_entries()
        => MyBudget.Security.DataProtectionFieldProtector.Purpose.Should().Be("MyBudget.Vault.Fields.v1");
}
