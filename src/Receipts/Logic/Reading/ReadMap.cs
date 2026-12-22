using System.Text.Json;
using Base.Ocr;

namespace Receipts.Reading;

/// <summary>The codes a reading can end with when it fails (the words are the texts <c>reason.&lt;code&gt;</c>), and which of them no retry can mend.</summary>
public static class ReadFail
{
    public const string Unreadable = "ocr_unreadable", TooLarge = "ocr_too_large", TooManyPages = "ocr_too_many_pages", Timeout = "ocr_timeout", NoSource = "no_source", Failed = "read_failed";

    public static readonly string[] All = [Unreadable, TooLarge, TooManyPages, Timeout, NoSource, Failed];

    /// <summary>True for a code that the same file will give again: the job ends at once and does not wait for a second try.</summary>
    public static bool Final(string code) => code is Unreadable or TooLarge or TooManyPages or NoSource;
}

/// <summary>Pure: what the reader (base's <c>IOcr</c>) gave, as the parser's lines and the rung that read it.</summary>
public static class ReadMap
{
    /// <summary>
    /// The lines of all sources, in the order of the sources; the pages of a later source count on after those of the earlier one, so a page number is unique over the receipt and the order is the reading order.
    /// The rung is <c>text</c> only when every source was digital text, else <c>ocr</c> (a picture was recognised: ARCHITECTURE section 3).
    /// </summary>
    public static (IReadOnlyList<ReadLine> Lines, string Rung) Join(IReadOnlyList<OcrResult> results)
    {
        var lines = new List<ReadLine>();
        var offset = 0;
        foreach (var r in results)
        {
            foreach (var l in r.Lines) lines.Add(new ReadLine(l.Text, l.X0, l.Y0, l.X1, l.Y1, l.Confidence, l.Page + offset));
            offset += Math.Max(r.Pages, r.Lines.Count == 0 ? 0 : r.Lines.Max(l => l.Page));
        }
        return (lines, results.Count > 0 && results.All(r => r.Engine == "pdf_text") ? Rungs.Text : Rungs.Ocr);
    }

    /// <summary>The raw lines as the json the run keeps (cleared after 90 days, R22).</summary>
    public static string LinesJson(IReadOnlyList<ReadLine> lines) =>
        JsonSerializer.Serialize(lines.Select(l => new { t = l.Text, x0 = l.X0, y0 = l.Y0, x1 = l.X1, y1 = l.Y1, c = l.Confidence, p = l.Page }));
}
