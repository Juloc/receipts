using Base.Data;

namespace Receipts.Receipts;

/// <summary>
/// One receipt a person may see, for the page and the AI's read: head, lines and originals in ONE trip, through <c>visible_receipts</c> for that person (DATA-03), with the sums made from the lines.
/// </summary>
internal static class ReceiptQuery
{
    private const string HeadSql = """
        select r.id, r.version, r.state, r.kind, coalesce(s.name, r.shop_text, ''), r.day, r.time, r.currency, r.total, r.subtotal, r.rounding, coalesce(r.payment, ''), r.source,
               r.accepted_difference, r.fingerprint, r.created_at, r.user_id <> $2,
               (r.user_id = $2 or coalesce((select sh.can_write from receipt_shares sh where sh.receipt_id = r.id and sh.person_id = $2), false)),
               r.reasons,
               (select d.id from receipts d where 'maybe_duplicate' = any(r.reasons) and d.user_id = r.user_id and d.deleted_at is null and d.id <> r.id and (d.shop_id = r.shop_id or lower(d.shop_text) = lower(r.shop_text)
                  or lower(coalesce((select k.name from shops k where k.id = d.shop_id), d.shop_text)) = lower(coalesce(s.name, r.shop_text))) and d.day = r.day and d.total = r.total
                  and ((d.receipt_no is not null and d.receipt_no = r.receipt_no) or (d.time is not null and d.time = r.time)) order by d.created_at limit 1),
               r.confirmed_by,
               (select a.kind from receipt_ai_changes a where r.user_id = $2 and a.receipt_id = r.id and a.user_id = $2 and a.undone_at is null and a.version_after = r.version order by a.created_at desc, a.id desc limit 1),
               (select a.created_at from receipt_ai_changes a where r.user_id = $2 and a.receipt_id = r.id and a.user_id = $2 and a.undone_at is null and a.version_after = r.version order by a.created_at desc, a.id desc limit 1),
               (select a.id from receipt_ai_changes a where r.user_id = $2 and a.receipt_id = r.id and a.user_id = $2 and a.undone_at is null and a.version_after = r.version order by a.created_at desc, a.id desc limit 1),
               r.created_by, (select u.name from users u where u.id = r.user_id), r.updated_at, r.updated_by, (select u.name from users u where u.id = r.updated_user), r.read_due, r.hand_changed
        from visible_receipts($2) r left join shops s on s.id = r.shop_id
        where r.id = $1
        """;

    private const string LinesSql = """
        select position, kind, name, quantity, unit, unit_price, amount, origin from receipt_lines
        where receipt_id = $1 and user_id = (select v.user_id from visible_receipts($2) v where v.id = $1) order by position
        """;

    // the originals in order: the files are the owner's, and the person reads them through base's download door, which asks ReceiptFileAccess
    private const string SourcesSql = """
        select s.id, s.file_id, s.position, f.name, f.media_type from receipt_sources s join files f on f.id = s.file_id and f.user_id = s.user_id and f.deleted_at is null
        where s.receipt_id = $1 and s.user_id = (select v.user_id from visible_receipts($2) v where v.id = $1) order by s.position
        """;

    // $1 receipt, $2 person
    public const string PagesSql = """
        select p.source_id, p.page, p.width, p.height from receipt_pages p
        join receipt_sources s on s.id = p.source_id
        join visible_receipts($2) r on r.id = s.receipt_id and r.user_id = s.user_id
        where r.id = $1 order by s.position, p.page
        """;

    public static PagePictureRow Picture(Npgsql.NpgsqlDataReader r) => new(r.GetGuid(0), r.GetInt16(1), r.GetInt32(2), r.GetInt32(3));

