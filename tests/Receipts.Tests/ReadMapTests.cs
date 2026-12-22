using Base.Ocr;
using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>The pieces a real recognition gives become printed lines before the parser sees them (a name and its price are two boxes on a photo). Made-up receipt, boxes as base's engine gave them.</summary>
public sealed class ReadMapTests
{
    private static readonly OcrLine[] Photo =
    [
        new("DROGERIE BLAU", 114, 124, 474, 190, 0.999f, 1),
        new("Hafenstr. 9, 12345 Musterstadt", 113, 190, 910, 265, 0.996f, 1),
        new("Zahnpasta", 111, 323, 362, 387, 1.000f, 1), new("1,45 B", 655, 327, 841, 395, 0.926f, 1),
        new("Duschgel", 106, 383, 341, 456, 1.000f, 1), new("2,25", 653, 393, 788, 459, 1.000f, 1), new("B", 785, 402, 831, 451, 1.000f, 1),
        new("Kuechenrolle", 108, 451, 439, 516, 1.000f, 1), new("3,95", 651, 458, 788, 525, 1.000f, 1), new("B", 779, 462, 834, 519, 0.999f, 1),
        new("SUMME EUR", 105, 580, 362, 644, 1.000f, 1), new("7,65", 650, 589, 781, 654, 1.000f, 1),
        new("Bar", 100, 646, 208, 710, 1.000f, 1), new("10,00", 627, 654, 779, 719, 1.000f, 1),
        new("Rueckgeld", 101, 710, 359, 782, 1.000f, 1), new("2,35", 645, 718, 778, 787, 1.000f, 1),
        new("MwSt B 19% 6,43 1,22 7,65", 102, 843, 769, 910, 0.988f, 1),
        new("21.12.2026 17:20 Bon 0815", 101, 973, 767, 1041, 0.993f, 1),
    ];

    [Fact]
    public void A_photo_whose_names_and_prices_are_separate_boxes_is_read_like_the_printed_lines()
    {
        var (lines, rung) = ReadMap.Join([new OcrResult(Photo, "ocr", 1)]);
        Assert.Equal("ocr", rung);
        Assert.Equal(["Zahnpasta 1,45 B", "Duschgel 2,25 B", "Kuechenrolle 3,95 B", "SUMME EUR 7,65"], lines.Skip(2).Take(4).Select(l => l.Text));
        Assert.Equal(0.926f, lines[2].Confidence);                    // the least sure piece counts

        var p = ReceiptParser.Parse(lines, []);
        Assert.Equal("DROGERIE BLAU", p.ShopName);
        Assert.Equal([("Zahnpasta", 1.45m), ("Duschgel", 2.25m), ("Kuechenrolle", 3.95m)], p.Lines.Select(l => (l.Name, l.Amount)));
        Assert.Equal((7.65m, new DateOnly(2026, 12, 21), new TimeOnly(17, 20)), (p.Total, p.Day, p.Time));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(-2)]
    [InlineData(-4)]
    public void A_turned_photo_keeps_a_price_with_its_own_name(int degrees)
    {
        var slope = MathF.Tan(degrees * MathF.PI / 180);
        var turned = Photo.Select(l => l with { Y0 = l.Y0 + slope * (l.X0 + l.X1) / 2, Y1 = l.Y1 + slope * (l.X0 + l.X1) / 2 }).ToArray();
        Assert.Equal(["Zahnpasta 1,45 B", "Duschgel 2,25 B", "Kuechenrolle 3,95 B", "SUMME EUR 7,65", "Bar 10,00", "Rueckgeld 2,35"],
            ReadMap.Join([new OcrResult(turned, "ocr", 1)]).Lines.Skip(2).Take(6).Select(l => l.Text));
    }

    [Fact]
    public void Lines_of_digital_text_and_of_other_pages_are_never_joined()
    {
        OcrLine a = new("Milch", 0, 10, 50, 20, 1f, 1), b = new("1,09", 100, 10, 130, 20, 1f, 1), c = new("2,00", 100, 10, 130, 20, 1f, 2);
        Assert.Equal(["Milch", "1,09"], ReadMap.Join([new OcrResult([a, b], "pdf_text", 1)]).Lines.Select(l => l.Text));
        Assert.Equal(["Milch", "2,00"], ReadMap.Join([new OcrResult([a, c], "ocr", 2)]).Lines.Select(l => l.Text));
    }
}
