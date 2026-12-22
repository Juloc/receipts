using Base.Core;
using Base.Service;
using Base.Web;

namespace Receipts.Receipts;

/// <summary>"Nochmal lesen" of the person: the originals are read again and what the reading writes replaces the head and the lines. Only the owner, only with the version they saw and only a receipt that has an original.</summary>
[NoTool("the AI reads again through reread_receipt, which keeps an undo")]
public sealed class RereadOwnReceipt(TimeProvider clock, Jobs jobs) : Service<ReceiptAt, int>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<ReceiptAt> c)
    {
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row || row.Owner != c.UserId) return Error.NotFound();
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");
        return await ReceiptStore.RereadAsync(c.Tx, jobs, c.In.Id, row, "person", c.UserId, clock.GetUtcNow(), c.Ct);
    }
}
