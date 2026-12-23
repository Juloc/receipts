using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>How it was paid, read from the lines after the total. Made-up lines.</summary>
public sealed class PaymentWordsTests
{
    [Theory]
    [InlineData("card", "KARTE EUR 8,86")]
    [InlineData("card", "EC-Karte 8,86")]
    [InlineData("card", "EC 8,86")]
    [InlineData("card", "girocard 8,86")]
    [InlineData("card", "VISA kontaktlos")]
    [InlineData("card", "Mastercard")]
    [InlineData("card", "Kreditkarte 8,86")]
    [InlineData("card", "Debit 8,86")]
    [InlineData("card", "Kartenzahlung")]
    [InlineData("cash", "Bar 10,00")]
    [InlineData("cash", "Gegeben BAR 10,00")]
    [InlineData("cash", "Bargeld 10,00")]
    [InlineData(null, "Bar 5,00", "EC 3,86")]
    [InlineData(null, "Ihre Kundenkarte: 4711")]
    [InlineData(null, "Treue-Karte 12 Punkte")]
    [InlineData(null, "Barcode 0815", "Recht auf Umtausch")]
    [InlineData(null, "Rueckgeld 2,35")]
    public void The_words_after_the_total_say_how_it_was_paid(string? payment, params string[] lines) => Assert.Equal(payment, ReceiptParser.PaymentOf(lines));

    [Fact]
    public void Only_the_lines_after_the_total_count()
    {
        static ReadLine L(string text, int at) => new(text, 0, at * 20, 100, at * 20 + 10, 1f, 1);
        var parsed = ReceiptParser.Parse([L("TESTLADEN", 0), L("Geschenkkarte 10,00", 1), L("SUMME 10,00", 2), L("Bar 10,00", 3)], []);
        Assert.Equal("cash", parsed.Payment);
        Assert.Null(ReceiptParser.Parse([L("TESTLADEN", 0), L("EC Ladekabel 10,00", 1), L("SUMME 10,00", 2)], []).Payment);
    }
}
