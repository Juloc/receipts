using Base.Core;
using Base.Service;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>
/// Foto and Datei: the originals of one receipt that is being read. A file field in base's own <c>FileDrop</c> posts to base's upload door (<c>/files/upload</c>, owner key <c>receipt:id</c>, back to this page); on a phone the field opens the camera
/// (<c>capture</c>), on a wide screen it is the drop. Below, the strip of the originals in order ("Foto 1 von 3"), each with "nach vorn" and "löschen", and "Fertig" in the bar. A file that was not taken because its bytes are a source already is named,
/// with a link to the receipt that has it. Only the owner; the steps are the pages beside this one (<see cref="CaptureRemovePage"/>, <see cref="CaptureUpPage"/>, <see cref="CaptureDonePage"/>).
/// </summary>
[Page("/capture/{id:guid}", "receipts.write")]
public sealed class CapturePage(ReadCapture read) : Page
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
        if (_v.State != ReceiptStates.Reading) c.Redirect("/r/" + _v.Id.ToString("D"));
    }

    private sealed class Strip(CaptureView v) : IComponent
    {
        public void Write(ref Html h)
        {
            var n = v.Sources.Count;
            h.Open(Tag.Ul); h.Class("list"u8); h.Class("lines"u8); h.Class("card"u8);
            for (var i = 0; i < n; i++)
            {
                var s = v.Sources[i];
                h.Open(Tag.Li); h.Open(Tag.Div); h.Class("row"u8);
                h.Open(Tag.Span); h.Class("avatar"u8); h.Class("av-row"u8); h.Class("cat-9"u8); h.Class("cat-soft"u8); h.Set(Attr.AriaHidden, "true"); Icon.Write(ref h, s.MediaType == "application/pdf" ? "file" : Ic.Image); h.Close(Tag.Span);
                h.Open(Tag.Div); h.Class("g"u8); h.Open(Tag.Span); h.Class("rn"u8);
                if (s.MediaType == "application/pdf") h.Text(s.Name); else h.T("capture.photo_n", ("n", i + 1), ("m", n));
                h.Close(Tag.Span); h.Close(Tag.Div);
                if (i > 0) new PostButton($"/capture/{v.Id:D}/up", "capture.up") { Fields = [("s", s.Id.ToString("D"))] }.Write(ref h);
                new PostButton($"/capture/{v.Id:D}/remove", "capture.remove") { Fields = [("s", s.Id.ToString("D"))] }.Write(ref h);
                h.Close(Tag.Div); h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
        }
    }

    public override void Define(PageBody page)
    {
        var v = _v;
        page.Title(_file ? "capture.title_file" : "capture.title").Sub(_file ? "capture.sub_file" : "capture.sub");
        page.Back("/");
        var id = v.Id.ToString("D");
        var drop = new FileDrop("/files/upload", "file")
        {
            Accept = _file ? "image/jpeg,image/png,image/webp,application/pdf" : "image/jpeg,image/png,image/webp",
            Capture = _file ? null : "environment",
            HintKey = _file ? "capture.sub_file" : "capture.formats",
            TitleKey = _file ? "capture.drop_file" : "capture.drop_photo",
            SubmitKey = "capture.send",
            Hidden = [("owner", "receipt:" + id), ("return", "/capture/" + id + (_file ? "?m=file" : ""))],
        };
        page.Add(new Card(null, drop));
        if (v.Strays.Count > 0)
            page.Add(new Notice("warn", v.Strays.Select(s => (IComponent)new El(Tag.P, new Say("capture.same_file", ("name", s.Name)), s.Other is { } other && other != v.Id ? new El(Tag.A, new T("capture.same_file_open")).Set(Attr.Href, $"/r/{other:D}") : new Text(""))).ToArray()));
        if (v.Sources.Count > 0) page.Add(new El(Tag.Div, new El(Tag.H2, new T("capture.taken")).Class("section-title"), new Strip(v)).Class("stack"));
        var done = new Form($"/capture/{id}/done", new El(Tag.Div, new Button("capture.done")).Flag(Attr.Hidden)) { Id = "done-form" };
        page.Add(done);
        page.Add(new ActionBar(null, null, new Button("capture.done", ButtonKind.Primary) { FormId = "done-form", IconName = Ic.Check }) { Pill = true });
    }
}
