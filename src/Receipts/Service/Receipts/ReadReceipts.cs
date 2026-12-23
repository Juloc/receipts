using System.Globalization;
using Base.Core;
using Base.Service;
using Npgsql;

namespace Receipts.Receipts;

/// <summary>
/// One bounded page of the receipts a person may see (their own and those shared with them, through <c>visible_receipts</c>), newest day first, by cursor (LIST-01): one month (with a search: all months), an optional state, an optional search in the
/// shop and the line names. The day sums for the days on the page come in the same statement as a column of each row, and the counts of the chips as a second statement of the same trip. Never a count of all receipts.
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
            where ($2::date is null or r.sort_day >= $2) and ($3::date is null or r.sort_day < $3) and ($4::text is null or r.state = $4 and ($4 <> 'reading' or r.read_due))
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

    // the numbers on the filter chips: the month or the search, whatever state is chosen. $1 person, $2 first day, $3 first day after the month (both null while searching), $4 search pattern or null.
    private const string CountsSql = $"""
        select count(*), count(*) filter (where r.state = 'to_check'), count(*) filter (where r.state = 'reading' and r.read_due), count(*) filter (where r.state = 'failed')
        from visible_receipts($1) r left join shops s on s.id = r.shop_id
        where ($2::date is null or r.sort_day >= $2) and ($3::date is null or r.sort_day < $3) and not {ReceiptStore.EmptyCaptureSql}
          and ($4::text is null or coalesce(s.name, r.shop_text, '') ilike $4 escape '\'
               or exists (select 1 from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id and l.name ilike $4 escape '\'))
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
        // a search looks through all months
        var pattern = Pattern(search);
        DateOnly? start = pattern is null ? from : null, end = pattern is null ? from.AddMonths(1) : null;
        var batch = c.Sql.Batch();
        var rows = batch.Add(Sql, Row, c.UserId, start, end, state, pattern, cursorDay, cursorId, first, limit + 1);
        var counts = batch.Add(CountsSql, static r => new ReceiptCounts((int)r.GetInt64(0), (int)r.GetInt64(1), (int)r.GetInt64(2), (int)r.GetInt64(3)), c.UserId, start, end, pattern);
        await batch.RunAsync(c.Ct);
        return new ReceiptList(Page<ReceiptListRow>.From(rows.Items, limit, CursorOf), counts.Items[0]);
    }
}
