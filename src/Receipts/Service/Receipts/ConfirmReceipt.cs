using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// The person confirms a receipt. Under <c>select ... for update</c> of the receipt the sums are made again from the stored lines: while a reason other than a difference stands (no total, no lines, no shop, no day) it is refused; a receipt that is confirmed already is refused too (its confirmer and time stay); a difference passes only when the person
/// accepted exactly this difference and the money is still the money they accepted (R4). Then the receipt is "confirmed" by the person, with the fingerprint of the money.
/// </summary>
[NoTool("the AI confirms through confirm_receipt, which teaches nothing")]
public sealed class ConfirmReceipt(TimeProvider clock) : Service<ReceiptAt, int>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<ReceiptAt> c)
    {
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");
        var ready = await ReceiptStore.ConfirmableAsync(c.Tx, c.In.Id, row, c.Ct);
        if (!ready.Ok) return ready.Error!;
        var (sums, print) = ready.Value;
        return await ReceiptStore.ConfirmAsync(c.Tx, c.In.Id, row, sums, print, "person", c.UserId, clock.GetUtcNow(), c.Ct);
    }
}
