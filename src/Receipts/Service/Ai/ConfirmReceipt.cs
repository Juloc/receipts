using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The AI confirms a receipt of the person under the checks of the person's confirm. It is <c>confirmed_by = 'ai'</c> and teaches nothing (R11).</summary>
[Tool(Main = true)]
public sealed class ConfirmReceipt(TimeProvider clock) : Service<ReceiptAt, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<ReceiptAt> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var own = await AiCommon.OwnAtAsync(c.Tx, c.In.Id, c.In.Version, c.UserId, c.Ct);
        if (!own.Ok) return own.Error!;
        var row = own.Value;
        var ready = await ReceiptStore.ConfirmableAsync(c.Tx, c.In.Id, row, c.Ct);
        if (!ready.Ok) return ready.Error!;

        var snapshot = await AiUndoStore.SnapshotAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var before = await AiCommon.ShownAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var now = clock.GetUtcNow();
        var version = await ReceiptStore.ConfirmAsync(c.Tx, c.In.Id, row, ready.Value.Sums, ready.Value.Fingerprint, "ai", c.UserId, now, c.Ct);
        return await AiCommon.RecordAsync(c, c.In.Id, "confirm", "confirm_receipt", snapshot, before, version, now);
    }
}
