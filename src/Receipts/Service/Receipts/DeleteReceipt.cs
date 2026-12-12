using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// Deletes a receipt of the person, for good: only the owner (a receipt shared with somebody is not theirs to delete). In ONE transaction the files of the receipt (the photos and files of slice 1b; none yet) go through the file store of the base,
/// so the bytes follow (R9), and then the receipt goes with its lines, sources, shares and booking links (they hang on it). Another person's receipt is "not found".
/// </summary>
[NoTool("deleting a receipt is the person's own step")]
public sealed class DeleteReceipt(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 for update", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        var files = await c.Tx.QueryAsync("select file_id from receipt_sources where receipt_id = $1 and user_id = $2", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        var now = clock.GetUtcNow();
        foreach (var file in files) await FileStore.DeleteAsync(c.Tx, c.UserId, file, now, c.Ct);
        await c.Tx.ExecAsync("delete from receipts where id = $1 and user_id = $2", c.Ct, c.In, c.UserId);
        return new None();
    }
}
