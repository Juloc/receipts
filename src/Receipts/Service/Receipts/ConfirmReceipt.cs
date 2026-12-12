using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// The person confirms a receipt. Under <c>select ... for update</c> of the receipt the sums are made again from the stored lines: while a reason other than a difference stands (no total, no lines, no shop, no day) it is refused; a difference passes only when the person
/// accepted exactly this difference and the money is still the money they accepted (R4). Then the receipt is "confirmed" by the person, with the fingerprint of the money.
/// </summary>
[NoTool("confirming is the person's own step; an AI never confirms for them")]
public sealed class ConfirmReceipt(TimeProvider clock) : Service<ReceiptAt, int>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<ReceiptAt> c)
    {
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");
        if (row.State is ReceiptStates.Reading or ReceiptStates.Failed) return Error.Conflict("receipt.not_ready", "The receipt cannot be confirmed yet.");
        var (sums, print) = ReceiptStore.Weigh(row, await ReceiptStore.LinesAsync(c.Tx, c.In.Id, row.Owner, c.Ct));
        if (sums.Reasons.Any(r => r != Reason.SumDiffers)) return Error.Conflict("receipt.not_ready", "The receipt cannot be confirmed yet.");
        if (sums.Reasons.Contains(Reason.SumDiffers) && !ReceiptStore.Accepted(row, sums, print)) return Error.Conflict("receipt.difference_open", "The difference is not accepted.");
        var version = row.Version + 1;
        var now = clock.GetUtcNow();
        await c.Tx.ExecAsync("""
            update receipts set state = 'confirmed', confirmed_by = 'person', confirmed_at = $3, fingerprint = $4, reasons = $5, version = $6, updated_at = $3
            where id = $1 and user_id = $2
            """, c.Ct, c.In.Id, row.Owner, now, print, sums.Reasons.ToArray(), version);
        return version;
    }
}
