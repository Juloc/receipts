using System.Text.Json;
using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>What a confirmed receipt teaches, pure: signs, line fixes, token fixes and layout profiles, and what the parser does with them. The shop "Hofladen Beispiel" of the corpus (50 to 53) is made up.</summary>
public class LearningTests
{
    private static readonly Guid Shop = Guid.Parse("00000000-0000-0000-0000-0000000000aa");

    private static ParsedReceipt Parse(CorpusReceipt c, Learned learned) => ReceiptParser.Parse(ReadLines.FromText(c.Text, c.Confidence), learned);

    private static ParsedReceipt Parse(string name, Learned learned) => Parse(CorpusReceipt.Load(name), learned);

    private static Learned SignsOf50() => Learned.None with { Signs = Learning.SignsOf(Parse("50-hofladen-erster", Learned.None).Layout!, Shop, "receipt", "person") };

    private static List<TaughtLine> Taught(ParsedReceipt p, string origin = "parser") => [.. p.Lines.Select(l => new TaughtLine(l.Raw, l.Name, l.Kind, l.ItemId, origin))];

    [Fact]
    public void A_second_receipt_of_a_taught_shop_is_read_sure()
    {
        var first = CorpusReceipt.Load("50-hofladen-erster");
        Assert.Equal([Check.ShopUnknown], SureChecks.Reasons(Parse(first, Learned.None), first.Context()));
        var second = CorpusReceipt.Load("51-hofladen-zweiter");
        var p = Parse(second, SignsOf50());
        var reasons = SureChecks.Reasons(p, second.Context());
        Assert.Equal(Shop, p.ShopId);
        Assert.Empty(reasons);
        Assert.True(SureChecks.MayAutoConfirm(reasons, second.Context()));
    }

    [Fact]
    public void A_sign_is_only_the_header_name_and_the_vat_id_of_a_receipt_a_persons_confirm_stands_for()
    {
        var layout = Parse("50-hofladen-erster", Learned.None).Layout!;
        foreach (var origin in new[] { "person", "parser" })
            Assert.Equal([new ShopSign(Shop, "name", "hofladenbeispiel"), new ShopSign(Shop, "vat", "de000000050")], Learning.SignsOf(layout, Shop, "receipt", origin));
        Assert.Empty(Learning.SignsOf(layout, Shop, "invoice", "person"));
        Assert.Empty(Learning.SignsOf(layout, Shop, "order", "person"));
        Assert.Empty(Learning.SignsOf(layout, Shop, "receipt", "ai"));
        Assert.Empty(Learning.SignsOf(layout, Shop, "receipt", null));
    }

    [Fact]
    public void A_line_the_person_changed_is_named_so_the_next_time_also_at_another_price()
    {
        var line = new TaughtLine("TOMATFN 1,99 B", "Tomaten", "item", null, "person");
        var fixes = Learning.LineFixesOf(Shop, [line]);
        Assert.Equal([new LineFix(Shop, "tomatfn", "Tomaten", "item", null)], fixes);
        var learned = SignsOf50() with { LineFixes = fixes };
        Assert.Equal("Tomaten", Parse("51-hofladen-zweiter", learned).Lines[1].Name);
        var dearer = CorpusReceipt.Load("51-hofladen-zweiter");
        var p = Parse(dearer with { Text = dearer.Text.Replace("1,99 B", "2,49 B") }, learned);
        Assert.Equal(("Tomaten", 2.49m), (p.Lines[1].Name, p.Lines[1].Amount));
        Assert.Equal("TOMATFN 2,49 B", p.Lines[1].Raw);
    }

    [Theory]
    [InlineData("ai")]
    [InlineData("parser")]
    public void A_line_the_person_did_not_write_teaches_no_fix(string origin)
    {
        TaughtLine[] lines = [new("TOMATFN 1,99 B", "Tomaten", "item", null, origin)];
        Assert.Empty(Learning.LineFixesOf(Shop, lines));
        Assert.Empty(Learning.TokenPairsOf(lines));
    }

    [Fact]
    public void A_misread_word_is_replaced_from_the_second_receipt_on()
    {
        Assert.Equal([("TOMATFN", "TOMATEN")], Learning.TokenPairsOf([new("TOMATFN 1,99 B", "TOMATEN", "item", null, "person")]));
        string Name(params TokenFix[] fixes) => Parse("51-hofladen-zweiter", SignsOf50() with { TokenFixes = fixes }).Lines[1].Name;
        Assert.Equal("TOMATFN", Name(new TokenFix(Shop, "TOMATFN", "TOMATEN", 1)));
        Assert.Equal("TOMATEN", Name(new TokenFix(Shop, "TOMATFN", "TOMATEN", 2)));
        Assert.Equal("TOMATFN", Name(new TokenFix(Shop, "TOMATFN", "TOMATEN", 2), new TokenFix(Shop, "TOMATFN", "TOMATIN", 2)));     // a tie
        Assert.Equal("TOMATIN", Name(new TokenFix(Shop, "TOMATFN", "TOMATEN", 2), new TokenFix(Shop, "TOMATFN", "TOMATIN", 3)));
    }

