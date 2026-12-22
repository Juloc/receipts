using Base.Accounts;
using Base.Data;
using Base.Web;
using Receipts.Reading;

namespace Receipts.Receipts;

/// <summary>
/// Removing a receipt, in one place: into the bin and out of it again (the AI's delete and restore), and for good (the page's "Löschen" and the purge of the bin). It takes a transaction and never opens one (SVC-01), and every statement names the owner (DATA-03).
/// In the bin the files of the receipt are in base's file bin with the SAME time, so base removes their bytes exactly when the receipt is due, and a restore knows which files went with it.
/// </summary>
internal static class ReceiptRemoval
{
    // every live file of the receipt: its sources, and the files put on it that did not become a source (the same bytes were there)
    private const string LiveFilesSql = """
        select file_id from receipt_sources s join files f on f.id = s.file_id and f.user_id = s.user_id and f.deleted_at is null where s.receipt_id = $1 and s.user_id = $2
        union select id from files where user_id = $2 and owner_key = 'receipt:' || $1::text and deleted_at is null
        """;

    /// <summary>Moves a live receipt of the person to the bin. False: no such live receipt of theirs.</summary>
    public static async ValueTask<bool> ToBinAsync(SqlTx tx, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        if (!await Bin.DeleteAsync(tx, "receipts", receipt, owner, now, ct)) return false;
        foreach (var file in await tx.QueryAsync(LiveFilesSql, static r => r.GetGuid(0), ct, receipt, owner)) await FileStore.DeleteAsync(tx, owner, file, now, ct);
        await tx.ExecAsync("update receipt_sources set binned = true where receipt_id = $1 and user_id = $2", ct, receipt, owner);
        await ReprofileAsync(tx, receipt, owner, now, ct);
        return true;
    }

    /// <summary>Takes a receipt of the person out of the bin, within <see cref="Bin.Keep"/>, with the files that went in with it. A receipt that was waiting to be read is queued again. False: no such receipt of theirs in the bin.</summary>
    public static async ValueTask<bool> FromBinAsync(SqlTx tx, Jobs jobs, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        var found = await tx.QueryAsync("select state, version from receipts where id = $1 and user_id = $2 and deleted_at is not null and deleted_at > $3 for update",
            static r => (State: r.GetString(0), Version: r.GetInt32(1)), ct, receipt, owner, now - Bin.Keep);
        if (found.Count != 1) return false;
        var files = await tx.QueryAsync("""
            select f.id from files f join receipts r on r.id = $1 and r.user_id = $2 and f.deleted_at = r.deleted_at
            where f.user_id = $2 and (f.owner_key = 'receipt:' || $1::text or exists (select 1 from receipt_sources s where s.receipt_id = $1 and s.user_id = $2 and s.file_id = f.id))
            """, static r => r.GetGuid(0), ct, receipt, owner);
        foreach (var file in files) await FileStore.RestoreAsync(tx, owner, file, now, ct);
        // a source whose bytes are meanwhile a source of another receipt stays marked: only one may count for the "same file" look-up
        await tx.ExecAsync("""
            update receipt_sources s set binned = false where s.receipt_id = $1 and s.user_id = $2
              and not exists (select 1 from receipt_sources o where o.user_id = s.user_id and o.sha256 = s.sha256 and coalesce(o.page, 0) = coalesce(s.page, 0) and not o.binned)
            """, ct, receipt, owner);
        await Bin.RestoreAsync(tx, "receipts", receipt, owner, now, ct);
        await ReprofileAsync(tx, receipt, owner, now, ct);
        // the reading job did nothing while the receipt was in the bin
        if (found[0].State == ReceiptStates.Reading && (await tx.QueryAsync("select 1 from receipt_sources where receipt_id = $1 and user_id = $2 limit 1", static r => r.GetInt32(0), ct, receipt, owner)).Count > 0)
            await jobs.QueueAsync(tx, ReadReceiptHandler.JobKind, receipt.ToString("D"), new ReadPayload(found[0].Version), ct: ct);
        return true;
    }

    /// <summary>
    /// Removes a receipt for good: its files go through the file store of the base, so the bytes follow (R9), the signs learned from it go, and then the receipt goes with its lines, sources, shares, booking links, runs and AI changes (they hang on it).
    /// The caller has found the receipt as the owner's.
    /// </summary>
    public static async ValueTask RemoveAsync(SqlTx tx, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var file in await tx.QueryAsync(LiveFilesSql, static r => r.GetGuid(0), ct, receipt, owner)) await FileStore.DeleteAsync(tx, owner, file, now, ct);
        // the signs learned from this receipt go with it (001); fixes are counted over many receipts and stay
        await tx.ExecAsync("delete from shop_signs where source_receipt = $1 and user_id = $2", ct, receipt, owner);
        await tx.ExecAsync("delete from receipts where id = $1 and user_id = $2", ct, receipt, owner);
    }

    /// <summary>The profile of the receipt's shop is made again, without the receipts that are in the bin.</summary>
    private static async ValueTask ReprofileAsync(SqlTx tx, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var shop in await tx.QueryAsync("select shop_id from receipts where id = $1 and user_id = $2 and shop_id is not null", static r => r.GetGuid(0), ct, receipt, owner))
            await LearningStore.RebuildProfileAsync(tx, shop, now, ct);
    }
}
