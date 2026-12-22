using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>
/// Takes back one AI change, named by its id: only the newest open one of its receipt, and only while nobody changed the receipt since. It runs from the tool door and from base's "what my AI did" (which hands it the id the write answered), so it needs no tool call;
/// it only ever restores what was there. A refusal rolls the whole call back, so base does not mark the line as undone.
/// </summary>
[Tool]
public sealed class UndoReceiptChange(TimeProvider clock) : Service<Guid, ReceiptNow>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<ReceiptNow>> Run(Call<Guid> c)
    {
        var of = (await c.Tx.QueryAsync("select receipt_id from receipt_ai_changes where id = $1 and user_id = $2", static r => r.GetGuid(0), c.Ct, c.In, c.UserId)).FirstOrDefault();
        var before = c.Recording && await AiCommon.OwnAsync(c.Tx, of, c.UserId, c.Ct) is not null ? await AiCommon.ShownAsync(c.Tx, of, c.UserId, c.Ct) : null;
        var done = await AiUndoStore.UndoAsync(c.Tx, c.In, c.UserId, null, null, "ai", clock.GetUtcNow(), c.Ct);
        if (!done.Ok) return done.Error!;
        var (receipt, version) = done.Value;
        var head = (await c.Tx.QueryAsync("select state, reasons, deleted_at is not null from receipts where id = $1 and user_id = $2",
            static r => (State: r.GetString(0), Reasons: r.GetFieldValue<string[]>(1), Binned: r.GetBoolean(2)), c.Ct, receipt, c.UserId))[0];
        if (c.Recording) c.Changed(head.Binned ? "delete" : "update", "receipt", receipt.ToString("D"), before, head.Binned ? null : await AiCommon.ShownAsync(c.Tx, receipt, c.UserId, c.Ct));
        return new ReceiptNow(receipt, version, head.Binned ? "deleted" : head.State, head.Reasons);
    }
}
