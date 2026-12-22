using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>
/// Takes back the newest AI change of a receipt, only while nobody changed it since. It runs from the tool door, from base's "what my AI did" and from the button on the receipt page, so it needs no tool call; it only ever restores what was there.
/// </summary>
[Tool]
public sealed class UndoReceiptChange(TimeProvider clock) : Service<Guid, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<Guid> c)
    {
        if (await AiCommon.OwnAsync(c.Tx, c.In, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        var before = c.Recording ? await AiCommon.ShownAsync(c.Tx, c.In, c.UserId, c.Ct) : null;
        var version = await AiUndoStore.UndoAsync(c.Tx, c.In, row, clock.GetUtcNow(), c.Ct);
        if (!version.Ok) return version.Error!;
        var head = (await c.Tx.QueryAsync("select state, reasons, deleted_at is not null from receipts where id = $1 and user_id = $2",
            static r => (State: r.GetString(0), Reasons: r.GetFieldValue<string[]>(1), Binned: r.GetBoolean(2)), c.Ct, c.In, c.UserId))[0];
        if (c.Recording) c.Changed(head.Binned ? "delete" : "update", "receipt", c.In.ToString("D"), before, head.Binned ? null : await AiCommon.ShownAsync(c.Tx, c.In, c.UserId, c.Ct));
        return new ReceiptChanged(c.In, version.Value, head.Binned ? "deleted" : head.State, head.Reasons);
    }
}
