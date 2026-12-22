using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// Deletes a receipt of the person, for good: only the owner (a receipt shared with somebody is not theirs to delete), in ONE transaction through <see cref="ReceiptRemoval.RemoveAsync"/>. Another person's receipt, or one in the bin, is "not found".
/// </summary>
[NoTool("the AI deletes through delete_receipt, which goes to the bin")]
public sealed class DeleteReceipt(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 and deleted_at is null for update", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        await ReceiptRemoval.RemoveAsync(c.Tx, c.In, c.UserId, clock.GetUtcNow(), c.Ct);
        return new None();
    }
}
