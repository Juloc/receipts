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
        Assert.Equal(r.Shop, CorpusReceipt.ShopKey(p.ShopId));
        Assert.Equal(r.Day, p.Day);
        Assert.Equal(r.Paid, p.Paid);
        Assert.Equal(r.Items, CorpusReceipt.ItemsOf(p));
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

    private static string Kinds(ParsedReceipt p) => string.Join(' ', p.Lines.Select(l => $"{l.Kind}:{l.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));

    // R5: a unit price has up to 4 decimals and is no amount with thousands
    [Fact]
    public void A_unit_price_with_three_decimals_is_a_unit_price()
    {
        var p = Read(Head + "DIESEL\n12,00 l x 1,799 EUR/l  21,59 A\nBROT 2,49 B\nSUMME 24,08\n" + Foot);
        Assert.Equal((12m, "l", 1.799m, 21.59m), (p.Lines[0].Quantity, p.Lines[0].Unit, p.Lines[0].UnitPrice, p.Lines[0].Amount));
        Assert.Empty(p.Unclassified);
        Assert.Equal(1.7999m, Read(Head + "SALZ\n1 x 1,7999  1,80 B\nBROT 2,49 B\nSUMME 4,29\n").Lines[0].UnitPrice);
    }

    // R6: a discount word is the whole name; a positive amount stays an item otherwise
    [Fact]
    public void A_discount_word_inside_a_product_name_is_no_discount()
    {
        Assert.Equal("item:4.99 item:1.49 item:25.00", Kinds(Read(Head + "AKTION KAFFEE 4,99 A\nSPARPREIS BUTTER 1,49 B\nGUTSCHEINKARTE 25,00\nSUMME 31,48\n" + Foot)));
        Assert.Equal("item:4.99 discount:-0.50 discount:-1.00", Kinds(Read(Head + "KAFFEE 4,99 A\nRABATT 10% -0,50\nCOUPON 1,00\nSUMME 3,49\n" + Foot)));
        Assert.Equal("item:4.99 discount:-2.00", Kinds(Read(Head + "KAFFEE 4,99 A\nAKTION KAFFEE -2,00\nSUMME 2,99\n" + Foot)));
    }

    // R8: more forms of a quantity line
    [Theory]
    [InlineData("3 St. x 0,99  2,97 B", 3, null, 0.99, 2.97)]
    [InlineData("2 Stück x 1,29  2,58 B", 2, null, 1.29, 2.58)]
    [InlineData("0,734 kg à 2,49  1,83 B", 0.734, "kg", 2.49, 1.83)]
    public void A_quantity_line_in_more_forms_joins_its_name(string line, double q, string? unit, double price, double amount)
    {
        var p = Read(Head + "WARE\n" + line + "\nBROT 2,49 B\nSUMME " + ((decimal)amount).ToString(System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + "\n");
        Assert.Equal(2, p.Lines.Count);
        Assert.Equal(("WARE", (decimal)q, unit, (decimal)price, (decimal)amount), (p.Lines[0].Name, p.Lines[0].Quantity, p.Lines[0].Unit, p.Lines[0].UnitPrice, p.Lines[0].Amount));
        Assert.Empty(p.Unclassified);
    }

    // R9: change printed negative; "Geg. BAR"
    [Theory]
    [InlineData("Gegeben Bar  10,00\nRueckgeld  -2,62")]
    [InlineData("Geg. BAR  10,00\nRueckgeld  2,62")]
    public void Cash_paid_is_what_was_given_less_the_change_however_it_is_printed(string tail) =>
        Assert.Equal(7.38m, Read(Head + "MILCH 1,19 B\nBROT 6,19 B\nSUMME 7,38\n" + tail + "\n").Paid);

    // R10, R11, R13: price shapes
    [Fact]
    public void A_price_with_a_currency_sign_a_digit_or_star_key_or_a_spaced_minus_is_a_price_line()
    {
        var p = Read(Head + "MILCH 1,19€ B\nBROT 10,54EUR\nKAESE 3,00 1\nSAFT 2,00*\nOBST 1,00 *\nSTORNO BROT - 2,49\nSUMME 15,24\n");
        Assert.Equal("item:1.19 item:10.54 item:3.00 item:2.00 item:1.00 discount:-2.49", Kinds(p));
        Assert.Equal(['B', null, '1', '*', '*', null], p.Lines.Select(l => l.TaxLetter));
        Assert.Empty(p.Unclassified);
    }

    // R18: digits of other scripts are no digits; no crash
    [Fact]
    public void Digits_of_other_scripts_do_not_crash_the_parser()
    {
        var p = Read(Head + "MILCH 1,19 B\nBROT 2,49 B\nSUMME 3,68\n١٣.١٢.٢٠٢٦ ١٤:٣٢\nBeleg-Nr. ١٠٢٣٤\n");
        Assert.Null(p.Day);
        Assert.Null(p.Time);
        Assert.Null(p.ReceiptNo);
    }
}
