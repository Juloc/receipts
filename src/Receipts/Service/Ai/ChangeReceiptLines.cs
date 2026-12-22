using Base.Accounts;
using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>Replaces ALL lines of a receipt of the person that is to check or confirmed, as the form's save does; the head stays. A line that is as it was keeps who wrote it, every other one is the AI's.</summary>
[Tool(Main = true)]
public sealed class ChangeReceiptLines(TimeProvider clock, Zones zones) : Service<AiLinesChange, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<AiLinesChange> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var (lines, check) = AiCommon.Lines(c.In.Lines);
        if (!check.Ok) return check.Error!;
        var own = await AiCommon.OwnAtAsync(c.Tx, c.In.Id, c.In.Version, c.UserId, c.Ct);
        if (!own.Ok) return own.Error!;
        var row = own.Value;
        if (AiCommon.Editable(row) is { } state) return state;
        var (head, bad) = ReceiptInput.Clean(await ReceiptWrite.HeadAsync(c.Tx, c.In.Id, c.UserId, c.Ct));
        if (head is null) return bad.Error!;

        var snapshot = await AiUndoStore.SnapshotAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var before = await AiCommon.ShownAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var stored = await ReceiptWrite.FullLinesAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var now = clock.GetUtcNow();
        var written = await ReceiptWrite.ApplyAsync(c.Tx, c.In.Id, row, head, AiLines.Origins(stored, lines), "ai", c.UserId, now, zones.For(c.Caller), c.Ct);
        return await AiCommon.RecordAsync(c, c.In.Id, "lines", "change_receipt_lines", snapshot, before, written.Version, now);
    }
}
