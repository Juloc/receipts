using Base.Core;
using Base.Service;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>
/// Foto and Datei: the originals of one receipt that is being read, in one step. A file field in base's own <c>FileDrop</c> posts to base's upload door (<c>/files/upload</c>, owner key <c>receipt:id</c>, back to this page); with script a chosen
/// file or photo is sent at once, without script the button "Hinzufügen" sends it. On a phone the field opens the camera (<c>capture</c>), on a wide screen it is the drop. The strip of the originals in order ("Foto 1 von 3", with a small picture),
/// each with "nach vorn" and "löschen", and "Lesen" in the bar. A file that was not taken because its bytes are a source already is named, with a link to the receipt that has it. Only the owner; the steps are the pages beside this one
/// (<see cref="CaptureRemovePage"/>, <see cref="CaptureUpPage"/>, <see cref="CaptureDonePage"/>).
/// </summary>
[Budget(Calls = 2, Trips = 8)]
[Page("/capture/{id:guid}", "receipts.write")]
public sealed class CapturePage(ReadCapture read, EnsurePagePictures pictures, AppId app) : Page
{
    private CaptureView _v = null!;
    private bool _file;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _v = result.Value;
        _file = c.Query("m") == "file";
        // a receipt that is no longer being read has nothing to capture: its page is the place
        if (_v.State != ReceiptStates.Reading) { c.Redirect("/r/" + _v.Id.ToString("D")); return; }
        // base's upload door says "Datei gespeichert" for every file it stored; when the only one was refused as the same, that word is taken back: the cookie goes and the page is asked again without it
        var hint = Cookies.HintName(app, c.Request.IsHttps);
        if (_v.Sources.Count == 0 && _v.Strays.Count > 0 && c.Request.Cookies.TryGetValue(hint, out var said) && HintCookie.Decode(said)?.Key == "files.saved")
        {
            c.Request.HttpContext.Response.Cookies.Append(hint, "", Cookies.Options(c.Request, TimeSpan.Zero));
            c.Redirect("/capture/" + _v.Id.ToString("D") + (_file ? "?m=file" : ""));
            return;
        }
        if (_v.Sources.Any(s => !_v.Pages.Any(p => p.Source == s.Id)) && await c.Run(pictures, _v.Id) is { Ok: true } made) _v = _v with { Pages = made.Value };
    }

    /// <summary>One original of the strip: its small picture, its place, "nach vorn" and "löschen".</summary>
    private IComponent Row(int i)
    {
        var v = _v;
        var s = v.Sources[i];
        var id = v.Id.ToString("D");
        var pdf = s.MediaType == "application/pdf";
        var drawn = v.Pages.FirstOrDefault(p => p.Source == s.Id && p.Width > 0);
        var lead = new Avatar { IconName = pdf ? "file" : Ic.Image, Square = true, Image = drawn is not null ? Pictures.Href(v.Id, drawn) : pdf ? null : $"/files/{s.FileId:D}?inline=1" };
        IComponent name = pdf ? new Text(s.Name) : new Say("capture.photo_n", ("n", (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)), ("m", v.Sources.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var ends = new List<IComponent>(2);
        if (i > 0) ends.Add(new PostButton($"/capture/{id}/up", "capture.up") { IconName = Ic.Up, IconOnly = true, Fields = [("s", s.Id.ToString("D"))] });
        ends.Add(new PostButton($"/capture/{id}/remove", "capture.remove") { IconName = Ic.Trash, IconOnly = true, Fields = [("s", s.Id.ToString("D"))] });
        return new ListRow(lead, name, null, [.. ends]);
    }

    public override void Define(PageBody page)
    {
        var v = _v;
        page.Title(_file ? "capture.title_file" : "capture.title").Sub(_file ? "capture.sub_file" : "capture.sub");
        page.Back("/");
        var id = v.Id.ToString("D");
        var more = v.Sources.Count > 0;
        var drop = new Card(null, new FileDrop("/files/upload", "file")
        {
            Accept = _file ? "image/jpeg,image/png,image/webp,application/pdf" : "image/jpeg,image/png,image/webp",
            Capture = _file ? null : "environment",
            HintKey = _file ? "capture.sub_file" : "capture.formats",
            TitleKey = more ? (_file ? "capture.more_file" : "capture.more_photo") : (_file ? "capture.drop_file" : "capture.drop_photo"),
            SubmitKey = "capture.send",
            SendOnChoose = true,
            Hidden = [("owner", "receipt:" + id), ("return", "/capture/" + id + (_file ? "?m=file" : ""))],
        });
        // a wide screen shows the originals beside the field for the next one, a phone one under the other
        if (more) page.Add(new MainSide([new Card("capture.taken", new RowList(Enumerable.Range(0, v.Sources.Count).Select(Row).ToArray()))], [drop]));
        else page.Add(drop);
        if (v.Strays.Count > 0)
            page.Add(new Notice("warn", v.Strays.Select(s => (IComponent)new El(Tag.P, new Say("capture.same_file", ("name", s.Name)), new Text(" "), s.Other is { } other && other != v.Id ? new El(Tag.A, new T("capture.same_file_open")).Set(Attr.Href, $"/r/{other:D}") : new Text(""))).ToArray()));
        if (!more) return;
        page.Add(new Form($"/capture/{id}/done", new El(Tag.Div, new Button("capture.read")).Flag(Attr.Hidden)) { Id = "done-form" });
        page.Add(new ActionBar(null, null, new Button("capture.read", ButtonKind.Primary) { FormId = "done-form", IconName = Ic.Check }) { Pill = true });
    }
}
