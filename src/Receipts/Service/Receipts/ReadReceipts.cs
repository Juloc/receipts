using System.Globalization;
using Base.Core;
using Base.Service;
using Npgsql;

namespace Receipts.Receipts;

/// <summary>
/// One bounded page of the receipts a person may see (their own and those shared with them, through <c>visible_receipts</c>), newest day first, by cursor (LIST-01): one month, an optional state, an optional search in the
/// shop and the line names. The day sums for the days on the page come in the same statement as a column of each row, so the list is one trip. Never a count of all receipts.
/// </summary>
[NoTool("the AI lists receipts through read_receipts and search_receipts, its own only")]
public sealed class ReadReceipts(TimeProvider clock, Zones zones) : Service<ReceiptsQuery, ReceiptList>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    public const int MaxRows = 50;

    // f: what matches the month, the state and the search; page: the next rows of it after the cursor; the last column is the sum of the day among the matching receipts of the same currency.
    // $1 person, $2 first day, $3 first day after the month, $4 state or null, $5 search pattern or null, $6/$7 cursor (day, id), $8 first page, $9 limit.
    private const string Sql = $"""
        with f as materialized (
            select r.id, r.user_id, r.state, r.day, r.sort_day, r.total, r.currency, coalesce(s.name, r.shop_text, '') as shop, r.reasons[1] as reason, (r.state = 'reading' and not r.read_due) as unfinished
            from visible_receipts($1) r left join shops s on s.id = r.shop_id
            where r.sort_day >= $2::date and r.sort_day < $3::date and ($4::text is null or r.state = $4 and ($4 <> 'reading' or r.read_due))
              and not {ReceiptStore.EmptyCaptureSql}
              and ($5::text is null or coalesce(s.name, r.shop_text, '') ilike $5 escape '\'
                   or exists (select 1 from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id and l.name ilike $5 escape '\'))
        ), page as (
            select * from f where $8::boolean or f.sort_day < $6::date or (f.sort_day = $6::date and f.id > $7::uuid)
            order by f.sort_day desc, f.id limit $9
        )
        select p.id, p.shop, p.day, p.sort_day, p.total, p.currency,
               (select count(*) from receipt_lines l where l.receipt_id = p.id and l.user_id = p.user_id), p.state, p.user_id <> $1,
               (select sum(x.total) from f x where x.sort_day = p.sort_day and x.currency = p.currency),
               case when p.state in ('to_check', 'failed') then p.reason end, p.unfinished
        from page p order by p.sort_day desc, p.id
        """;

    private static ReceiptListRow Row(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetFieldValue<DateOnly>(2), r.GetFieldValue<DateOnly>(3), r.IsDBNull(4) ? null : r.GetDecimal(4),
        r.GetString(5).Trim(), (int)r.GetInt64(6), r.GetString(7), r.GetBoolean(8), r.IsDBNull(9) ? null : r.GetDecimal(9), r.IsDBNull(10) ? null : r.GetString(10), r.GetBoolean(11));

    /// <summary>The text between percent signs, with the signs of the pattern itself taken literally.</summary>
    private static string? Pattern(string? search) =>
        string.IsNullOrWhiteSpace(search) ? null : "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    private static string CursorOf(ReceiptListRow r) => Cursor.Encode(r.SortDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), r.Id.ToString("N"));

    protected override async ValueTask<Result<ReceiptList>> Run(Call<ReceiptsQuery> c)
    {
        var limit = Math.Clamp(c.In.Limit, 1, MaxRows);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zones.For(c.Caller)).DateTime);
        var from = DateOnly.TryParseExact(c.In.Month, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m) && m.Year is >= 1990 and <= 2100 ? m : new DateOnly(today.Year, today.Month, 1);
        var state = c.In.State is not (null or "all") && ReceiptStates.Filters.Contains(c.In.State) ? c.In.State : null;
        var search = c.In.Search is { Length: > 100 } text ? text[..100] : c.In.Search;
        var first = true;
        DateOnly cursorDay = default;
        Guid cursorId = default;
        if (Cursor.TryDecode(c.In.After, 2, out var parts) && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out cursorDay) && Guid.TryParseExact(parts[1], "N", out cursorId)) first = false;
        var rows = await c.Sql.QueryAsync(Sql, Row, c.Ct, c.UserId, from, from.AddMonths(1), state, Pattern(search), cursorDay, cursorId, first, limit + 1);
        return new ReceiptList(Page<ReceiptListRow>.From(rows, limit, CursorOf));
    }
}
