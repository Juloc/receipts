using Base.Core;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>"Von Hand": the receipt's own form, empty, with the cursor in "Laden". Nothing is stored before "Speichern" (a get writes nothing, and leaving the page leaves no receipt behind).</summary>
[Page("/r/new", "receipts.write", MaxBody = 512 * 1024)]
public sealed class ReceiptNewPage(CreateReceiptByHand create, TimeProvider clock) : Page
{
    private bool _posted;

    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        _posted = true;
        var result = await c.Run(create, ReceiptForm.Read(Guid.Empty, 0, form));
        return result.Ok ? PageResult.Redirect("/r/" + result.Value.ToString("D"), "hint.saved") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page)
    {
        var empty = new ReceiptView(Guid.Empty, 0, ReceiptStates.ToCheck, "receipt", "", null, null, "EUR", null, "", "manual", null, false, true, false, clock.GetUtcNow(), [], Sums.Of([], null, null, null, false, false), []);
        page.Title("receipts.new_title").Back("/");
        page.Add(new Form("/r/new", new El(Tag.Div, new Button("common.save") { Name = "act", Value = "save" }).Flag(Attr.Hidden),
            ReceiptForm.Fields(Form, empty, isNew: true, focus: !_posted)) { Id = ReceiptForm.Id });
        page.Add(new ActionBar(null, null, new Button("common.save", ButtonKind.Primary) { FormId = ReceiptForm.Id, Name = "act", Value = "save", IconName = Ic.Check }) { Pill = true });
    }
}
