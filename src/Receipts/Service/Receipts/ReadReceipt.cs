using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// One receipt the person may see (their own or shared with them), with its lines, its sums and reasons, whether they may write and the version a save must name. Head and lines are ONE trip. Another person's receipt is "not found" (DATA-03): the read
/// goes through <c>visible_receipts</c> for the caller, and the lines are read with the owner's id found by the same function.
/// </summary>
[NoTool("the AI reads receipts only through receipts_list (ARCHITECTURE 6a): own confirmed receipts, off until the person turns it on")]
public sealed class ReadReceipt : Service<Guid, ReceiptView>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    private const string HeadSql = """
        select r.id, r.version, r.state, r.kind, coalesce(s.name, r.shop_text, ''), r.day, r.time, r.currency, r.total, r.subtotal, r.rounding, coalesce(r.payment, ''), r.source,
               r.accepted_difference, r.fingerprint, r.created_at, r.user_id <> $2,
               (r.user_id = $2 or coalesce((select sh.can_write from receipt_shares sh where sh.receipt_id = r.id and sh.person_id = $2), false))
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

    private sealed record Head(Guid Id, int Version, string State, string Kind, string Shop, DateOnly? Day, TimeOnly? Time, string Currency, decimal? Total, decimal? Subtotal, decimal? Rounding, string Payment, string Source,
        decimal? Accepted, byte[]? Fingerprint, DateTimeOffset CreatedAt, bool Shared, bool CanWrite);

    protected override async ValueTask<Result<ReceiptView>> Run(Call<Guid> c)
    {
        var batch = c.Sql.Batch();
        var head = batch.Add(HeadSql, static r => new Head(r.GetGuid(0), r.GetInt32(1), r.GetString(2), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetFieldValue<DateOnly>(5), r.IsDBNull(6) ? null : r.GetFieldValue<TimeOnly>(6),
            r.GetString(7).Trim(), r.IsDBNull(8) ? null : r.GetDecimal(8), r.IsDBNull(9) ? null : r.GetDecimal(9), r.IsDBNull(10) ? null : r.GetDecimal(10), r.GetString(11), r.GetString(12), r.IsDBNull(13) ? null : r.GetDecimal(13),
            r.IsDBNull(14) ? null : r.GetFieldValue<byte[]>(14), r.GetFieldValue<DateTimeOffset>(15), r.GetBoolean(16), r.GetBoolean(17)), c.In, c.UserId);
        var lines = batch.Add(LinesSql, static r => new ReceiptLineRow(r.GetInt16(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetDecimal(5), r.GetDecimal(6), r.GetString(7)), c.In, c.UserId);
        var sources = batch.Add(SourcesSql, static r => new SourceRow(r.GetGuid(0), r.GetGuid(1), r.GetInt16(2), r.GetString(3), r.GetString(4)), c.In, c.UserId);
        await batch.RunAsync(c.Ct);
        if (head.Items.Count != 1) return Error.NotFound();
        var h = head.Items[0];
        var money = new List<SumLine>(lines.Items.Count);
        foreach (var l in lines.Items) money.Add(new SumLine(l.Kind, l.Quantity, l.Amount));
        var sums = Sums.Of(money, h.Total, h.Subtotal, h.Rounding, h.Shop.Length > 0, h.Day is not null);
        var accepted = h.Accepted is { } a && sums.Difference is { } d && a == d && h.Fingerprint is { } f && f.AsSpan().SequenceEqual(Fingerprint.Of(h.Total, h.Currency, money));
        return new ReceiptView(h.Id, h.Version, h.State, h.Kind, h.Shop, h.Day, h.Time, h.Currency, h.Total, h.Payment, h.Source, h.Accepted, accepted, h.CanWrite, h.Shared, h.CreatedAt, lines.Items, sums, sources.Items);
    }
}
