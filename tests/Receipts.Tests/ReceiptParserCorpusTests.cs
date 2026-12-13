using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>The parser and the checks on the made-up corpus (<c>Corpus/*.txt</c>, one receipt per file): the total, the number of lines and the reason codes each must give.</summary>
public class ReceiptParserCorpusTests
{
    [Fact]
    public void The_corpus_has_at_least_25_receipts() => Assert.True(Directory.GetFiles(CorpusReceipt.Folder, "*.txt").Length >= 25);

    [Theory]
    [MemberData(nameof(Names))]
    public void A_receipt_gives_what_its_header_says(string name)
    {
        var r = CorpusReceipt.Load(name);
        var p = r.Parse();
        Assert.Equal(r.Total, p.Total);
        Assert.Equal(r.LineCount, p.Lines.Count);
        var reasons = SureChecks.Reasons(p, r.Context());
        Assert.Equal(r.Reasons, reasons);
        // the receipt confirms itself only when no check fails and the text layer was read (no profile exists yet)
        Assert.Equal(r.Reasons.Length == 0 && r.Rung == Rungs.Text, SureChecks.MayAutoConfirm(reasons, r.Context()));
    }

    [Fact]
    public void Empty_lines_and_blanks_do_not_change_the_numbering_of_the_source_lines()
    {
        var p = ReceiptParser.Parse([new("", 0, 0, 0, 0, 1, 1), new("Muster-Markt GmbH", 0, 0, 0, 0, 1, 1), new("MILCH 1,19 B", 0, 0, 0, 0, 1, 1), new("  ", 0, 0, 0, 0, 1, 1), new("BROT 2,49 B", 0, 0, 0, 0, 1, 1), new("SUMME 3,68", 0, 0, 0, 0, 1, 1)], CorpusReceipt.Signs);
        Assert.Equal([[2], [3]], p.Lines.Select(l => l.SourceLines));
        Assert.Equal(3.68m, p.Total);
    }

    [Fact]
    public void The_parts_of_a_receipt_are_found()
    {
        var p = CorpusReceipt.Load("03-menge-nach").Parse();
        Assert.Equal(CorpusReceipt.Markt, p.ShopId);
        Assert.Equal(new DateOnly(2026, 12, 13), p.Day);
        Assert.Equal(new TimeOnly(14, 32), p.Time);
        Assert.Equal("10234", p.ReceiptNo);
        var banana = p.Lines[0];
        Assert.Equal((0.734m, "kg", 2.49m, 1.83m), (banana.Quantity, banana.Unit, banana.UnitPrice, banana.Amount));
        Assert.Equal(["BANANEN"], [banana.Name]);
        Assert.Equal(p.Total, p.Paid);
        Assert.All(p.Vat, v => Assert.Equal(v.Gross, v.Net + v.Tax));
    }

    [Fact]
    public void A_deposit_return_and_a_discount_are_negative_and_have_their_kind()
    {
        var kinds = CorpusReceipt.Load("07-pfand-leergut").Parse().Lines.Select(l => (l.Kind, l.Amount)).ToList();
        Assert.Contains(("deposit", 0.25m), kinds);
        Assert.Contains(("deposit_return", -1.00m), kinds);
        Assert.Contains(("discount", -1.40m), CorpusReceipt.Load("06-rabatt").Parse().Lines.Select(l => (l.Kind, l.Amount)));
    }

    [Fact]
    public void Cash_paid_is_what_was_given_less_the_change() =>
        Assert.Equal(13.35m, CorpusReceipt.Load("12-zwischensumme-rundung").Parse().Paid);

    public static IEnumerable<object[]> Names() => CorpusReceipt.All();
}
