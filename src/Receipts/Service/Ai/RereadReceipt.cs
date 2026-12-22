using Base.Core;
using Base.Service;
using Base.Web;
using Receipts.Reading;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>Reads a receipt of the person again from its originals: it goes back to "reading" and the job <c>receipt.read</c> is queued. What the reading writes replaces the head and the lines; the undo brings the old ones back.</summary>
[Tool]
public sealed class RereadReceipt(TimeProvider clock, Jobs jobs) : Service<ReceiptAt, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Undo = typeof(UndoReceiptChange) };

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<ReceiptAt> c)
    {
        if (AiCommon.ToolOnly(c) is { } no) return no;
        var own = await AiCommon.OwnAtAsync(c.Tx, c.In.Id, c.In.Version, c.UserId, c.Ct);
        if (!own.Ok) return own.Error!;
        if (own.Value.State == ReceiptStates.Reading) return Error.Conflict("receipt.still_being_read", "The receipt is still being read.");
        if ((await c.Tx.QueryAsync("select 1 from receipt_sources where receipt_id = $1 and user_id = $2 limit 1", static r => r.GetInt32(0), c.Ct, c.In.Id, c.UserId)).Count == 0)
            return Error.Conflict("receipt.no_original", "The receipt has no photo or file to read.");

        var snapshot = await AiUndoStore.SnapshotAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var before = await AiCommon.ShownAsync(c.Tx, c.In.Id, c.UserId, c.Ct);
        var now = clock.GetUtcNow();
        var version = own.Value.Version + 1;
        await c.Tx.ExecAsync("""
            update receipts set state = 'reading', read_due = true, version = $3, updated_at = $4, reasons = '{}', accepted_difference = null, fingerprint = null, confirmed_at = null, confirmed_by = null
            where id = $1 and user_id = $2
            """, c.Ct, c.In.Id, c.UserId, version, now);
        await jobs.QueueAsync(c.Tx, ReadReceiptHandler.JobKind, c.In.Id.ToString("D"), new ReadPayload(version), ct: c.Ct);
        return await AiCommon.RecordAsync(c, c.In.Id, "reread", "reread_receipt", snapshot, before, version, now);
    }
}
