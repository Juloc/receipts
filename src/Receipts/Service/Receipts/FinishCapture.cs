using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web.Files;

namespace Receipts.Receipts;

/// <summary>
/// "Fertig": the owner says the originals of a receipt are all in. Under the lock of the receipt every source is judged by its bytes (<see cref="SourceCheck"/>, <see cref="SourceRules"/>, one cancel of 60 s for all); a refused source is taken out and its file
/// goes to the bin, and the first refusal is named. The files put on the receipt that did not become a source (the same bytes were there) go to the bin too. The receipt stays "reading". Only the owner, only a receipt that is being read.
/// </summary>
[NoTool("finishing a capture is the person's own step")]
public sealed class FinishCapture(FileDisk disk, TimeProvider clock) : Service<Guid, FinishResult>
{
    public const int Seconds = 60;

    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<FinishResult>> Run(Call<Guid> c)
    {
        var owned = await c.Tx.QueryAsync("select id from receipts where id = $1 and user_id = $2 and state = 'reading' for update", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        if (owned.Count != 1) return Error.NotFound();
        var sources = await c.Tx.QueryAsync("select id, file_id from receipt_sources where receipt_id = $1 and user_id = $2 order by position", static r => (Id: r.GetGuid(0), File: r.GetGuid(1)), c.Ct, c.In, c.UserId);
        var now = clock.GetUtcNow();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(c.Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(Seconds));
        string? refused = null;
        var kept = 0;
        foreach (var (id, file) in sources)
        {
            string? code;
            try { code = SourceCheck.Judge(disk, file, limit.Token); }
            catch (OperationCanceledException) when (!c.Ct.IsCancellationRequested) { code = SourceRules.BadKind; }
            if (code is null) { kept++; continue; }
            refused ??= code;
            await c.Tx.ExecAsync("delete from receipt_sources where id = $1 and user_id = $2", c.Ct, id, c.UserId);
            await FileStore.DeleteAsync(c.Tx, c.UserId, file, now, c.Ct);
        }
        var strays = await c.Tx.QueryAsync("""
            select f.id from files f where f.user_id = $2 and f.owner_key = 'receipt:' || $1::text and f.deleted_at is null and not exists (select 1 from receipt_sources s where s.file_id = f.id)
            """, static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        foreach (var stray in strays) await FileStore.DeleteAsync(c.Tx, c.UserId, stray, now, c.Ct);
        // M2: enqueue the first reading job here (only when kept > 0)
        return new FinishResult(kept, refused);
    }
}
