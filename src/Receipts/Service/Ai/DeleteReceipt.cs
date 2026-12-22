using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The AI deletes a receipt of the person into the bin, 30 days; <c>restore_receipt</c> brings it back. Dangerous: it always asks.</summary>
[Tool]
public sealed class DeleteReceipt(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        if (await AiCommon.OwnAsync(c.Tx, c.In, c.UserId, c.Ct) is null) return Error.NotFound();
        var before = await AiCommon.ShownAsync(c.Tx, c.In, c.UserId, c.Ct);
        await ReceiptRemoval.ToBinAsync(c.Tx, c.In, c.UserId, "ai", clock.GetUtcNow(), c.Ct);
        c.Changed("delete", "receipt", c.In.ToString("D"), before, null);
        return new None();
    }
}
