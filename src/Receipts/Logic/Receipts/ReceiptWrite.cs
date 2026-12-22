using Base.Core;
using Base.Data;

namespace Receipts.Receipts;

/// <summary>A line as it is stored.</summary>
internal sealed record StoredLine(string Kind, string Name, decimal Quantity, decimal? UnitPrice, decimal Amount, string Origin, string? Raw, short? SourceIndex, Guid? ItemId, string? Unit, decimal? PackQty, string? PackUnit, float? Certainty);

/// <summary>A line as a write stores it: the money and the name, who wrote it, and what is kept of the stored line it came from.</summary>
internal sealed record NewLine(string Kind, string Name, decimal Quantity, decimal? UnitPrice, decimal Amount, string Origin)
{
    public string? Raw { get; init; }
    public short? SourceIndex { get; init; }
    public Guid? ItemId { get; init; }
    public string? Unit { get; init; }
    public decimal? PackQty { get; init; }
    public string? PackUnit { get; init; }
    public float? Certainty { get; init; }
}

/// <summary>What a write left: the new version, the state and the reasons of the sums.</summary>
internal sealed record Written(int Version, string State, IReadOnlyList<string> Reasons);

/// <summary>
/// The writing of a receipt, for the person's save and the AI's changes alike. It takes a transaction and never opens one (SVC-01), and every statement names the owner (DATA-03); the caller has found and locked the receipt and compared its version.
/// </summary>
internal static class ReceiptWrite
{
    /// <summary>An empty receipt by hand: it waits in "to check" with its reasons; its sort day is today in the person's zone (LIST-01).</summary>
    public static async ValueTask<Guid> CreateAsync(SqlTx tx, Guid owner, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct, string by = "person")
    {
        var id = Ids.New();
        await tx.ExecAsync("""
            insert into receipts (id, user_id, state, source, sort_day, reasons, created_at, updated_at, created_by, updated_by, updated_user)
            values ($1, $2, 'to_check', 'manual', $3, $4, $5, $5, $6, $6, $2)
            """, ct, id, owner, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime), new[] { Reason.NoLines, Reason.NoTotal, Reason.NoShop, Reason.NoDay }, now, by);
        return id;
    }

    public static async ValueTask<List<StoredLine>> FullLinesAsync(SqlTx tx, Guid receipt, Guid owner, CancellationToken ct) =>
        await tx.QueryAsync("select kind, name, quantity, unit_price, amount, origin, raw, source_index, item_id, unit, pack_qty, pack_unit, certainty from receipt_lines where receipt_id = $1 and user_id = $2 order by position",
            static r => new StoredLine(r.GetString(0), r.GetString(1), r.GetDecimal(2), r.IsDBNull(3) ? null : r.GetDecimal(3), r.GetDecimal(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetInt16(7),
                r.IsDBNull(8) ? null : r.GetGuid(8), r.IsDBNull(9) ? null : r.GetString(9), r.IsDBNull(10) ? null : r.GetDecimal(10), r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetFloat(12)), ct, receipt, owner);

    /// <summary>The head of a locked receipt as the input of a save, so that a change of a few fields, or of the lines only, goes the way of a save.</summary>
    public static async ValueTask<SaveReceiptInput> HeadAsync(SqlTx tx, Guid receipt, Guid owner, CancellationToken ct) =>
        (await tx.QueryAsync("""
            select coalesce(s.name, r.shop_text, ''), coalesce(to_char(r.day, 'YYYY-MM-DD'), ''), coalesce(to_char(r.time, 'HH24:MI:SS'), ''), r.kind, coalesce(r.payment, ''), r.currency, coalesce(r.total::text, ''), r.version
            from receipts r left join shops s on s.id = r.shop_id where r.id = $1 and r.user_id = $2
            """, r => new SaveReceiptInput(receipt, r.GetInt32(7), r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5).Trim(), r.GetString(6), []), ct, receipt, owner))[0];

    /// <summary>
    /// Writes the head and, when <paramref name="lines"/> is given, ALL lines. A change that alters the fingerprint of the money (R12) takes back what depended on it: an accepted difference, and a confirmation (the receipt is "to check" again);
    /// so does one that leaves a reason other than a difference. <paramref name="by"/> is who writes (<c>person</c> or <c>ai</c>) and <paramref name="actor"/> the person behind it: the origin of a shop that changed (R11), and who changed the receipt last.
    /// </summary>
    public static async ValueTask<Written> ApplyAsync(SqlTx tx, Guid id, LockedReceipt row, CleanReceipt clean, IReadOnlyList<NewLine>? lines, string by, Guid actor, DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
    {
        var money = lines is null ? await ReceiptStore.LinesAsync(tx, id, row.Owner, ct) : lines.Select(l => new SumLine(l.Kind, l.Quantity, l.Amount)).ToList();
        var sums = Sums.Of(money, clean.Total, row.Subtotal, row.Rounding, clean.Shop.Length > 0, clean.Day is not null);
        var print = Fingerprint.Of(clean.Total, clean.Currency, money);
        var moneyChanged = row.Fingerprint is { } old && !old.AsSpan().SequenceEqual(print);
        // a confirmed receipt goes back to "to check" when the money changed, or when the write leaves a reason a confirm would refuse (no total, no lines, no shop, no day)
        // a person who saves a receipt that is being read, or could not be read, has filled it in: it is "to check", and a late reading finds another version and keeps only its run
        var state = row.State == ReceiptStates.Confirmed && (moneyChanged || sums.Reasons.Any(r => r != Reason.SumDiffers)) ? ReceiptStates.ToCheck
            : by == "person" && row.State is ReceiptStates.Reading or ReceiptStates.Failed ? ReceiptStates.ToCheck : row.State;

        if (lines is not null)
        {
            await tx.ExecAsync("delete from receipt_lines where receipt_id = $1 and user_id = $2", ct, id, row.Owner);
            if (lines.Count > 0)
                await tx.ExecAsync("""
                    insert into receipt_lines (id, receipt_id, user_id, position, kind, name, quantity, unit_price, amount, raw, source_index, item_id, origin, unit, pack_qty, pack_unit, certainty)
                    select gen_random_uuid(), $1, $2, t.position, t.kind, t.name, t.quantity, t.unit_price, t.amount, t.raw, t.source_index, t.item_id, t.origin, t.unit, t.pack_qty, t.pack_unit, t.certainty
                    from unnest($3::smallint[], $4::text[], $5::text[], $6::numeric[], $7::numeric[], $8::numeric[], $9::text[], $10::smallint[], $11::uuid[], $12::text[], $13::text[], $14::numeric[], $15::text[], $16::real[])
                      as t(position, kind, name, quantity, unit_price, amount, raw, source_index, item_id, origin, unit, pack_qty, pack_unit, certainty)
                    """, ct, id, row.Owner,
                    Enumerable.Range(0, lines.Count).Select(i => (short)i).ToArray(),
                    lines.Select(l => l.Kind).ToArray(), lines.Select(l => l.Name).ToArray(),
                    lines.Select(l => l.Quantity).ToArray(), lines.Select(l => l.UnitPrice).ToArray(), lines.Select(l => l.Amount).ToArray(),
                    lines.Select(l => l.Raw).ToArray(), lines.Select(l => l.SourceIndex).ToArray(), lines.Select(l => l.ItemId).ToArray(), lines.Select(l => l.Origin).ToArray(),
                    lines.Select(l => l.Unit).ToArray(), lines.Select(l => l.PackQty).ToArray(), lines.Select(l => l.PackUnit).ToArray(), lines.Select(l => l.Certainty).ToArray());
        }

        // the shop: a text that was given replaces the shop the receipt had only when it differs from the name shown (a later slice links shops; a link is not lost by saving the same name)
        var version = row.Version + 1;
        await tx.ExecAsync("""
            update receipts set
                shop_text = case when $3 = coalesce((select name from shops where id = shop_id), shop_text, '') then shop_text else nullif($3, '') end,
                shop_id = case when $3 = coalesce((select name from shops where id = shop_id), shop_text, '') then shop_id else null end,
                shop_origin = case when $3 = coalesce((select name from shops where id = shop_id), shop_text, '') then shop_origin else $16 end,
                day = $4, time = $5, kind = $6, payment = $7, currency = $8, total = $9,
                sort_day = coalesce($4, (created_at at time zone $15)::date), read_due = read_due and $13 = 'reading', reasons = $10, version = $11, updated_at = $12, state = $13,
                accepted_difference = case when $14 then null else accepted_difference end,
                fingerprint = case when $14 then null else fingerprint end,
                confirmed_at = case when $13 = 'confirmed' then confirmed_at else null end,
                confirmed_by = case when $13 = 'confirmed' then confirmed_by else null end, updated_by = $16, updated_user = $17
            where id = $1 and user_id = $2
            """, ct, id, row.Owner, clean.Shop, clean.Day, clean.Time, clean.Kind, clean.Payment, clean.Currency, clean.Total, sums.Reasons.ToArray(), version, now, state, moneyChanged, zone.Id, by, actor);
        // another shop the person picks on a receipt that stays confirmed is never confirmed again, so it teaches here (a confirmed receipt without a shop of its own is one whose shop was just changed)
        if (by == "person" && state == ReceiptStates.Confirmed && (await tx.QueryAsync("select 1 from receipts where id = $1 and user_id = $2 and shop_id is null and shop_origin = 'person'", static r => r.GetInt32(0), ct, id, row.Owner)).Count > 0)
            await LearningStore.LearnShopAsync(tx, id, row.Owner, now, ct);
        return new Written(version, state, sums.Reasons);
    }
}
