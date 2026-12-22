using Base.Core;
using Base.Data;

namespace Receipts.Receipts;

/// <summary>
/// What an AI write keeps to be undone (decision 28): the receipt row and its lines as they were, whole, as json made by the database, so the undo restores every column exactly. An undo runs only while the version is the one that write made.
/// Takes a transaction and never opens one; every statement names the owner.
/// </summary>
internal static class AiUndoStore
{
    private const int Keep = 20;

    public static async ValueTask<string> SnapshotAsync(SqlTx tx, Guid receipt, Guid owner, CancellationToken ct) =>
        (await tx.QueryAsync("""
            select jsonb_build_object('head', to_jsonb(r),
                     'lines', coalesce((select jsonb_agg(to_jsonb(l) order by l.position) from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id), '[]'::jsonb))::text
            from receipts r where r.id = $1 and r.user_id = $2
            """, static r => r.GetString(0), ct, receipt, owner))[0];

    /// <summary>Keeps one change (<paramref name="before"/> null: the write made the receipt) and returns its id, which is what an undo names. The undone ones go, and only the newest ones of a receipt stay.</summary>
    public static async ValueTask<Guid> AddAsync(SqlTx tx, Guid receipt, Guid owner, string kind, string tool, string? before, int versionAfter, DateTimeOffset now, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into receipt_ai_changes (id, receipt_id, user_id, kind, tool, before, version_after, created_at) values ($1, $2, $3, $4, $5, $6::jsonb, $7, $8)", ct,
            id, receipt, owner, kind, tool, before, versionAfter, now);
        await tx.ExecAsync("""
            delete from receipt_ai_changes where receipt_id = $1 and user_id = $2 and (undone_at is not null
              or id not in (select id from receipt_ai_changes where receipt_id = $1 and user_id = $2 and undone_at is null order by created_at desc, id desc limit $3))
            """, ct, receipt, owner, Keep);
        return id;
    }

    /// <summary>The reading that an AI asked for has written the receipt: its change now stands at the version the reading left, so it can be undone.</summary>
    public static ValueTask<int> ReadingWroteAsync(SqlTx tx, Guid receipt, Guid owner, int asked, CancellationToken ct) =>
        tx.ExecAsync("""
            update receipt_ai_changes set version_after = (select version from receipts where id = $1 and user_id = $2)
            where receipt_id = $1 and user_id = $2 and kind = 'reread' and undone_at is null and version_after = $3
            """, ct, receipt, owner, asked);

    /// <summary>
    /// Takes back exactly the change <paramref name="id"/> of the person, and only while it is the newest open one of its receipt and the receipt is still as that write left it. <paramref name="shown"/>, when given (a page's button), must be the version of the receipt
    /// the person saw, and <paramref name="of"/> the receipt they looked at. Returns the receipt and its new version.
    /// </summary>
    public static async ValueTask<Result<(Guid Receipt, int Version)>> UndoAsync(SqlTx tx, Guid id, Guid person, Guid? of, int? shown, string by, DateTimeOffset now, CancellationToken ct)
    {
        var found = await tx.QueryAsync("select receipt_id from receipt_ai_changes where id = $1 and user_id = $2", static r => r.GetGuid(0), ct, id, person);
        if (found.Count != 1 || (of is { } looked && looked != found[0])) return Error.NotFound();
        var receipt = found[0];
        if (await ReceiptStore.LockAsync(tx, receipt, person, ct) is not { } row || row.Owner != person) return Error.NotFound();
        // read again under the lock: another undo may have run meanwhile
        var open = await tx.QueryAsync("""
            select id, kind, version_after, before::text from receipt_ai_changes where receipt_id = $1 and user_id = $2 and undone_at is null order by created_at desc, id desc
            """, static r => (Id: r.GetGuid(0), Kind: r.GetString(1), Version: r.GetInt32(2), Before: r.IsDBNull(3) ? null : r.GetString(3)), ct, receipt, person);
        var at = open.FindIndex(c => c.Id == id);
        if (at < 0) return Error.NotFound("receipt.nothing_to_undo", "This change is undone already.");
        if (shown is { } seen && seen != row.Version) return Error.Conflict("receipt.changed_since", "The receipt was changed in the meantime, so the change cannot be undone from this page.");
        if (at > 0) return Error.Conflict("receipt.newer_first", "The AI changed the receipt again after this; undo the newer one first.");
        var change = open[0];
        if (change.Version != row.Version) return Error.Conflict("receipt.changed_since", "The receipt was changed after the AI, so the change cannot be undone.");
        if (change.Kind == "reread" && row.State == ReceiptStates.Reading) return Error.Conflict("receipt.still_being_read", "The receipt is still being read.");

        var version = row.Version + 1;
        await tx.ExecAsync("update receipt_ai_changes set undone_at = $3 where id = $1 and user_id = $2", ct, change.Id, row.Owner, now);
        if (change.Before is null)
        {
            await ReceiptRemoval.ToBinAsync(tx, receipt, row.Owner, by, now, ct);      // the AI made it: to the bin, where restore_receipt finds it
            return (receipt, row.Version);
        }
        await tx.ExecAsync("""
            update receipts r set state = h.state, read_due = h.read_due, kind = h.kind, shop_id = h.shop_id, shop_text = h.shop_text, shop_origin = h.shop_origin, day = h.day, time = h.time, sort_day = h.sort_day, currency = h.currency,
                total = h.total, subtotal = h.subtotal, rounding = h.rounding, paid = h.paid, receipt_no = h.receipt_no, payment = h.payment, reader = h.reader, certainty = h.certainty, reasons = h.reasons,
                accepted_difference = h.accepted_difference, fingerprint = h.fingerprint, confirmed_at = h.confirmed_at, confirmed_by = h.confirmed_by, layout = h.layout, version = $4, updated_at = $5, updated_by = $6, updated_user = $2, hand_changed = coalesce(h.hand_changed, false)
            from jsonb_populate_record(null::receipts, $3::jsonb -> 'head') h where r.id = $1 and r.user_id = $2
            """, ct, receipt, row.Owner, change.Before, version, now, by);
        await tx.ExecAsync("delete from receipt_lines where receipt_id = $1 and user_id = $2", ct, receipt, row.Owner);
        await tx.ExecAsync("insert into receipt_lines select * from jsonb_populate_recordset(null::receipt_lines, $3::jsonb -> 'lines') l where l.receipt_id = $1 and l.user_id = $2", ct, receipt, row.Owner, change.Before);
        // a chain of AI changes is undone step by step: the older change made the version this one started from, and that state is back now
        await tx.ExecAsync("""
            update receipt_ai_changes set version_after = $3 where id = (select id from receipt_ai_changes where receipt_id = $1 and user_id = $2 and undone_at is null order by created_at desc, id desc limit 1)
              and version_after = ($4::jsonb -> 'head' ->> 'version')::int
            """, ct, receipt, row.Owner, version, change.Before);
        return (receipt, version);
    }
}
