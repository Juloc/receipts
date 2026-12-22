using Base.Core;
using Base.Service;
using Base.Web;

namespace Receipts.Receipts;

/// <summary>
/// "Löschen" of the person: the receipt goes to the bin (30 days), without a question, with "Rückgängig" in the notice. Only the owner (a receipt shared with somebody is not theirs to delete), in ONE transaction through <see cref="ReceiptRemoval.ToBinAsync"/>.
/// Another person's receipt, or one in the bin already, is "not found".
/// </summary>
[NoTool("the AI deletes through delete_receipt, which says it was the AI")]
public sealed class DeleteReceipt(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 and deleted_at is null for update", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        await ReceiptRemoval.ToBinAsync(c.Tx, c.In, c.UserId, "person", clock.GetUtcNow(), c.Ct);
        return new None();
    }
}

/// <summary>Takes a receipt of the person out of the bin within 30 days, exactly as it was (the Undo of the notice and "Zurückholen" of the bin).</summary>
[NoTool("the AI restores through restore_receipt")]
public sealed class RestoreOwnReceipt(TimeProvider clock, Jobs jobs) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<None>> Run(Call<Guid> c) =>
        await ReceiptRemoval.FromBinAsync(c.Tx, jobs, c.In, c.UserId, clock.GetUtcNow(), c.Ct) ? new None() : Error.NotFound();
}
