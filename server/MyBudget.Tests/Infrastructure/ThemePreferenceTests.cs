using FluentAssertions;
using MyBudget.Data;

namespace MyBudget.Tests.Infrastructure;

public class ThemePreferenceTests
{
    [Theory]
    [InlineData(ThemeChoice.PokeDaylight, false, "light")]
    [InlineData(ThemeChoice.PokeMidnight, true, "dark")]
    [InlineData(ThemeChoice.BudgetLight, false, "light")]
    [InlineData(ThemeChoice.BudgetDark, true, "dark")]
    public void Mode_is_derived_correctly(ThemeChoice choice, bool dark, string dataTheme)
    {
        choice.IsDark().Should().Be(dark);
        choice.DataTheme().Should().Be(dataTheme);
    }

    [Fact]
    public void ParseOrDefault_falls_back_to_the_default_for_unknown_values()
    {
        ThemeChoiceExtensions.ParseOrDefault(null).Should().Be(ThemeChoiceExtensions.Default);
        ThemeChoiceExtensions.ParseOrDefault("").Should().Be(ThemeChoiceExtensions.Default);
        ThemeChoiceExtensions.ParseOrDefault("nonsense").Should().Be(ThemeChoiceExtensions.Default);
        ThemeChoiceExtensions.ParseOrDefault("99").Should().Be(ThemeChoiceExtensions.Default);
        ThemeChoiceExtensions.Default.Should().Be(ThemeChoice.BudgetLight);
    }

    [Fact]
    public void New_user_theme_is_the_single_default() =>
        new AppUser().Theme.Should().Be(ThemeChoiceExtensions.Default);

    [Theory]
    [InlineData("PokeMidnight", ThemeChoice.PokeMidnight)]
    [InlineData("pokemidnight", ThemeChoice.PokeMidnight)]
    [InlineData("PokeDaylight", ThemeChoice.PokeDaylight)]
    [InlineData("BudgetLight", ThemeChoice.BudgetLight)]
    [InlineData("budgetdark", ThemeChoice.BudgetDark)]
    public void TryParse_reads_stored_tokens(string token, ThemeChoice expected) =>
        ThemeChoiceExtensions.TryParse(token).Should().Be(expected);

    [Fact]
    public void TryParse_returns_null_for_unknown_so_callers_can_distinguish_unset()
    {
        ThemeChoiceExtensions.TryParse(null).Should().BeNull();
        ThemeChoiceExtensions.TryParse("bogus").Should().BeNull();
        ThemeChoiceExtensions.TryParse("7").Should().BeNull();
    }
}
