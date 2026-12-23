using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// The first "Speichern" of a receipt by hand: it is made and filled in one write, so nothing is stored before. It waits in "to check" with the reasons of what it still lacks; without a day its sort day is today in the person's zone (LIST-01: the key is never null). The input's id and version are not read.
/// </summary>
[NoTool("the AI makes receipts through create_receipt, with head and lines at once")]
public sealed class CreateReceiptByHand(TimeProvider clock, Zones zones) : Service<SaveReceiptInput, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<Guid>> Run(Call<SaveReceiptInput> c)
    {
        var (clean, check) = ReceiptInput.Clean(c.In);
        if (clean is null) return check.Error!;
        var now = clock.GetUtcNow();
        var zone = zones.For(c.Caller);
        var id = await ReceiptWrite.CreateAsync(c.Tx, c.UserId, now, zone, c.Ct);
        var row = (await ReceiptStore.LockAsync(c.Tx, id, c.UserId, c.Ct))!;
        var lines = clean.Lines.Select(l => new NewLine(l.Kind, l.Name, l.Quantity, l.UnitPrice, l.Amount, "person")).ToList();
        await ReceiptWrite.ApplyAsync(c.Tx, id, row, clean, lines, "person", c.UserId, now, zone, c.Ct);
        await c.Tx.ExecAsync("update receipts set hand_changed = true where id = $1 and user_id = $2", c.Ct, id, c.UserId);
        return id;
    }
}
