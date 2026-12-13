using Base.Web.Files;

namespace Receipts.Receipts;

/// <summary>
/// What a stored original may be (ARCHITECTURE 1, untrusted bytes), as pure rules: the kind comes from the first bytes only (base's <see cref="FileKinds.Sniff"/>), HEIC is refused in words, a picture of more than 40 megapixels is refused from its
/// header before anything decodes it, a PDF has at most 10 pages. The readers of the header and of the pages are <see cref="ImageHeader"/> and <see cref="Base.Ocr.PdfPages"/>; this class only judges what they found.
/// </summary>
public static class SourceRules
{
    public const long MaxPixels = 40_000_000;
    public const int MaxPdfPages = 10;

    public const string Heic = "receipts.heic", TooLarge = "receipts.too_large", TooManyPages = "receipts.too_many_pages", BadKind = "receipts.bad_kind";

    /// <summary>The pages of a PDF by base's counter (<see cref="Base.Ocr.PdfPages"/>), asked with the limit: a PDF over it gives <c>MaxPdfPages + 1</c>; null when the PDF cannot be read at all.</summary>
    public static int? CountPages(Stream pdf, CancellationToken ct)
    {
        var r = Base.Ocr.PdfPages.Count(pdf, ct, MaxPdfPages);
        return r.Error is null ? r.Value : r.Error.Code == "ocr_too_many_pages" ? MaxPdfPages + 1 : null;
    }

    /// <summary>True for the head of a HEIC or HEIF picture (a phone's own format): the box <c>ftyp</c> with the brand <c>heic</c>, <c>heix</c> or <c>mif1</c>.</summary>
    public static bool IsHeic(ReadOnlySpan<byte> head) =>
        head.Length >= 12 && head.Slice(4, 4).SequenceEqual("ftyp"u8) && (head.Slice(8, 4).SequenceEqual("heic"u8) || head.Slice(8, 4).SequenceEqual("heix"u8) || head.Slice(8, 4).SequenceEqual("mif1"u8));

    /// <summary>The code of the refusal, or null when the file may stay. <paramref name="pdfPages"/> and <paramref name="imageSize"/> are what the readers found (null: not found, which is a refusal for a file of that kind).</summary>
    public static string? Refuse(ReadOnlySpan<byte> head, long size, int? pdfPages, (int W, int H)? imageSize)
    {
        if (size < 1) return BadKind;
        if (IsHeic(head)) return Heic;
        switch (FileKinds.Sniff(head))
        {
            case "image/jpeg" or "image/png" or "image/webp":
                if (imageSize is not { } s || s.W < 1 || s.H < 1) return BadKind;
                return (long)s.W * s.H > MaxPixels ? TooLarge : null;
            case "application/pdf":
                if (pdfPages is not { } pages || pages < 1) return BadKind;
                return pages > MaxPdfPages ? TooManyPages : null;
            default:
                return BadKind;
        }
    }
}

/// <summary>The width and height of a JPEG, PNG or WebP read from the header alone (no decoding, no package): null when the bytes do not say.</summary>
public static class ImageHeader
{
    /// <summary>How much of the file the readers need to look at: a JPEG may hold a long EXIF block before its frame header.</summary>
    public const int ReadBytes = 1024 * 1024;

    public static (int W, int H)? Read(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 24 && b[0] == 0x89 && b[1] == 0x50 && b.Slice(12, 4).SequenceEqual("IHDR"u8)) return (BigEndian32(b, 16), BigEndian32(b, 20)) is (var w and > 0 and < int.MaxValue, var h and > 0 and < int.MaxValue) ? (w, h) : null;
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8)) return WebP(b);
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8) return Jpeg(b);
        return null;
    }

    private static int BigEndian32(ReadOnlySpan<byte> b, int at) => (int)((uint)b[at] << 24 | (uint)b[at + 1] << 16 | (uint)b[at + 2] << 8 | b[at + 3]) is var v && v > 0 ? v : -1;

    private static (int, int)? Jpeg(ReadOnlySpan<byte> b)
    {
        var i = 2;
        while (i + 4 <= b.Length)
        {
            if (b[i] != 0xFF) { i++; continue; }
            var marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; }
            if (marker is 0x01 or (>= 0xD0 and <= 0xD9)) { i += 2; continue; }
            var length = b[i + 2] << 8 | b[i + 3];
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (i + 9 > b.Length) return null;
                var h = b[i + 5] << 8 | b[i + 6];
                var w = b[i + 7] << 8 | b[i + 8];
                return w > 0 && h > 0 ? (w, h) : null;
            }
            if (length < 2) return null;
            i += 2 + length;
        }
        return null;
    }

    private static (int, int)? WebP(ReadOnlySpan<byte> b)
    {
        if (b.Length < 30) return null;
        var kind = b.Slice(12, 4);
        if (kind.SequenceEqual("VP8 "u8))
            return b[23] == 0x9D && b[24] == 0x01 && b[25] == 0x2A ? ((b[26] | b[27] << 8) & 0x3FFF, (b[28] | b[29] << 8) & 0x3FFF) : null;
        if (kind.SequenceEqual("VP8L"u8))
            return b[20] == 0x2F ? (1 + (b[21] | (b[22] & 0x3F) << 8), 1 + ((b[22] >> 6) | b[23] << 2 | (b[24] & 0x0F) << 10)) : null;
        if (kind.SequenceEqual("VP8X"u8))
            return (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16));
        return null;
    }
}
