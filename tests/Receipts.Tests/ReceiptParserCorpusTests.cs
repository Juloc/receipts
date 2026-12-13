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

    private const string Head = "Muster-Markt GmbH\nBeispielweg 12\n12345 Beispielstadt\nUID Nr.: DE000000001\n----------------------------------------\n";
    private const string Foot = "Steuer %   Netto  Steuer  Brutto\nB  7,0%     3,44   0,24     3,68\n13.12.2026 14:32\nBeleg-Nr. 10234\n";

    private static ParsedReceipt Read(string text, float confidence = 1f) => ReceiptParser.Parse(ReadLines.FromText(text, confidence), CorpusReceipt.Signs);

    private static ParsedReceipt ReadWithConfidence(params (string Text, float Confidence)[] lines) =>
        ReceiptParser.Parse(lines.Select((l, i) => new ReadLine(l.Text, 0, i * 14f, 100, i * 14f + 10, l.Confidence, 1)).ToList(), CorpusReceipt.Signs);

    // R2: every number that enters the sum counts for the lowest confidence, not only price lines
    [Fact]
    public void A_shaky_quantity_line_subtotal_or_rounding_lowers_the_confidence()
    {
        var qty = ReadWithConfidence(("Muster-Markt GmbH", 1), ("BANANEN", 1), ("0,734 kg x 2,49 EUR/kg  1,83", 0.5f), ("MILCH 1,19 B", 1), ("SUMME 3,02", 1));
        Assert.Equal(0.5f, qty.MinPriceConfidence);
        var sub = ReadWithConfidence(("Muster-Markt GmbH", 1), ("MILCH 1,19 B", 1), ("BROT 2,49 B", 1), ("Zwischensumme 3,68", 0.6f), ("SUMME 3,68", 1));
        Assert.Equal(0.6f, sub.MinPriceConfidence);
        var rnd = ReadWithConfidence(("Muster-Markt GmbH", 1), ("MILCH 1,19 B", 1), ("BROT 2,49 B", 1), ("SUMME 3,70", 1), ("Rundung 0,02", 0.7f));
        Assert.Equal(0.7f, rnd.MinPriceConfidence);
    }

    // R3: a shop name is found as whole words within one line
    [Theory]
    [InlineData("Grimaldi Bar", false)]
    [InlineData("Stadtmarkt Nord", false)]
    [InlineData("ALDI Sued", true)]
    [InlineData("Aldi-Filiale 12", true)]
    public void A_shop_name_sign_matches_whole_words_only(string header, bool found)
    {
        var id = Guid.NewGuid();
        var sign = new ShopSign(id, "name", "aldi");
        var p = ReceiptParser.Parse(ReadLines.FromText(header + "\nMILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68"), [sign, new ShopSign(id, "name", "dm")]);
        Assert.Equal(found ? id : null, p.ShopId);
    }

    [Fact]
    public void A_shop_name_split_over_two_lines_is_not_one_name() =>
        Assert.Null(Read("Muster\nMarkt\nMILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\n").ShopId);

    [Fact]
    public void A_name_written_in_parts_of_one_line_is_found() => Assert.Equal(CorpusReceipt.Markt, Read("MUSTER MARKT Filiale 3\nMILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\n").ShopId);

    // R4: the day is the date next to the time, else the last one after the total, else the header's; never one in the item block
    [Fact]
    public void An_offer_date_in_the_header_is_not_the_day() =>
        Assert.Equal(new DateOnly(2026, 12, 13), Read(Head + "Angebote gueltig ab 01.12.2026\nMILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\n" + Foot).Day);

    [Fact]
    public void Without_a_time_the_last_date_after_the_total_is_the_day() =>
        Assert.Equal(new DateOnly(2026, 12, 13), Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\nAktion bis 24.12.2026\nDatum 13.12.2026\n").Day);

    [Fact]
    public void A_date_inside_a_line_of_the_item_block_is_never_the_day()
    {
        var p = Read(Head + "JOGHURT MHD 10.12.2026 1,19 B\nBROT 2,49 B\nSUMME 3,68\n");
        Assert.Null(p.Day);
        Assert.Equal(new DateOnly(2026, 12, 13), Read(Head + "JOGHURT MHD 10.12.2026 1,19 B\nBROT 2,49 B\nSUMME 3,68\n13.12.2026\n").Day);
    }

    [Fact]
    public void A_year_of_0000_is_no_day_and_no_crash() => Assert.Null(Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\n13.12.0000 14:32\n").Day);

    // R7: a second total with another amount is a reason, unless the lines between the two explain it
    [Fact]
    public void A_second_total_with_another_amount_is_marked()
    {
        var p = Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\nZU ZAHLEN 4,68\n" + Foot);
        Assert.True(p.TotalTwice);
        Assert.Equal(3.68m, p.Total);
    }

    [Fact]
    public void A_second_total_with_the_same_amount_or_a_tax_row_is_no_reason()
    {
        Assert.False(Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\nZU ZAHLEN 3,68\n" + Foot).TotalTwice);
        Assert.False(Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\nGesamt 3,44 0,24 3,68\n" + Foot).TotalTwice);
    }

    [Fact]
    public void A_second_total_that_the_lines_between_explain_is_the_total()
    {
        var p = Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\nPFAND 0,25 A\nZU ZAHLEN 3,93\n" + Foot);
        Assert.False(p.TotalTwice);
        Assert.Equal(3.93m, p.Total);
        Assert.Equal(["item", "item", "deposit"], p.Lines.Select(l => l.Kind));
        Assert.Empty(p.Unclassified);
    }

    // R12: deposit words
    [Fact]
    public void A_deposit_slip_is_a_deposit_return_and_Einweg_or_Mehrweg_alone_are_items()
    {
        var p = Read(Head + "EINWEGGRILL 12,99 B\nMEHRWEG JOGHURT 0,89 B\nEINWEG PFAND 0,25 A\nPFANDBON -3,00\nPFAND -0,25 A\nSUMME 10,88\n");
        Assert.Equal([("item", 12.99m), ("item", 0.89m), ("deposit", 0.25m), ("deposit_return", -3.00m), ("deposit_return", -0.25m)], p.Lines.Select(l => (l.Kind, l.Amount)));
    }

    public static IEnumerable<object[]> Names() => CorpusReceipt.All();
}
