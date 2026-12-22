using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>A receipt, the AI change its page showed and the version the page showed.</summary>
public sealed record ShownAiChange(Guid Receipt, Guid Change, int Version);

/// <summary>"Rückgängig" on the receipt page: exactly the change the page showed, and only while the receipt is still as the page showed it. Returns whether the receipt went to the bin (the AI had made it).</summary>
[NoTool("the button of the receipt page; the AI undoes through undo_receipt_change")]
public sealed class UndoShownAiChange(TimeProvider clock) : Service<ShownAiChange, bool>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<bool>> Run(Call<ShownAiChange> c)
    {
        var done = await AiUndoStore.UndoAsync(c.Tx, c.In.Change, c.UserId, c.In.Receipt, c.In.Version, "person", clock.GetUtcNow(), c.Ct);
        if (!done.Ok) return done.Error!;
        return (await c.Tx.QueryAsync("select 1 from receipts where id = $1 and user_id = $2 and deleted_at is not null", static r => r.GetInt32(0), c.Ct, c.In.Receipt, c.UserId)).Count > 0;
    }
}
