using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web;
using Base.Web.Files;
using Receipts.Reading;

namespace Receipts.Receipts;

/// <summary>
/// "Fertig": the owner says the originals of a receipt are all in. Under the lock of the receipt every source is judged by its bytes (<see cref="SourceCheck"/>, <see cref="SourceRules"/>, one cancel of 60 s for all); a refused source is taken out and its file
/// goes to the bin, and the first refusal is named. The files put on the receipt that did not become a source (the same bytes were there) go to the bin too. The receipt stays "reading" and, when an original is left, its reading is queued in the same write. Only the owner, only a receipt that is being read.
/// </summary>
[NoTool("finishing a capture is the person's own step")]
public sealed class FinishCapture(FileDisk disk, TimeProvider clock, Jobs jobs) : Service<Guid, FinishResult>
{
    public const int Seconds = 60;

    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<FinishResult>> Run(Call<Guid> c)
    {
        var owned = await c.Tx.QueryAsync("select version from receipts where id = $1 and user_id = $2 and state = 'reading' and deleted_at is null for update", static r => r.GetInt32(0), c.Ct, c.In, c.UserId);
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
        // the reading, in this very write: a job of base's queue, once per receipt (a second "Fertig" while it waits or runs adds nothing); the version it reads is the one it may write to (ARCHITECTURE section 3)
        if (kept > 0)
        {
            await c.Tx.ExecAsync("update receipts set read_due = true where id = $1 and user_id = $2", c.Ct, c.In, c.UserId);
            await jobs.QueueAsync(c.Tx, ReadReceiptHandler.JobKind, c.In.ToString("D"), new ReadPayload(owned[0]), ct: c.Ct);
        }
        return new FinishResult(kept, refused);
    }
}
