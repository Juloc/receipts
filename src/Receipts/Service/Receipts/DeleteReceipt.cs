using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// Deletes a receipt of the person, for good: only the owner (a receipt shared with somebody is not theirs to delete). In ONE transaction the files of the receipt (its photos and files, and any put on it) go through the file store of the base,
/// so the bytes follow (R9), the signs learned from the receipt go, and then the receipt goes with its lines, sources, shares and booking links (they hang on it). Another person's receipt is "not found".
/// </summary>
[NoTool("deleting a receipt is the person's own step")]
public sealed class DeleteReceipt(TimeProvider clock) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 for update", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        // the sources, and the files put on the receipt that did not become a source (the same bytes were there): every file with its key goes to the bin
        var files = await c.Tx.QueryAsync("""
            select file_id from receipt_sources where receipt_id = $1 and user_id = $2
            union select id from files where user_id = $2 and owner_key = 'receipt:' || $1::text and deleted_at is null
            """, static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        var now = clock.GetUtcNow();
        foreach (var file in files) await FileStore.DeleteAsync(c.Tx, c.UserId, file, now, c.Ct);
        // the signs learned from this receipt go with it (001); fixes are counted over many receipts and stay
        await c.Tx.ExecAsync("delete from shop_signs where source_receipt = $1 and user_id = $2", c.Ct, c.In, c.UserId);
        await c.Tx.ExecAsync("delete from receipts where id = $1 and user_id = $2", c.Ct, c.In, c.UserId);
        return new None();
    }
}
