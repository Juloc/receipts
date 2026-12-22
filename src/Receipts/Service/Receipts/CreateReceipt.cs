using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>An empty receipt by hand: no shop, no day, no lines. It waits in "to check" with its reasons, and the person fills it in. Its sort day is today in the person's zone (LIST-01: the key is never null).</summary>
[NoTool("the AI makes receipts through create_receipt, with head and lines at once")]
public sealed class CreateReceipt(TimeProvider clock, Zones zones) : Service<None, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<Guid>> Run(Call<None> c) => await ReceiptWrite.CreateAsync(c.Tx, c.UserId, clock.GetUtcNow(), zones.For(c.Caller), c.Ct);
}
