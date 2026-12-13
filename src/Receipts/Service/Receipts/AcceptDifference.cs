using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// The person accepts the difference between the printed total and the lines as it stands now (R4): the difference and the fingerprint of the money are stored together, so the acceptance is valid only while the money stays as it is. The version
/// the person saw must still be current, so they accept the difference they looked at. A receipt without a difference has nothing to accept, and only a receipt in "to check" takes an acceptance.
/// </summary>
[NoTool("accepting a difference is the person's own judgement")]
public sealed class AcceptDifference(TimeProvider clock) : Service<ReceiptAt, int>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<ReceiptAt> c)
    {
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");
        if (row.State != ReceiptStates.ToCheck) return Error.Conflict("receipt.not_to_check", "A difference is accepted only on a receipt that is to be checked.");
        var (sums, print) = ReceiptStore.Weigh(row, await ReceiptStore.LinesAsync(c.Tx, c.In.Id, row.Owner, c.Ct));
        if (!sums.Reasons.Contains(Reason.SumDiffers) || sums.Difference is not { } difference) return Error.Conflict("receipt.no_difference", "There is no difference to accept.");
        var version = row.Version + 1;
        await c.Tx.ExecAsync("update receipts set accepted_difference = $3, fingerprint = $4, version = $5, updated_at = $6 where id = $1 and user_id = $2", c.Ct, c.In.Id, row.Owner, difference, print, version, clock.GetUtcNow());
        return version;
    }
}
