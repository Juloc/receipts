using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The AI accepts the difference of a receipt of the person, naming the amount it saw.</summary>
[Tool]
public sealed class AcceptDifference(TimeProvider clock) : Service<AiAccept, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<AiAccept> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        if (Amounts.Parse(c.In.Difference) is not { } shown)
        {
            var v = new Validator();
            v.Fail("difference", Validator.NotValid);
            return v.Error!;
        }
        var own = await AiCommon.OwnAtAsync(c.Tx, c.In.Id, c.In.Version, c.UserId, c.Ct);
        if (!own.Ok) return own.Error!;

        var snapshot = await AiUndoStore.SnapshotAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var before = await AiCommon.ShownAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var now = clock.GetUtcNow();
        var version = await ReceiptStore.AcceptAsync(c.Tx, c.In.Id, own.Value, shown, "ai", c.UserId, now, c.Ct);
        if (!version.Ok) return version.Error!;
        return await AiCommon.RecordAsync(c, c.In.Id, "accept", "accept_difference", snapshot, before, version.Value, now);
    }
}
