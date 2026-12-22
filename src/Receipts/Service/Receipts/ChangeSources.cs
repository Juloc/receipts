using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>Takes one original off a receipt that is being read: the source row goes, its file goes to the bin (base's file store, R9), the others close the gap. Only the owner.</summary>
[NoTool("the originals are the person's own")]
public sealed class RemoveSource(TimeProvider clock) : Service<SourceAt, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<None>> Run(Call<SourceAt> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 and state = 'reading' and deleted_at is null for update", static r => r.GetGuid(0), c.Ct, c.In.Receipt, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        var found = await c.Tx.QueryAsync("select position, file_id from receipt_sources where id = $1 and receipt_id = $2 and user_id = $3", static r => (Position: (int)r.GetInt16(0), File: r.GetGuid(1)), c.Ct, c.In.Source, c.In.Receipt, c.UserId);
        if (found.Count != 1) return Error.NotFound();
        await c.Tx.ExecAsync("delete from receipt_sources where id = $1 and user_id = $2", c.Ct, c.In.Source, c.UserId);
        await FileStore.DeleteAsync(c.Tx, c.UserId, found[0].File, clock.GetUtcNow(), c.Ct);
        // the unique (receipt, position): move the later ones out of the way first, then down
        await c.Tx.ExecAsync("update receipt_sources set position = position + 1000 where receipt_id = $1 and user_id = $2 and position > $3", c.Ct, c.In.Receipt, c.UserId, found[0].Position);
        await c.Tx.ExecAsync("update receipt_sources set position = position - 1001 where receipt_id = $1 and user_id = $2 and position > 1000", c.Ct, c.In.Receipt, c.UserId);
        return new None();
    }
}

/// <summary>"Nach vorn": the original moves one place forward (it swaps with the one before it); the first one stays. Only the owner.</summary>
[NoTool("the originals are the person's own")]
public sealed class MoveSourceUp : Service<SourceAt, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<None>> Run(Call<SourceAt> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 and state = 'reading' and deleted_at is null for update", static r => r.GetGuid(0), c.Ct, c.In.Receipt, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        var found = await c.Tx.QueryAsync("select position from receipt_sources where id = $1 and receipt_id = $2 and user_id = $3", static r => (int)r.GetInt16(0), c.Ct, c.In.Source, c.In.Receipt, c.UserId);
        if (found.Count != 1) return Error.NotFound();
        var at = found[0];
        if (at == 0) return new None();
        await c.Tx.ExecAsync("update receipt_sources set position = 1000 where id = $1 and user_id = $2", c.Ct, c.In.Source, c.UserId);
        await c.Tx.ExecAsync("update receipt_sources set position = $3 where receipt_id = $1 and user_id = $2 and position = $4", c.Ct, c.In.Receipt, c.UserId, at, at - 1);
        await c.Tx.ExecAsync("update receipt_sources set position = $3 where id = $1 and user_id = $2", c.Ct, c.In.Source, c.UserId, at - 1);
        return new None();
    }
}
