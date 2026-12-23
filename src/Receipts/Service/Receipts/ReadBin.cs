using System.Globalization;
using Base.Core;
using Base.Data;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>One bounded page of the person's own receipts in the bin, newest deletion first, by cursor (LIST-01). Another person's receipt never shows (the bin is the owner's), and what is older than the bin keeps is gone.</summary>
[NoTool("the AI restores by id; the bin page is the person's")]
public sealed class ReadBin(TimeProvider clock) : Service<string, BinList>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.write");

    public const int MaxRows = 50;

    protected override async ValueTask<Result<BinList>> Run(Call<string> c)
    {
        var first = true;
        DateTimeOffset at = default;
        Guid after = default;
        if (Cursor.TryDecode(c.In.Length == 0 ? null : c.In, 2, out var parts) && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) && ticks <= DateTime.MaxValue.Ticks && Guid.TryParseExact(parts[1], "N", out after))
        {
            at = new DateTimeOffset(ticks, TimeSpan.Zero);
            first = false;
        }
        var rows = await c.Sql.QueryAsync($"""
            select r.id, coalesce(s.name, r.shop_text, ''), r.day, r.total, r.currency, r.deleted_at, r.deleted_by, u.name
            from receipts r left join shops s on s.id = r.shop_id join users u on u.id = r.user_id
            where r.user_id = $1 and r.deleted_at is not null and r.deleted_at > $2 and not {ReceiptStore.EmptyCaptureSql}
              and ($3::boolean or r.deleted_at < $4 or (r.deleted_at = $4 and r.id > $5::uuid))
            order by r.deleted_at desc, r.id limit $6
            """, static r => new BinRow(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetFieldValue<DateOnly>(2), r.IsDBNull(3) ? null : r.GetDecimal(3), r.GetString(4).Trim(),
                r.GetFieldValue<DateTimeOffset>(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7)), c.Ct, c.UserId, clock.GetUtcNow() - Bin.Keep, first, at, after, MaxRows + 1);
        return new BinList(Page<BinRow>.From(rows, MaxRows, static r => Cursor.Encode(r.DeletedAt.UtcTicks.ToString(CultureInfo.InvariantCulture), r.Id.ToString("N"))));
    }
}
