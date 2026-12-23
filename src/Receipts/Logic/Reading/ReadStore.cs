using System.Text.Json;
using Base.Data;
using Receipts.Receipts;

namespace Receipts.Reading;

/// <summary>A receipt that waits to be read: who owns it, when it came in, and its originals in order (the file, its stored type).</summary>
internal sealed record ReadTarget(Guid Owner, string State, int Version, DateOnly UploadDay, IReadOnlyList<(Guid File, string MediaType)> Sources);

/// <summary>
/// The statements of the reading, in one place (SVC-01): they take a transaction and never open one, and every statement names the owner of the receipt (DATA-03). The job's key names a receipt; the owner is read from that receipt once and then
/// stands in every other statement.
/// </summary>
internal static class ReadStore
{
    public static async ValueTask<ReadTarget?> LoadAsync(SqlTx tx, Guid receipt, CancellationToken ct)
    {
        var head = await tx.QueryAsync("select user_id, state, version, (created_at at time zone 'UTC')::date from receipts where id = $1 and deleted_at is null",
            static r => (Owner: r.GetGuid(0), State: r.GetString(1), Version: r.GetInt32(2), Day: DateOnly.FromDateTime(r.GetDateTime(3))), ct, receipt);
        if (head.Count != 1) return null;
        var h = head[0];
        var sources = await tx.QueryAsync("""
            select s.file_id, f.media_type from receipt_sources s join files f on f.id = s.file_id and f.user_id = s.user_id
            where s.receipt_id = $1 and s.user_id = $2 and f.deleted_at is null order by s.position
            """, static r => (File: r.GetGuid(0), Type: r.GetString(1)), ct, receipt, h.Owner);
        return new ReadTarget(h.Owner, h.State, h.Version, h.Day, sources.Select(s => (s.File, s.Type)).ToList());
    }

