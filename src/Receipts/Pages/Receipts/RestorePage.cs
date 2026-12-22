using Base.Ui;

namespace Receipts.Receipts;

/// <summary>"Rückgängig" of the notice after a delete, and "Zurückholen" of the bin: the receipt comes back. It takes no get. The field <c>to</c> is <c>bin</c> for the bin, else the list.</summary>
[Page("/r/{id:guid}/restore", "receipts.write", PostOnly = true, MaxBody = 4096)]
public sealed class RestorePage(RestoreOwnReceipt restore) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(restore, c.RouteGuid("id") ?? Guid.Empty);
        return result.Ok ? PageResult.Redirect(form.Get("to") == "bin" ? "/bin" : "/", "hint.restored") : PageResult.From(result.Error!);
    }
}