    private sealed record Head(Guid Id, int Version, string State, string Kind, string Shop, DateOnly? Day, TimeOnly? Time, string Currency, decimal? Total, decimal? Subtotal, decimal? Rounding, string Payment, string Source,
        decimal? Accepted, byte[]? Fingerprint, DateTimeOffset CreatedAt, bool Shared, bool CanWrite, string[] Reasons, Guid? DuplicateOf, string? ConfirmedBy, string? AiKind, DateTimeOffset? AiAt, Guid? AiId,
        string? CreatedBy, string? CreatorName, DateTimeOffset UpdatedAt, string? UpdatedBy, string? UpdaterName, bool ReadDue, bool HandChanged);

    /// <summary>The receipt <paramref name="id"/> as <paramref name="user"/> may see it, or null.</summary>
    public static async ValueTask<ReceiptView?> ReadAsync(SqlScope sql, Guid id, Guid user, CancellationToken ct)
    {
        var batch = sql.Batch();
        var head = batch.Add(HeadSql, static r => new Head(r.GetGuid(0), r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5), r.IsDBNull(6) ? null : r.GetFieldValue<TimeOnly>(6),
            r.GetString(7).Trim(), r.IsDBNull(8) ? null : r.GetDecimal(8), r.IsDBNull(9) ? null : r.GetDecimal(9), r.IsDBNull(10) ? null : r.GetDecimal(10), r.GetString(11), r.GetString(12), r.IsDBNull(13) ? null : r.GetDecimal(13),
            r.IsDBNull(14) ? null : r.GetFieldValue<byte[]>(14), r.GetFieldValue<DateTimeOffset>(15), r.GetBoolean(16), r.GetBoolean(17), r.GetFieldValue<string[]>(18), r.IsDBNull(19) ? null : r.GetGuid(19),
            r.IsDBNull(20) ? null : r.GetString(20), r.IsDBNull(21) ? null : r.GetString(21), r.IsDBNull(22) ? null : r.GetFieldValue<DateTimeOffset>(22), r.IsDBNull(23) ? null : r.GetGuid(23),
            r.IsDBNull(24) ? null : r.GetString(24), r.IsDBNull(25) ? null : r.GetString(25), r.GetFieldValue<DateTimeOffset>(26), r.IsDBNull(27) ? null : r.GetString(27), r.IsDBNull(28) ? null : r.GetString(28), r.GetBoolean(29), r.GetBoolean(30)), id, user);
        var lines = batch.Add(LinesSql, static r => new ReceiptLineRow(r.GetInt16(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetDecimal(5), r.GetDecimal(6), r.GetString(7)), id, user);
        var sources = batch.Add(SourcesSql, static r => new SourceRow(r.GetGuid(0), r.GetGuid(1), r.GetInt16(2), r.GetString(3), r.GetString(4)), id, user);
        var pages = batch.Add(PagesSql, Picture, id, user);
        await batch.RunAsync(ct);
        if (head.Items.Count != 1) return null;
        var h = head.Items[0];
        var money = new List<SumLine>(lines.Items.Count);
        foreach (var l in lines.Items) money.Add(new SumLine(l.Kind, l.Quantity, l.Amount));
        var sums = Sums.Of(money, h.Total, h.Subtotal, h.Rounding, h.Shop.Length > 0, h.Day is not null);
        var accepted = ReceiptStore.Accepted(h.Accepted, h.Fingerprint, sums, Fingerprint.Of(h.Total, h.Currency, money));
        return new ReceiptView(h.Id, h.Version, h.State, h.Kind, h.Shop, h.Day, h.Time, h.Currency, h.Total, h.Payment, h.Source, h.Accepted, accepted, h.CanWrite, h.Shared, h.CreatedAt, lines.Items, sums, sources.Items, h.Reasons, h.DuplicateOf,
            h.ConfirmedBy, h.AiKind is null ? null : new AiOpenChange(h.AiId!.Value, h.AiKind, h.AiAt!.Value)) {
            Pages = pages.Items, Created = new Stamp(h.CreatedAt, h.CreatedBy, h.CreatorName), Changed = new Stamp(h.UpdatedAt, h.UpdatedBy, h.UpdaterName), ReadDue = h.ReadDue, HandChanged = h.HandChanged,
        };
    }
}
