using Base.Core;
using Base.Service;
using Base.Web;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>Reads a receipt of the person again from its originals: it goes back to "reading" and the job <c>receipt.read</c> is queued. What the reading writes replaces the head and the lines; the undo brings the old ones back.</summary>
[Tool]
public sealed class RereadReceipt(TimeProvider clock, Jobs jobs) : Service<ReceiptAt, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<ReceiptAt> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var own = await AiCommon.OwnAtAsync(c.Tx, c.In.Id, c.In.Version, c.UserId, c.Ct);
        if (!own.Ok) return own.Error!;
        var snapshot = await AiUndoStore.SnapshotAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var before = await AiCommon.ShownAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var now = clock.GetUtcNow();
        var read = await ReceiptStore.RereadAsync(c.Tx, jobs, c.In.Id, own.Value, "ai", c.UserId, now, c.Ct);
        if (!read.Ok) return read.Error!;
        var version = read.Value;
        return await AiCommon.RecordAsync(c, c.In.Id, "reread", "reread_receipt", snapshot, before, version, now);
    }
}
