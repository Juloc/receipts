using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// Saves the head and ALL lines of a receipt in one write. The form carries the version it was made from: a receipt that changed since is the error <c>receipt.changed</c> and nothing is written. The receipt is found and locked
/// through the caller (their own, or shared with the right to write); every statement then names the owner (DATA-03). A change that alters the fingerprint of the money (R12) takes back what depended on it: an accepted difference, and
/// a confirmation (the receipt is "to check" again); so does a save that leaves a reason other than a difference (no shop, no day, no total, no lines). A line of the form keeps the printed text, source line and item of the stored line of its row; it stays by whom it was written while kind, name, quantity, unit price and amount are all as they were, else it is <c>origin = 'person'</c> (what learning reads), except a line of the AI whose name stays, which stays the AI's. Returns the new version.
/// </summary>
[NoTool("the AI changes a receipt through change_receipt and change_receipt_lines")]
public sealed class SaveReceipt(TimeProvider clock, Zones zones) : Service<SaveReceiptInput, int>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<SaveReceiptInput> c)
    {
        // the version first: a stale form is refused as stale even when a field is wrong too, so mending the field never turns it into a save over the newer receipt
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        // a reading that is under way would write over the save, or be lost: nothing is written until it is done
        if (row.State == ReceiptStates.Reading && row.ReadDue) return Error.Conflict("receipt.being_read", "The receipt is being read.");
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");
        var (clean, check) = ReceiptInput.Clean(c.In);       // once: the wrong fields come back as the error of the save (FORM-02)
        if (clean is null) return check.Error!;

        // the form's row i is the i-th stored line (the version matched, so these are the lines the form was made from)
        var stored = await ReceiptWrite.FullLinesAsync(c.Tx, c.In.Id, row.Owner, c.Ct);
        var lines = clean.Lines.Select(l =>
        {
            var o = l.Index >= 0 && l.Index < stored.Count ? stored[l.Index] : null;
            var same = o is not null && o.Kind == l.Kind && o.Name == l.Name && o.Quantity == l.Quantity && o.UnitPrice == l.UnitPrice && o.Amount == l.Amount;
            // a name the AI wrote stays the AI's until the person changes the name itself, so it never teaches (R11)
            return new NewLine(l.Kind, l.Name, l.Quantity, l.UnitPrice, l.Amount, same ? o!.Origin : o is { Origin: "ai" } && o.Name == l.Name ? "ai" : "person") { Raw = o?.Raw, SourceIndex = o?.SourceIndex, ItemId = o?.ItemId };
        }).ToList();
        // changed by hand: a line that is not as it was (or one added or taken out), or a field of the head that differs from what stood there
        var (head, _) = ReceiptInput.Clean(await ReceiptWrite.HeadAsync(c.Tx, c.In.Id, row.Owner, c.Ct));
        var changed = head is null || head with { Lines = clean.Lines } != clean || lines.Count != stored.Count
            || lines.Where((l, i) => l.Kind != stored[i].Kind || l.Name != stored[i].Name || l.Quantity != stored[i].Quantity || l.UnitPrice != stored[i].UnitPrice || l.Amount != stored[i].Amount).Any();
        var written = await ReceiptWrite.ApplyAsync(c.Tx, c.In.Id, row, clean, lines, "person", c.UserId, clock.GetUtcNow(), zones.For(c.Caller), c.Ct);
        if (changed) await c.Tx.ExecAsync("update receipts set hand_changed = true where id = $1 and user_id = $2", c.Ct, c.In.Id, row.Owner);
        return written.Version;
    }
}
