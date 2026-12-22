using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// The person accepts the difference between the printed total and the lines as it stands now (R4): the difference and the fingerprint of the money are stored together, so the acceptance is valid only while the money stays as it is. The version
/// the person saw must still be current, so they accept the difference they looked at. A receipt without a difference has nothing to accept, and only a receipt in "to check" takes an acceptance.
/// </summary>
[NoTool("the AI accepts through accept_difference, which names the amount")]
public sealed class AcceptDifference(TimeProvider clock) : Service<ReceiptAt, int>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<ReceiptAt> c)
    {
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");
        return await ReceiptStore.AcceptAsync(c.Tx, c.In.Id, row, null, "person", c.UserId, clock.GetUtcNow(), c.Ct);
    }
}
