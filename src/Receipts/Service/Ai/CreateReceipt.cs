using Base.Accounts;
using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>A receipt the AI makes, head and lines at once. It waits in "to check"; its lines and shop are the AI's and teach nothing.</summary>
[Tool(Main = true)]
public sealed class CreateReceipt(TimeProvider clock, Zones zones) : Service<AiCreateReceipt, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<AiCreateReceipt> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var (lines, check) = AiCommon.Lines(c.In.Lines ?? []);
        if (!check.Ok) return check.Error!;
        var (clean, head) = ReceiptInput.Clean(new SaveReceiptInput(Guid.Empty, 0, c.In.Shop ?? "", c.In.Day ?? "", c.In.Time ?? "", c.In.Kind ?? "receipt", c.In.Payment ?? "", c.In.Currency ?? "EUR", c.In.Total ?? "", []));
        if (clean is null) return head.Error!;

        var (now, zone) = (clock.GetUtcNow(), zones.For(c.Caller));
        var id = await ReceiptWrite.CreateAsync(c.Tx, c.UserId, now, zone, c.Ct, "ai");
        var row = (await AiCommon.OwnAsync(c.Tx, id, c.UserId, c.Ct))!;
        var written = await ReceiptWrite.ApplyAsync(c.Tx, id, row, clean, AiLines.Origins([], lines), "ai", c.UserId, now, zone, c.Ct);
        return await AiCommon.RecordAsync(c, id, "create", "create_receipt", null, null, written.Version, now);
    }
}
