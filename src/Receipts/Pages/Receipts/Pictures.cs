using Base.Ui;

namespace Receipts.Receipts;

/// <summary>What the pages of a receipt do with its page pictures: read the receipt and, when an original has none yet, make them at this first look; and the addresses of the guarded door they are read through.</summary>
internal static class Pictures
{
    /// <summary>The receipt with its page pictures, or null when the page has already answered (not found, not allowed).</summary>
    public static async ValueTask<ReceiptView?> Read(PageContext c, ReadReceipt read, EnsurePagePictures ensure, Guid id)
    {
        var result = await c.Run(read, id);
        if (!result.Ok) { c.Fail(result.Error!); return null; }
        var v = result.Value;
        if (v.Sources.All(s => v.Pages.Any(p => p.Source == s.Id))) return v;
        var made = await c.Run(ensure, id);
        return made.Ok ? v with { Pages = made.Value } : v;
    }

    public static string Href(Guid receipt, PagePictureRow p) => $"/r/{receipt:D}/page/{p.Source:D}/{p.Page}";

    /// <summary>The pages the document view shows: every drawn one, at most what it takes.</summary>
    public static DocPage[] Of(ReceiptView v) => [.. v.Pages.Where(p => p.Width > 0).Take(DocView.MaxPages).Select(p => new DocPage(Href(v.Id, p), p.Width, p.Height))];
}