    /// <summary>
    /// Another receipt of the owner with the same shop, day and total and the same receipt number or time (the check "maybe_duplicate"). A shop is also the same when the printed name or the shop's own name is: one of the two may have a shop and the other the printed name only.
    /// <see cref="Receipts.ReadReceipt"/> looks the other one up by the same rule for its link.
    /// </summary>
    public static async ValueTask<Guid?> DuplicateAsync(SqlTx tx, Guid receipt, Guid owner, ParsedReceipt p, CancellationToken ct)
    {
        if ((p.ShopId is null && string.IsNullOrWhiteSpace(p.ShopName)) || p.Day is null || p.Total is null || (p.ReceiptNo is null && p.Time is null)) return null;
        var rows = await tx.QueryAsync("""
            select d.id from receipts d left join shops s on s.id = d.shop_id
            where d.user_id = $1 and d.deleted_at is null and d.id <> $2 and d.day = $4 and d.total = $5
              and (d.shop_id = $3 or lower(d.shop_text) = lower($8::text) or lower(s.name) = lower($8::text) or lower(d.shop_text) = (select lower(k.name) from shops k where k.id = $3))
              and (($6::text is not null and d.receipt_no = $6) or ($7::time is not null and d.time = $7)) order by d.created_at limit 1
            """, static r => r.GetGuid(0), ct, owner, receipt, p.ShopId, p.Day, p.Total, p.ReceiptNo, p.Time, p.ShopName);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>The raw result of a run, kept whatever became of the receipt.</summary>
    public static ValueTask<int> WriteRunAsync(SqlTx tx, Guid receipt, Guid owner, string rung, string engine, float? certainty, int ms, string? linesJson, string resultJson, DateTimeOffset now, CancellationToken ct) =>
        tx.ExecAsync("""
            insert into read_runs (id, receipt_id, user_id, rung, engine, certainty, ms, lines, result, created_at) values (gen_random_uuid(), $1, $2, $3, $4, $5, $6, $7::jsonb, $8::jsonb, $9)
            """, ct, receipt, owner, rung, engine, certainty, ms, linesJson, resultJson, now);

    /// <summary>
    /// Writes the head and the lines, but only while the receipt is still "reading" with the version the job was queued for. Returns false (nothing written) when it moved on. The receipt then waits as "to_check" with the reasons;
    /// a caller that finds it sure makes it "confirmed" with <see cref="ReceiptStore.ConfirmAsync"/>.
    /// </summary>
    public static async ValueTask<bool> WriteReadAsync(SqlTx tx, Guid receipt, Guid owner, int version, string rung, ParsedReceipt p, IReadOnlyList<string> reasons, DateTimeOffset now, CancellationToken ct)
    {
        var moved = await tx.QueryAsync("""
            update receipts set state = 'to_check', read_due = false, version = version + 1, shop_id = $4, shop_text = case when $4::uuid is null then $5 else null end,
                shop_origin = case when $4::uuid is null and $5::text is null then null else 'parser' end, layout = $17::jsonb,
                day = $6, time = $7, total = $8, subtotal = $9, rounding = $10, paid = $11, receipt_no = $12, reader = $13, certainty = $14, reasons = $15,
                sort_day = coalesce($6::date, sort_day), updated_at = $16, updated_by = 'reading', updated_user = null, hand_changed = false, payment = $18
            where id = $1 and user_id = $2 and deleted_at is null and state = 'reading' and version = $3 returning version
            """, static r => r.GetInt32(0), ct, receipt, owner, version, p.ShopId, p.ShopName, p.Day, p.Time, p.Total, p.Subtotal, p.Rounding, p.Paid, p.ReceiptNo, rung, p.MinPriceConfidence, reasons.ToArray(), now,
            p.Layout is null ? null : JsonSerializer.Serialize(p.Layout, JsonSerializerOptions.Web), p.Payment);
        if (moved.Count != 1) return false;
        await tx.ExecAsync("delete from receipt_lines where receipt_id = $1 and user_id = $2", ct, receipt, owner);
        if (p.Lines.Count > 0)
            await tx.ExecAsync("""
                insert into receipt_lines (id, receipt_id, user_id, position, kind, name, quantity, unit, unit_price, amount, source_index, raw, item_id, origin)
                select gen_random_uuid(), $1, $2, t.position, t.kind, t.name, t.quantity, t.unit, t.unit_price, t.amount, t.source_index, t.raw, t.item_id, 'parser'
                from unnest($3::smallint[], $4::text[], $5::text[], $6::numeric[], $7::text[], $8::numeric[], $9::numeric[], $10::smallint[], $11::text[], $12::uuid[])
                  as t(position, kind, name, quantity, unit, unit_price, amount, source_index, raw, item_id)
                """, ct, receipt, owner,
                Enumerable.Range(0, p.Lines.Count).Select(i => (short)i).ToArray(),
                p.Lines.Select(l => l.Kind).ToArray(), p.Lines.Select(l => l.Name).ToArray(),
                p.Lines.Select(l => l.Quantity is { } q && q != 0m ? q : 1m).ToArray(), p.Lines.Select(l => l.Unit).ToArray(),
                p.Lines.Select(l => l.UnitPrice).ToArray(), p.Lines.Select(l => l.Amount).ToArray(),
                p.Lines.Select(l => l.SourceLines.Length > 0 ? (short?)l.SourceLines[0] : null).ToArray(),
                p.Lines.Select(l => l.Raw).ToArray(), p.Lines.Select(l => l.ItemId).ToArray());
        return true;
    }

    /// <summary>The receipt is "failed" with the code, only while it is "reading" with the version of the job. False when it moved on.</summary>
    public static async ValueTask<bool> WriteFailedAsync(SqlTx tx, Guid receipt, Guid owner, int version, string code, DateTimeOffset now, CancellationToken ct) =>
        (await tx.QueryAsync("""
            update receipts set state = 'failed', read_due = false, version = version + 1, reasons = array[$4]::text[], updated_at = $5, updated_by = 'reading', updated_user = null
            where id = $1 and user_id = $2 and deleted_at is null and state = 'reading' and version = $3 returning version
            """, static r => r.GetInt32(0), ct, receipt, owner, version, code, now)).Count == 1;

    /// <summary>True when the receipt is in the bin: the reading writes nothing for it, not even its run.</summary>
    public static async ValueTask<bool> BinnedAsync(SqlTx tx, Guid receipt, Guid owner, CancellationToken ct) =>
        (await tx.QueryAsync("select 1 from receipts where id = $1 and user_id = $2 and deleted_at is not null", static r => r.GetInt32(0), ct, receipt, owner)).Count > 0;

    /// <summary>The reasons of a receipt that waits: the checks' codes and the sums' own, written once more after the lines were weighed.</summary>
    public static ValueTask<int> SetReasonsAsync(SqlTx tx, Guid receipt, Guid owner, IReadOnlyList<string> reasons, CancellationToken ct) =>
        tx.ExecAsync("update receipts set reasons = $3 where id = $1 and user_id = $2", ct, receipt, owner, reasons.ToArray());
}
