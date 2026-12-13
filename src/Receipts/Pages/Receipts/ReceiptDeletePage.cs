using Base.Ui;

namespace Receipts.Receipts;

/// <summary>
/// The question before a receipt is deleted for good (DIALOG-01): the button names the action, cancel leads back to the receipt. The receipt is read for the person, so another person's receipt is 404 here and for the post; the delete itself
/// is the owner's alone.
/// </summary>
[Page("/r/{id:guid}/delete", "receipts.write", MaxBody = 4096)]
public sealed class ReceiptDeletePage(ReadReceipt read, DeleteReceipt delete) : Page
{
    private ReceiptView? _receipt;

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        // the delete is the owner's alone: a receipt shared with the person is not theirs to delete, and its dialog is 404 for them
        if (result.Value.Shared) { c.Fail(Base.Core.Error.NotFound()); return; }
        _receipt = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(delete, c.RouteGuid("id") ?? Guid.Empty);
        return result.Ok ? PageResult.Redirect("/", "hint.deleted") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var r = _receipt!;
        var name = r.Shop.Length > 0 ? r.Shop : r.Day?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "–";
        page.Title("receipts.title").AddDialog(new Confirm("receipt.delete_title", "receipt.delete_text", null, null, "common.delete", $"/r/{r.Id}/delete", $"/r/{r.Id}") { IconName = Ic.Trash, TitleValues = [("title", name)] });
    }
}
