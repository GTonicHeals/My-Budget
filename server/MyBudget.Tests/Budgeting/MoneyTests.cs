using FluentAssertions;
using MyBudget.Common;

namespace MyBudget.Tests.Budgeting;

public class MoneyTests
{
    [Theory]
    [InlineData("12.34", 1234)]
    [InlineData("0.01", 1)]
    [InlineData("100", 10000)]
    [InlineData("-5.50", -550)]
    [InlineData("12.340", 1234)]
    public void TryToMinor_accepts_whole_cents(string dollars, long expected)
    {
        Money.TryToMinor(decimal.Parse(dollars, System.Globalization.CultureInfo.InvariantCulture), out var minor, out var error)
            .Should().BeTrue();
        minor.Should().Be(expected);
        error.Should().BeEmpty();
    }

    [Theory]
    [InlineData("12.345")]
    [InlineData("0.001")]
    [InlineData("-0.005")]
    public void TryToMinor_rejects_sub_cent_amounts(string dollars)
    {
        Money.TryToMinor(decimal.Parse(dollars, System.Globalization.CultureInfo.InvariantCulture), out _, out var error)
            .Should().BeFalse();
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("10000000000.01")]
    [InlineData("-10000000000.01")]
    [InlineData("79228162514264337593543950335")]
    public void TryToMinor_rejects_out_of_range_amounts(string dollars)
    {
        Money.TryToMinor(decimal.Parse(dollars, System.Globalization.CultureInfo.InvariantCulture), out _, out var error)
            .Should().BeFalse();
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void TryToMinor_accepts_the_maximum()
    {
        Money.TryToMinor(Money.MaxInputMajor, out var minor, out _).Should().BeTrue();
        minor.Should().Be(1_000_000_000_000);
    }
}
