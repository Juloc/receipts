using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>The one culture-free number reading of the parser (R1).</summary>
public class NumbersTests
{
    [Theory]
    [InlineData("1,29", "1.29")]
    [InlineData("-0,50", "-0.50")]
    [InlineData("0,50-", "-0.50")]
    [InlineData("1.234,56", "1234.56")]
    [InlineData("12,34 EUR", "12.34")]
    [InlineData("1.29", "1.29")]
    public void An_amount_is_read_without_a_culture(string text, string expected)
    {
        Assert.True(Numbers.TryAmount(text, out var v));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,2,3")]
    [InlineData("1.234,567")]
    public void Text_that_is_no_amount_is_refused(string text) => Assert.False(Numbers.TryAmount(text, out _));

    [Theory]
    [InlineData("2", "2", null)]
    [InlineData("2 Stück", "2", null)]
    [InlineData("3 St.", "3", null)]
    [InlineData("0,734 kg", "0.734", "kg")]
    [InlineData("1,500 KG", "1.5", "kg")]
    [InlineData("3 Stk", "3", null)]
    public void A_quantity_has_its_decimals_and_maybe_a_unit(string text, string expected, string? unit)
    {
        Assert.True(Numbers.TryQuantity(text, out var q, out var u));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), q);
        Assert.Equal(unit, u);
    }

    [Theory]
    [InlineData("kg")]
    [InlineData("0 x")]
    [InlineData("1.234.567 kg")]
    public void Text_that_is_no_quantity_is_refused(string text) => Assert.False(Numbers.TryQuantity(text, out _, out _));

    // R18: only ASCII digits are digits of an amount
    [Theory]
    [InlineData("١,١٩")]
    [InlineData("1,١٩")]
    public void Digits_of_other_scripts_are_no_amount(string text) => Assert.False(Numbers.TryAmount(text, out _));
}
