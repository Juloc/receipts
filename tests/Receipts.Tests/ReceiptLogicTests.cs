using Receipts.Receipts;

namespace Receipts.Tests;

/// <summary>The pure rules of the money of a receipt: reading amounts (R1), the sums with their reasons, and the fingerprint (R12).</summary>
public class ReceiptLogicTests
{
    [Theory]
    [InlineData("1,29", "1.29")]
    [InlineData("1.29", "1.29")]
    [InlineData("1.234,56", "1234.56")]
    [InlineData("1,234.56", "1234.56")]
    [InlineData("-0,50", "-0.50")]
    [InlineData("12", "12")]
    [InlineData("1.234", "1234")]
    [InlineData(" 7,5 ", "7.5")]
    public void Amounts_parse_without_a_culture(string text, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Amounts.Parse(text));

    [Theory]
    [InlineData("1,2,3")]
    [InlineData("abc")]
    [InlineData("1,5 €")]
    [InlineData("")]
    [InlineData("1.234,567")]
    [InlineData("1.2.3")]
    [InlineData("1.234.56")]
    [InlineData("1,234,56")]
    [InlineData("--1")]
    public void Amounts_that_are_no_amount_fail(string text) => Assert.Null(Amounts.Parse(text));

    [Fact]
    public void A_quantity_keeps_its_decimals_and_is_no_thousands_number()
    {
        Assert.Equal(1.234m, Amounts.ParseSmall("1,234", 3));
        Assert.Null(Amounts.ParseSmall("1.234.567", 3));
    }

    [Fact]
    public void A_unit_price_over_what_numeric_12_4_holds_is_no_price()
    {
        Assert.Equal(99999999.9999m, Amounts.ParseSmall("99999999,9999", 4, 8));
        Assert.Null(Amounts.ParseSmall("100000000", 4, 8));
        Assert.Equal(100000000m, Amounts.ParseSmall("100000000", 3));     // a quantity may have nine whole digits
    }

    private static SumLine Line(decimal amount, string kind = "item") => new(kind, 1m, amount);

    [Fact]
    public void Sums_add_up_and_show_the_difference_with_its_reason()
    {
        var ok = Sums.Of([Line(2.18m), Line(-0.50m, "discount")], 1.68m, null, null);
        Assert.Equal(1.68m, ok.LineTotal);
        Assert.Equal(0m, ok.Difference);
        Assert.Empty(ok.Reasons);

        var off = Sums.Of([Line(2m), Line(3m)], 5.40m, null, null);
        Assert.Equal(0.40m, off.Difference);
        Assert.Equal([Reason.SumDiffers], off.Reasons);

        Assert.Equal(0m, Sums.Of([Line(2.03m)], 2.05m, null, 0.02m).Difference);          // the printed rounding counts
    }

    [Fact]
    public void Sums_name_every_reason_a_receipt_waits_for()
    {
        Assert.Equal([Reason.NoLines, Reason.NoTotal, Reason.NoShop, Reason.NoDay], Sums.Of([], null, null, null, hasShop: false, hasDay: false).Reasons);
        Assert.Equal([Reason.NoTotal], Sums.Of([Line(1m)], null, null, null).Reasons);
        Assert.Equal([Reason.NoLines], Sums.Of([], 3m, null, null).Reasons);
    }

    [Fact]
    public void The_fingerprint_follows_the_money_and_nothing_else()
    {
        var a = Fingerprint.Of(10m, "EUR", [new SumLine("item", 2m, 2.18m), new SumLine("discount", 1m, -0.5m)]);
        Assert.Equal(a, Fingerprint.Of(10m, "EUR", [new SumLine("item", 2m, 2.18m), new SumLine("discount", 1m, -0.5m)]));
        Assert.NotEqual(a, Fingerprint.Of(10m, "EUR", [new SumLine("item", 2m, 2.19m), new SumLine("discount", 1m, -0.5m)]));      // an amount
        Assert.NotEqual(a, Fingerprint.Of(10.01m, "EUR", [new SumLine("item", 2m, 2.18m), new SumLine("discount", 1m, -0.5m)]));    // the total
        Assert.NotEqual(a, Fingerprint.Of(10m, "USD", [new SumLine("item", 2m, 2.18m), new SumLine("discount", 1m, -0.5m)]));       // the currency
    }

    [Fact]
    public void The_fingerprint_has_no_place_for_a_name_or_an_item_id() =>
        Assert.DoesNotContain(typeof(SumLine).GetProperties(), p => p.PropertyType == typeof(string) && p.Name != "Kind" || p.PropertyType == typeof(Guid));
}
