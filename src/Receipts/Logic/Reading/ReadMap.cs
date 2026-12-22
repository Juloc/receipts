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
    /// A recognised picture comes as pieces ("Zahnpasta" and "1,45 B" are two boxes), so its pieces are put together to printed lines first (<see cref="Rows"/>); digital text already is lines.
    /// The rung is <c>text</c> only when every source was digital text, else <c>ocr</c> (a picture was recognised: ARCHITECTURE section 3).
    /// </summary>
    public static (IReadOnlyList<ReadLine> Lines, string Rung) Join(IReadOnlyList<OcrResult> results)
    {
        var lines = new List<ReadLine>();
        var offset = 0;
        foreach (var r in results)
        {
            var read = r.Lines.Select(l => new ReadLine(l.Text, l.X0, l.Y0, l.X1, l.Y1, l.Confidence, l.Page + offset)).ToList();
            lines.AddRange(r.Engine == "pdf_text" ? read : Rows(read));
            offset += Math.Max(r.Pages, r.Lines.Count == 0 ? 0 : r.Lines.Max(l => l.Page));
        }
        return (lines, results.Count > 0 && results.All(r => r.Engine == "pdf_text") ? Rungs.Text : Rungs.Ocr);
    }

    /// <summary>
    /// The pieces of a picture as the printed lines they stand on, page after page, from top to bottom. The photo's turn is taken out first (<see cref="Slope"/>), else a price of a photo held askew would stand beside
    /// the name above or below it. Then, from left to right, a piece goes to the line whose right-most piece it follows at the same height (nearest, at most half a letter height away). A line's box holds its pieces, its
    /// certainty is the lowest of them.
    /// </summary>
    public static IReadOnlyList<ReadLine> Rows(IReadOnlyList<ReadLine> pieces)
    {
        var result = new List<ReadLine>(pieces.Count);
        foreach (var page in pieces.GroupBy(p => p.Page).OrderBy(g => g.Key))
        {
            var sorted = page.OrderBy(p => p.X0).ThenBy(p => p.Y0).ToArray();
            var slope = Slope(sorted);
            var rows = new List<List<ReadLine>>();
            foreach (var piece in sorted)
            {
                List<ReadLine>? best = null;
                var nearest = float.MaxValue;
                foreach (var row in rows)
                {
                    if (!Follows(row[^1], piece)) continue;
                    var away = Math.Abs(Level(piece, slope) - Level(row[^1], slope));
                    if (away <= Height(row[^1], piece) / 2 && away < nearest) (best, nearest) = (row, away);
                }
                if (best is null) rows.Add([piece]); else best.Add(piece);
            }
            result.AddRange(rows.OrderBy(r => Level(r[0], slope)).Select(Joined));
        }
        return result;
    }

    private const float MaxTurn = 5, TurnStep = 0.25f;       // degrees: more than that nobody holds a receipt by mistake, and a turn of a whole line's height could no longer be told apart

    /// <summary>The turn of the page as rise per pixel to the right: of the turns up to 5 degrees the one at which the pieces stand best beside each other; the smaller one when two are equally good.</summary>
    private static float Slope(ReadLine[] pieces)
    {
        var (best, least) = (0f, float.MaxValue);
        for (var turn = -MaxTurn; turn <= MaxTurn; turn += TurnStep)
        {
            var slope = MathF.Tan(turn * MathF.PI / 180);
            var cost = Math.Abs(turn) * 0.1f;
            for (var i = 0; i < pieces.Length; i++)
            {
                var off = float.MaxValue;
                for (var j = i + 1; j < pieces.Length; j++)
                    if (Follows(pieces[i], pieces[j])) off = Math.Min(off, Math.Min(Math.Abs(Level(pieces[j], slope) - Level(pieces[i], slope)), Height(pieces[i], pieces[j]) / 2));
                if (off < float.MaxValue) cost += off;
            }
            if (cost < least) (best, least) = (slope, cost);
        }
        return best;
    }

    private static float Height(ReadLine a, ReadLine b) => Math.Min(a.Y1 - a.Y0, b.Y1 - b.Y0);

    /// <summary>The height of a piece's middle once the turn is taken out.</summary>
    private static float Level(ReadLine p, float slope) => (p.Y0 + p.Y1) / 2 - slope * (p.X0 + p.X1) / 2;

    /// <summary>Whether <paramref name="next"/> begins where <paramref name="piece"/> ends or after it; boxes of one line touch a little, never more.</summary>
    private static bool Follows(ReadLine piece, ReadLine next) => next.X0 >= piece.X1 - Height(piece, next) / 2;

    private static ReadLine Joined(List<ReadLine> r) => r.Count == 1
        ? r[0]
        : new ReadLine(string.Join(' ', r.Select(p => p.Text.Trim())), r.Min(p => p.X0), r.Min(p => p.Y0), r.Max(p => p.X1), r.Max(p => p.Y1), r.Min(p => p.Confidence), r[0].Page);

    /// <summary>The raw lines as the json the run keeps (cleared after 90 days, R22).</summary>
    public static string LinesJson(IReadOnlyList<ReadLine> lines) =>
        JsonSerializer.Serialize(lines.Select(l => new { t = l.Text, x0 = l.X0, y0 = l.Y0, x1 = l.X1, y1 = l.Y1, c = l.Confidence, p = l.Page }));
}
