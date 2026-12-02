using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Tests.Infrastructure;
using MyBudget.Features.Vault.Dtos;
using MyBudget.Features.Vault.Services;

namespace MyBudget.Tests.Vault;

public class UtilityAccountServiceTests(SqliteInMemoryFixture fx) : IClassFixture<SqliteInMemoryFixture>
{
    [Fact]
    public async Task Add_stamps_encryption_metadata_and_timestamps()
    {
        const string user = "vault-add";
        var created = new DateTimeOffset(2026, 5, 31, 8, 0, 0, TimeSpan.Zero);

        int id;
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User(user));
            await ctx.SaveChangesAsync();
        }

        await using (var ctx = fx.NewContext())
        {
            var svc = new UtilityAccountService(fx, fx.Protector, new FixedTimeProvider(created));
            var entity = await svc.AddAsync(user, new UtilityAccountInput(
                Provider: "Power Co", Label: "Home", AccountNumber: "HQ-3001-554-221"));
            id = entity.Id;

            entity.EncKeyId.Should().Be(fx.Protector.KeyId);
            entity.EncSchemeVersion.Should().Be(1);
            entity.CreatedAt.Should().Be(created);
            entity.UpdatedAt.Should().Be(created);
        }

        // Round-trips back decrypted through the service.
        await using (var ctx = fx.NewContext())
        {
            var fetched = await new UtilityAccountService(fx, fx.Protector, TimeProvider.System)
                .GetAsync(user, id);
            fetched!.AccountNumber.Should().Be("HQ-3001-554-221");
        }
    }

    [Fact]
    public async Task Update_advances_UpdatedAt_but_not_CreatedAt()
    {
        const string user = "vault-update";
        var t0 = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
        var t1 = new DateTimeOffset(2026, 5, 15, 0, 0, 0, TimeSpan.Zero);

        int id;
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.Add(TestData.User(user));
            await ctx.SaveChangesAsync();
            var svc = new UtilityAccountService(fx, fx.Protector, new FixedTimeProvider(t0));
            id = (await svc.AddAsync(user, new UtilityAccountInput("Net Co", "Internet", "VL-1"))).Id;
        }

        await using (var ctx = fx.NewContext())
        {
            var svc = new UtilityAccountService(fx, fx.Protector, new FixedTimeProvider(t1));
            var ok = await svc.UpdateAsync(user, id, new UtilityAccountInput("Net Co", "Internet", "VL-2"));
            ok.Should().BeTrue();
        }

        await using (var ctx = fx.NewContext())
        {
            var entity = await ctx.UtilityAccounts.SingleAsync(a => a.Id == id);
            entity.CreatedAt.Should().Be(t0);
            entity.UpdatedAt.Should().Be(t1);
            entity.AccountNumber.Should().Be("VL-2");
        }
    }

    [Fact]
    public async Task GetAll_is_scoped_to_the_owner()
    {
        await using (var ctx = fx.NewContext())
        {
            ctx.Users.AddRange(TestData.User("vault-owner"), TestData.User("vault-other"));
            await ctx.SaveChangesAsync();
            var clock = new FixedTimeProvider(DateTimeOffset.UnixEpoch);
            await new UtilityAccountService(fx, fx.Protector, clock).AddAsync("vault-owner", new("Hydro", "A", "1"));
            await new UtilityAccountService(fx, fx.Protector, clock).AddAsync("vault-other", new("Hydro", "B", "2"));
        }

        await using (var ctx = fx.NewContext())
        {
            var rows = await new UtilityAccountService(fx, fx.Protector, TimeProvider.System).GetAllAsync("vault-owner");
            rows.Should().OnlyContain(a => a.UserId == "vault-owner");
        }
    }

    [Theory]
    [InlineData("HQ-3001-554-221", "•••• -221")]
    [InlineData("12", "•••• 12")]
    [InlineData("", "")]
    public void Mask_reveals_only_last_four_characters(string input, string expected)
    {
        UtilityAccountService.Mask(input).Should().Be(expected);
    }
}
