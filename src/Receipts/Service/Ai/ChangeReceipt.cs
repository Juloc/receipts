using Base.Accounts;
using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>Changes the head of a receipt of the person as a save does; a field that is left out stays. A shop the AI names is the AI's and teaches nothing.</summary>
[Tool]
public sealed class ChangeReceipt(TimeProvider clock, Zones zones) : Service<AiHeadChange, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<AiHeadChange> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var own = await AiCommon.OwnAtAsync(c.Tx, c.In.Id, c.In.Version, c.UserId, c.Ct);
        if (!own.Ok) return own.Error!;
        var row = own.Value;
        if (AiCommon.Editable(row) is { } state) return state;
        var was = await ReceiptWrite.HeadAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var (clean, check) = ReceiptInput.Clean(was with
        {
            Shop = c.In.Shop ?? was.Shop, Day = c.In.Day ?? was.Day, Time = c.In.Time ?? was.Time, Kind = c.In.Kind ?? was.Kind,
            Payment = c.In.Payment ?? was.Payment, Currency = c.In.Currency ?? was.Currency, Total = c.In.Total ?? was.Total,
        });
        if (clean is null) return check.Error!;

        var snapshot = await AiUndoStore.SnapshotAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var before = await AiCommon.ShownAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var now = clock.GetUtcNow();
        var written = await ReceiptWrite.ApplyAsync(c.Tx, c.In.Id, row, clean, null, "ai", c.UserId, now, zones.For(c.Caller), c.Ct);
        return await AiCommon.RecordAsync(c, c.In.Id, "head", "change_receipt", snapshot, before, written.Version, now);
    }
}