    [Fact]
    public void A_word_with_a_digit_is_never_changed_and_three_letters_are_no_misread_word()
    {
        var p = Parse("51-hofladen-zweiter", SignsOf50() with { TokenFixes = [new TokenFix(Shop, "1,99", "9,99", 5), new TokenFix(Shop, "TOMATFN", "T0MATEN", 5)] });
        Assert.Equal((1.99m, "TOMATFN"), (p.Lines[1].Amount, p.Lines[1].Name));
        Assert.Empty(Learning.TokenPairsOf([new("TOMATFN 1,99 B", "TOMXYZN", "item", null, "person")]));      // three letters apart
        Assert.Empty(Learning.TokenPairsOf([new("T0MATFN 1,99 B", "TOMATEN", "item", null, "person")]));
    }

    private static LayoutSample Sample(bool? before = null, params string[] discount) => new("Irgendwer", "de000000009", Shop, null, before, null, discount, [], []);

    [Fact]
    public void A_feature_enters_a_profile_with_three_receipts_and_nine_of_ten()
    {
        Assert.Null(Learning.Rebuild(Shop, [Sample(true), Sample(true)]));
        Assert.True(Learning.Rebuild(Shop, [Sample(true), Sample(true), Sample(true)])!.QuantityBefore);
        LayoutSample[] Ten(int agree) => [.. Enumerable.Range(0, 10).Select(i => Sample(i < agree))];
        Assert.Null(Learning.Rebuild(Shop, Ten(8)));
        Assert.True(Learning.Rebuild(Shop, Ten(9))!.QuantityBefore);
        Assert.Equal(["hofbonus"], Learning.Rebuild(Shop, [Sample(null, "hofbonus"), Sample(null, "hofbonus"), Sample(null, "hofbonus")])!.DiscountWords);
    }

    private static ShopProfile ProfileOfTheFarmShop(params string[] names) =>
        Learning.Rebuild(Shop, [.. names.Select(n => { var p = Parse(n, Learned.None); return Learning.WithFrameWords(p.Layout!, Taught(p)); })])!;

    [Fact]
    public void A_photo_of_a_shop_with_a_profile_is_read_sure_and_not_without()
    {
        var profile = ProfileOfTheFarmShop("50-hofladen-erster", "51-hofladen-zweiter", "52-hofladen-dritter");
        Assert.Equal(["hofbonus"], profile.DiscountWords);
        Assert.Equal(["summe"], profile.TotalWords);
        var photo = CorpusReceipt.Load("53-hofladen-ocr");
        foreach (var (learned, sure) in new[] { (SignsOf50(), false), (SignsOf50() with { Profiles = [profile] }, true) })
        {
            var p = Parse(photo, learned);
            var context = photo.Context() with { ShopHasProfile = learned.Profiles.Any(x => x.ShopId == p.ShopId) };
            var reasons = SureChecks.Reasons(p, context);
            Assert.Empty(reasons);
            Assert.Equal(sure, SureChecks.MayAutoConfirm(reasons, context));
        }
    }

    [Fact]
    public void The_words_of_a_profile_count_for_the_total_and_the_kind_of_a_line()
    {
        var profile = new ShopProfile(Shop, ["endsumme"], null, null, ["hofbonus"], ["kiste"], ["kistezurueck"]);
        var text = "Hofladen Beispiel\nHOFMILCH 1,29 B\nHOFBONUS 0,50\nKISTE 1,00 A\nKISTEZURUECK 1,00 A\nENDSUMME 0,79";
        var p = ReceiptParser.Parse(ReadLines.FromText(text), SignsOf50() with { Profiles = [profile] });
        Assert.Equal(0.79m, p.Total);
        Assert.Equal("item:1.29 discount:-0.50 deposit:1.00 deposit_return:-1.00", CorpusReceipt.ItemsOf(p));
    }

    [Theory]
    [InlineData(null, "BIRNEN")]
    [InlineData(false, "BIRNEN")]
    [InlineData(true, "APFEL")]
    public void The_profile_says_which_neighbour_a_quantity_line_belongs_to(bool? before, string name)
    {
        var profile = new ShopProfile(Shop, [], before, null, [], [], []);
        var p = ReceiptParser.Parse(ReadLines.FromText("Hofladen Beispiel\nBIRNEN 2,00 B\n2 x 1,00\nAPFEL 2,00 B\nSUMME 4,00"), SignsOf50() with { Profiles = [profile] });
        Assert.Equal(name, p.Lines.Single(l => l.Quantity == 2).Name);
    }

    [Fact]
    public void The_profile_holds_no_line_text_and_no_amount()
    {
        string[] receipts = ["50-hofladen-erster", "51-hofladen-zweiter", "52-hofladen-dritter", "53-hofladen-ocr"];
        var json = JsonSerializer.Serialize(ProfileOfTheFarmShop(receipts), JsonSerializerOptions.Web);
        Assert.Contains("hofbonus", json);
        foreach (var text in new[] { "hofmilch", "tomat", "hofkaese", "hofladen", "beispiel", "feldweg", "de000000050" })
            Assert.DoesNotContain(text, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(json, char.IsDigit);
        Assert.Equal(["hofbonus"], JsonSerializer.Deserialize<ShopProfile>(json, JsonSerializerOptions.Web)!.DiscountWords);
    }
}
