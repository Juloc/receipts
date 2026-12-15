using Base.Ui;

namespace Receipts.Receipts;

/// <summary>"Foto" and "Datei" of the list post here: an empty receipt that is being read is made and the person lands on its capture page. It takes no get (a get writes nothing). The field <c>m</c> is <c>file</c> for "Datei", else a photo.</summary>
[Page("/new/upload", "receipts.write", PostOnly = true, MaxBody = 4096)]
public sealed class NewUploadPage(StartUpload start) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var file = form.Get("m") == "file";
        var result = await c.Run(start, file ? "upload" : "photo");
        return result.Ok ? PageResult.Redirect("/capture/" + result.Value.ToString("D") + (file ? "?m=file" : "")) : PageResult.From(result.Error!);
    }
}
