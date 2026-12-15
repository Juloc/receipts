using System.Text;
using Receipts.Receipts;

namespace Receipts.Tests;

/// <summary>The rules of untrusted bytes (ARCHITECTURE 1) as pure logic: the kind from the first bytes, HEIC in words, the size of a picture from its header, the pages of a PDF.</summary>
public class SourceRulesTests
{
    private static byte[] Jpeg(int w, int h) =>
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x4A, 0x46, 0xFF, 0xC0, 0x00, 0x0B, 0x08, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 0x01, 0x01, 0x11, 0x00, 0xFF, 0xD9];

    private static byte[] Png(int w, int h)
    {
        var b = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 }.CopyTo(b, 0);
        "IHDR"u8.CopyTo(b.AsSpan(12));
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(w)).CopyTo(b, 16);
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(h)).CopyTo(b, 20);
        return b;
    }

    private static byte[] WebpX(int w, int h)
    {
        var b = new byte[40];
        "RIFF"u8.CopyTo(b); "WEBP"u8.CopyTo(b.AsSpan(8)); "VP8X"u8.CopyTo(b.AsSpan(12));
        var (cw, ch) = (w - 1, h - 1);
        b[24] = (byte)cw; b[25] = (byte)(cw >> 8); b[26] = (byte)(cw >> 16);
        b[27] = (byte)ch; b[28] = (byte)(ch >> 8); b[29] = (byte)(ch >> 16);
        return b;
    }

    private static byte[] Heic() => [0, 0, 0, 0x18, .. "ftypheic"u8.ToArray(), 0, 0, 0, 0, .. "mif1heic"u8.ToArray()];

    // a real PDF made by PdfPig, which base's counter opens too
    private static byte[] Pdf(int pages)
    {
        var b = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
        var font = b.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        for (var i = 0; i < pages; i++) b.AddPage(UglyToad.PdfPig.Content.PageSize.A4).AddText("page " + (i + 1), 12, new UglyToad.PdfPig.Core.PdfPoint(25, 700), font);
        return b.Build();
    }

    private static int? Pages(byte[] bytes) => SourceRules.CountPages(new MemoryStream(bytes), CancellationToken.None);

    private static string? Judge(byte[] bytes)
    {
        var head = bytes.AsSpan(0, Math.Min(bytes.Length, 512));
        var image = ImageHeader.Read(bytes);
        int? pages = head.StartsWith("%PDF-"u8) ? Pages(bytes) : null;
        return SourceRules.Refuse(head, bytes.Length, pages, image);
    }

    [Fact]
    public void A_picture_of_40_megapixels_stays_and_one_pixel_more_is_refused_from_its_header()
    {
        Assert.Null(Judge(Jpeg(8000, 5000)));
        Assert.Equal("receipts.too_large", Judge(Jpeg(8001, 5000)));
        Assert.Null(Judge(Png(4000, 10000)));
        Assert.Equal("receipts.too_large", Judge(Png(4001, 10000)));
        Assert.Null(Judge(WebpX(8000, 5000)));
        Assert.Equal("receipts.too_large", Judge(WebpX(8001, 5000)));
    }

    [Fact]
    public void The_header_readers_give_the_size_written_in_it()
    {
        Assert.Equal<(int, int)?>((1200, 3000), ImageHeader.Read(Jpeg(1200, 3000)));
        Assert.Equal<(int, int)?>((640, 480), ImageHeader.Read(Png(640, 480)));
        Assert.Equal<(int, int)?>((640, 480), ImageHeader.Read(WebpX(640, 480)));
        Assert.Null(ImageHeader.Read("not a picture at all"u8));
    }

    [Fact]
    public void A_heic_head_is_refused_in_words_and_never_taken_for_another_kind()
    {
        Assert.Equal("receipts.heic", Judge(Heic()));
        Assert.True(SourceRules.IsHeic([0, 0, 0, 0x18, .. "ftypheix"u8.ToArray()]));
        Assert.True(SourceRules.IsHeic([0, 0, 0, 0x18, .. "ftypmif1"u8.ToArray()]));
        Assert.False(SourceRules.IsHeic([0, 0, 0, 0x18, .. "ftypisom"u8.ToArray()]));
    }

    [Fact]
    public void A_pdf_of_10_pages_stays_and_one_of_11_is_refused()
    {
        Assert.Null(Judge(Pdf(10)));
        Assert.Equal("receipts.too_many_pages", Judge(Pdf(11)));
        Assert.Equal(1, Pages(Pdf(1)));
    }

    [Fact]
    public void Only_jpeg_png_webp_and_pdf_are_kinds_and_the_kind_is_the_first_bytes()
    {
        Assert.Equal("receipts.bad_kind", Judge("GIF89a......"u8.ToArray()));                        // a picture kind base knows, not ours
        Assert.Equal("receipts.bad_kind", Judge("<html><script>alert(1)</script>"u8.ToArray()));
        Assert.Equal("receipts.bad_kind", Judge("PK\x03\x04 zip"u8.ToArray()));
        Assert.Equal("receipts.bad_kind", Judge([0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0]));              // a JPEG that says no size
        Assert.Equal("receipts.bad_kind", Judge("%PDF-1.4\nno pages here"u8.ToArray()));
        Assert.Equal("receipts.bad_kind", SourceRules.Refuse([], 0, null, null));
    }

    [Fact]
    public void A_cancelled_count_stops_instead_of_reading_on()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => Base.Ocr.PdfPages.Count(new MemoryStream(Pdf(3)), cancelled.Token));
    }
}
