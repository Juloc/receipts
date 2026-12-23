using System.Globalization;
using Base.Core;
using Base.Data;

namespace Receipts.Receipts;

/// <summary>What the AI's lists ask for: the person's OWN live receipts (never a shared one), newest day first, one page by cursor.</summary>
internal sealed record AiListFilter(DateOnly? From = null, DateOnly? To = null, IReadOnlyList<string>? States = null, IReadOnlyList<string>? Words = null, string? After = null, int Limit = 50);

internal static class AiList
{
    // $1 person, $2/$3 first and last day or null, $4 states or null, $5 search patterns or null (each must be in the shop or in a line), $6/$7 cursor, $8 first page, $9 limit
    private const string Sql = $"""
        select r.id, r.version, r.state, to_char(r.day, 'YYYY-MM-DD'), to_char(r.time, 'HH24:MI'), coalesce(s.name, r.shop_text, ''), r.total::text, r.currency, r.reasons,
               (select count(*) from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id), r.sort_day
        from receipts r left join shops s on s.id = r.shop_id
        where r.user_id = $1 and r.deleted_at is null and not {ReceiptStore.EmptyCaptureSql}
          and ($2::date is null or r.sort_day >= $2) and ($3::date is null or r.sort_day <= $3) and ($4::text[] is null or r.state = any($4))
          and ($5::text[] is null or not exists (select 1 from unnest($5) w where not (coalesce(s.name, r.shop_text, '') ilike w escape '\'
                 or exists (select 1 from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id and l.name ilike w escape '\'))))
          and ($8::boolean or r.sort_day < $6::date or (r.sort_day = $6::date and r.id > $7::uuid))
        order by r.sort_day desc, r.id limit $9
        """;

    public static async ValueTask<AiReceiptRows> ReadAsync(SqlScope sql, Guid user, AiListFilter f, Func<string, string>? words, CancellationToken ct)
    {
        var first = true;
        DateOnly day = default;
        Guid id = default;
        if (Cursor.TryDecode(f.After, 2, out var parts) && DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) && Guid.TryParseExact(parts[1], "N", out id)) first = false;
        var patterns = f.Words?.Select(w => "%" + w.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%").ToArray();
        var rows = await sql.QueryAsync(Sql, r => (Row: new AiReceiptRow(r.GetGuid(0), r.GetInt32(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5),
                r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7).Trim(), words is null ? r.GetFieldValue<string[]>(8) : [.. r.GetFieldValue<string[]>(8).Select(words)], (int)r.GetInt64(9)),
            SortDay: r.GetFieldValue<DateOnly>(10)), ct, user, f.From, f.To, f.States?.ToArray(), patterns, day, id, first, f.Limit + 1);
        var next = rows.Count > f.Limit ? Cursor.Encode(rows[f.Limit - 1].SortDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rows[f.Limit - 1].Row.Id.ToString("N")) : null;
        return new AiReceiptRows([.. rows.Take(f.Limit).Select(r => r.Row)], next);
    }
}
