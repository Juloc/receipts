using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Files;
using Npgsql;

namespace Receipts.Receipts;

/// <summary>
/// Told by base's file part after a file is stored (FILE-06's seam, <see cref="IFileObserver"/>): a file whose owner key is <c>receipt:&lt;id&gt;</c>, of a receipt that belongs to the file's person and is still being read, becomes the next
/// source of that receipt (position after the last, <c>page</c> null, the hash of the stored file). Anything else is not ours and nothing happens. A file that is already a source (the same bytes on a live receipt of the person) gets no row:
/// the capture page shows it as "the same file". The seam runs after the commit and must not throw, so a fault is logged by its code only (R21: no name, no path).
/// </summary>
public sealed class ReceiptFiles(NpgsqlDataSource db, ILogger<ReceiptFiles> log) : IFileObserver
{
    public const string Prefix = "receipt:";

    /// <summary>The receipt an owner key names, or null: the key is made by the capture page, but it is only a label (a person may post any key of the right shape).</summary>
    public static Guid? ReceiptOf(string ownerKey) => ownerKey.StartsWith(Prefix, StringComparison.Ordinal) && Guid.TryParse(ownerKey.AsSpan(Prefix.Length), out var id) ? id : null;

    public async ValueTask SavedAsync(StoredFile file, string path, CancellationToken ct)
    {
        if (ReceiptOf(file.OwnerKey) is not { } receipt) return;
        try
        {
            // the observer is a seam of the base that carries no transaction: the one statement set below takes the receipt's lock itself
            await using var connection = await db.OpenConnectionAsync(ct);
            await using var tx = await connection.BeginTransactionAsync(ct);
            await using (var lockCmd = new NpgsqlCommand("select 1 from receipts where id = $1 and user_id = $2 and state = 'reading' and deleted_at is null for update", connection, tx))
            {
                Add(lockCmd, receipt, file.UserId);
                if (await lockCmd.ExecuteScalarAsync(ct) is null) return;
            }
            // two uploads of the same bytes at once, into two receipts, run one after the other
            await using (var one = new NpgsqlCommand("select pg_advisory_xact_lock(hashtextextended($1::text || encode($2, 'hex'), 0))", connection, tx))
            {
                Add(one, file.UserId, file.Sha256);
                await one.ExecuteNonQueryAsync(ct);
            }
            // the same bytes are one source among the person's LIVE receipts; a receipt in the bin does not count
            await using var insert = new NpgsqlCommand("""
                insert into receipt_sources (id, receipt_id, user_id, position, file_id, page, sha256)
                select $1, $2, $3, coalesce((select max(position) + 1 from receipt_sources where receipt_id = $2), 0), $4, null, $5
                where not exists (select 1 from receipt_sources s join receipts r on r.id = s.receipt_id and r.user_id = s.user_id
                                  where s.user_id = $3 and s.sha256 = $5 and s.page is null and r.deleted_at is null)
                on conflict do nothing
                """, connection, tx);
            Add(insert, Ids.New(), receipt, file.UserId, file.Id, file.Sha256);
            await insert.ExecuteNonQueryAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            log.LogWarning("A stored file could not become a source of its receipt ({Code}).", (e as PostgresException)?.SqlState ?? e.GetType().Name);
        }
    }

    private static void Add(NpgsqlCommand cmd, params object[] values) { foreach (var v in values) cmd.Parameters.Add(new NpgsqlParameter { Value = v }); }

    public ValueTask RemovedAsync(Guid id, CancellationToken ct) => ValueTask.CompletedTask;
}

/// <summary>
/// Who besides the owner may read a file (FILE-03, DATA-03): a person who may see the receipt the file is a source of (<c>visible_receipts</c>: their own or one shared with them). Any other file, and a file of no receipt, stays the owner's alone.
/// </summary>
public sealed class ReceiptFileAccess(NpgsqlDataSource db) : IFileAccess
{
    public async ValueTask<bool> MayReadAsync(Base.Service.Caller caller, StoredFile file, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("select exists (select 1 from receipt_sources s join visible_receipts($2) r on r.id = s.receipt_id and r.user_id = s.user_id where s.file_id = $1)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = file.Id });
        cmd.Parameters.Add(new NpgsqlParameter { Value = caller.UserId });
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}
