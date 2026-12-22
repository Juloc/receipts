using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Files;

namespace Receipts.Receipts;

/// <summary>
/// "Papierkorb leeren": every receipt of the person that is in the bin goes for good, with its learned signs (<see cref="ReceiptRemoval.RemoveAsync"/>), and then the bytes and rows of its files, which base's upkeep would else remove only when they are due.
/// It runs its own write (the bytes go after the commit).
/// </summary>
[NoTool("emptying the bin cannot be undone and is the person's own step")]
public sealed class EmptyBin(DataSources data, FileDisk disk, TimeProvider clock) : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Execute, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<None> c)
    {
        var files = new List<Guid>();
        int count;
        await using (var tx = await SqlTx.BeginAsync(data.Write, c.Ct))
        {
            var ids = await tx.QueryAsync("select id from receipts where user_id = $1 and deleted_at is not null for update", static r => r.GetGuid(0), c.Ct, c.UserId);
            count = ids.Count;
            foreach (var id in ids)
            {
                files.AddRange(await tx.QueryAsync("""
                    select f.id from files f where f.user_id = $2 and f.deleted_at is not null
                      and (f.owner_key = 'receipt:' || $1::text or exists (select 1 from receipt_sources s where s.receipt_id = $1 and s.user_id = $2 and s.file_id = f.id))
                    """, static r => r.GetGuid(0), c.Ct, id, c.UserId));
                await ReceiptRemoval.RemoveAsync(tx, id, c.UserId, clock.GetUtcNow(), c.Ct);
            }
            await tx.CommitAsync(c.Ct);
        }
        foreach (var file in files) disk.Delete(file);
        await FileStore.RemoveRowsAsync(data.Write, [.. files], c.Ct);
        if (count > 0) c.Wrote();
        return count;
    }
}
