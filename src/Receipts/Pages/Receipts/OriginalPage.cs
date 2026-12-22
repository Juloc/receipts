using Base.Ui;

namespace Receipts.Receipts;

/// <summary>The original in the whole window (base's <c>DocView</c>, full): close leads back to the receipt, the download gives the file as it was uploaded (with several originals the receipt lists them). Without a picture there is nothing to show: the receipt's page.</summary>
[Budget(Calls = 2, Trips = 8)]
[Page("/r/{id:guid}/original", "receipts.read")]
public sealed class OriginalPage(ReadReceipt read, EnsurePagePictures pictures) : Page
{
    private ReceiptView _v = null!;

    public override async ValueTask Load(PageContext c)
    {
        if (await Pictures.Read(c, read, pictures, c.RouteGuid("id") ?? Guid.Empty) is not { } view) return;
        _v = view;
        if (Pictures.Of(view).Length == 0) c.Redirect("/r/" + view.Id.ToString("D"));
    }

    private sealed class View(ReceiptView v) : IComponent
    {
        public void Write(ref Html h)
        {
            var title = v.Shop.Length > 0 ? v.Shop : System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(h.Texts.Get("receipt.untitled")));
            new DocView("bon", title, Pictures.Of(v)) { Full = true, CloseHref = "/r/" + v.Id.ToString("D"), DownloadHref = v.Sources.Count == 1 ? $"/files/{v.Sources[0].FileId:D}" : null }.Write(ref h);
        }
    }

    public override void Define(PageBody page)
    {
        if (_v.Shop.Length > 0) page.TitleOf(_v.Shop); else page.Title("receipt.untitled");
        page.Back("/r/" + _v.Id.ToString("D")).Add(new View(_v));
    }
}
