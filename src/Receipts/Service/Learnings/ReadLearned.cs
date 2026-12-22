using System.Text.Json;
using Base.Core;
using Base.Service;
using Receipts.Reading;

namespace Receipts.Learnings;

/// <summary>What was learned for the person: their own signs and fixes (built-in signs are not listed) and the profiles of the chains and of their own shops. One trip, a page of each list at a time (<c>Offset</c>, <c>Limit</c>; <c>More</c> says a list goes on).</summary>
[Tool]
public sealed class ReadLearned : Service<LearnedQuery, LearnedView>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    private const string SignsSql = """
        select g.id, g.shop_id, s.name, g.kind, g.value_norm from shop_signs g join shops s on s.id = g.shop_id
        where g.user_id = $1 and ($2::uuid is null or g.shop_id = $2) order by s.name, g.kind, g.value_norm, g.id offset $3 limit $4
        """;

    private const string LineFixesSql = """
        select f.shop_id, s.name, f.raw_norm, f.name, f.kind, f.seen, f.last_at from line_fixes f join shops s on s.id = f.shop_id
        where f.user_id = $1 and ($2::uuid is null or f.shop_id = $2) order by f.last_at desc, f.raw_norm, f.shop_id offset $3 limit $4
        """;

    private const string TokenFixesSql = """
        select f.shop_id, s.name, f.wrong, f."right", f.seen, f.last_at from token_fixes f join shops s on s.id = f.shop_id
        where f.user_id = $1 and ($2::uuid is null or f.shop_id = $2) order by f.last_at desc, f.wrong, f."right", f.shop_id offset $3 limit $4
        """;

    private const string ProfilesSql = """
        select p.shop_id, s.name, s.user_id is null, p.from_receipts, p.updated_at, p.profile::text from shop_profiles p join shops s on s.id = p.shop_id
        where (s.user_id is null or s.user_id = $1) and ($2::uuid is null or p.shop_id = $2) and p.version = $3 order by s.name, p.shop_id offset $4 limit $5
        """;

    protected override async ValueTask<Result<LearnedView>> Run(Call<LearnedQuery> c)
    {
        var batch = c.Sql.Batch();
        // one row more than asked says whether a next page follows
        var (skip, take) = (Math.Max(0, c.In.Offset), Math.Clamp(c.In.Limit, 1, LearnedQuery.MaxLimit));
        var signs = batch.Add(SignsSql, static r => new LearnedSignRow(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4)), c.UserId, c.In.ShopId, skip, take + 1);
        var lines = batch.Add(LineFixesSql, static r => new LineFixRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetFieldValue<DateTimeOffset>(6)), c.UserId, c.In.ShopId, skip, take + 1);
        var words = batch.Add(TokenFixesSql, static r => new TokenFixRow(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetFieldValue<DateTimeOffset>(5)), c.UserId, c.In.ShopId, skip, take + 1);
        var profiles = batch.Add(ProfilesSql, static r => new ProfileRow(r.GetGuid(0), r.GetString(1), r.GetBoolean(2), r.GetInt32(3), r.GetFieldValue<DateTimeOffset>(4),
            JsonSerializer.Deserialize<ShopProfile>(r.GetString(5), JsonSerializerOptions.Web)! with { ShopId = r.GetGuid(0) }), c.UserId, c.In.ShopId, ShopProfile.Version, skip, take + 1);
        await batch.RunAsync(c.Ct);
        var more = signs.Items.Count > take || lines.Items.Count > take || words.Items.Count > take || profiles.Items.Count > take;
        return new LearnedView([.. signs.Items.Take(take)], [.. lines.Items.Take(take)], [.. words.Items.Take(take)], [.. profiles.Items.Take(take)], more);
    }
}
