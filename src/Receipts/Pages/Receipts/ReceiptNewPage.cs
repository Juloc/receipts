using Base.Ui;

namespace Receipts.Receipts;

/// <summary>"Von Hand": the question before an empty receipt is made (DIALOG-01). The button makes it and leads to its page; cancel leads back to the list. A get writes nothing.</summary>
[Page("/r/new", "receipts.write", MaxBody = 4096)]
public sealed class ReceiptNewPage(CreateReceipt create) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(create, default);
        return result.Ok ? PageResult.Redirect("/r/" + result.Value.ToString("D")) : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("receipts.new_title").AddDialog(new Confirm("receipts.new_title", "receipts.new_text", null, null, "receipts.new_confirm", "/r/new", "/", danger: false) { IconName = Ic.Plus });
}
