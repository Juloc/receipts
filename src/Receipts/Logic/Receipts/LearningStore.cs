using System.Text.Json;
using Base.Data;
using Receipts.Reading;

namespace Receipts.Receipts;

/// <summary>
/// What a person's confirm teaches, in the database (ARCHITECTURE section 4). It takes a transaction and never opens one (SVC-01). Every statement names the owner of the receipt or the person (DATA-03),
/// with one exception that is marked: the profile of a built-in chain.
/// </summary>
internal static class LearningStore
{
    private const int MaxLineFixes = 5000;

    internal sealed record Head(string Kind, Guid? Shop, string? ShopText, string? Origin, string? Reader, string? Layout);

    /// <summary>Learns from a receipt that a person has just confirmed; called by <see cref="ReceiptStore.ConfirmAsync"/> alone, never for <c>auto</c> (R11).</summary>
    public static async ValueTask LearnAsync(SqlTx tx, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        if (await LearnShopAsync(tx, receipt, owner, now, ct) is not { } known) return;
        var (shop, head, layout) = known;

        var lines = await tx.QueryAsync("select raw, name, kind, item_id, origin from receipt_lines where receipt_id = $1 and user_id = $2 order by position",
            static r => new TaughtLine(r.IsDBNull(0) ? null : r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetGuid(3), r.GetString(4)), ct, receipt, owner);
        foreach (var f in Learning.LineFixesOf(shop, lines))
            await tx.ExecAsync("""
                insert into line_fixes (user_id, shop_id, raw_norm, item_id, name, kind, last_at) values ($1, $2, $3, $4, $5, $6, $7)
                on conflict (user_id, shop_id, raw_norm) do update set name = excluded.name, kind = excluded.kind, item_id = excluded.item_id, seen = line_fixes.seen + 1, last_at = excluded.last_at
                """, ct, owner, shop, f.RawNorm, f.ItemId, f.Name, f.Kind, now);
        foreach (var (wrong, right) in Learning.TokenPairsOf(lines))
            await tx.ExecAsync("""
                insert into token_fixes (user_id, shop_id, wrong, "right", last_at) values ($1, $2, $3, $4, $5)
                on conflict (user_id, shop_id, wrong, "right") do update set seen = token_fixes.seen + 1, last_at = excluded.last_at
                """, ct, owner, shop, wrong, right, now);

        if (head.Reader is not (Rungs.Text or Rungs.Ocr) || layout is null) return;
        await tx.ExecAsync("update receipts set layout = $3::jsonb where id = $1 and user_id = $2", ct, receipt, owner, JsonSerializer.Serialize(Learning.WithFrameWords(layout, lines), JsonSerializerOptions.Web));
        await RebuildProfileAsync(tx, shop, now, ct);
    }

    /// <summary>
    /// Learns the shop and its signs, and nothing of the lines. Also for a shop the person changes on a receipt that stays confirmed: a receipt that confirmed itself with the wrong shop is put right there, and never confirmed again.
    /// Null when the receipt has no shop anybody named.
    /// </summary>
    public static async ValueTask<(Guid Shop, Head Head, LayoutSample? Layout)?> LearnShopAsync(SqlTx tx, Guid receipt, Guid owner, DateTimeOffset now, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("select kind, shop_id, shop_text, shop_origin, reader, layout::text from receipts where id = $1 and user_id = $2",
            static r => new Head(r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5)), ct, receipt, owner);
        if (rows.Count != 1) return null;
        var head = rows[0];
        // a shop the person typed, or the printed name the parser found and they confirmed: their word either way
        if ((head.Shop ?? await ShopOfAsync(tx, receipt, owner, head, now, ct)) is not { } shop) return null;
        var layout = head.Layout is null ? null : JsonSerializer.Deserialize<LayoutSample>(head.Layout, JsonSerializerOptions.Web);

        if (layout is not null)
            foreach (var sign in Learning.SignsOf(layout, shop, head.Kind, head.Origin))
                await tx.ExecAsync("""
                    insert into shop_signs (id, shop_id, user_id, kind, value_norm, source_receipt)
                    select gen_random_uuid(), $1, $2, $3, $4, $5 where not exists (select 1 from shop_signs where user_id is null and kind = $3 and value_norm = $4)
                    on conflict (coalesce(user_id, '00000000-0000-0000-0000-000000000000'), kind, value_norm) do update set shop_id = excluded.shop_id, source_receipt = excluded.source_receipt
                      where $6 and shop_signs.shop_id <> excluded.shop_id
                    """, ct, sign.ShopId, owner, sign.Kind, sign.ValueNorm, receipt, head.Origin == "person");      // a shop the person picked corrects what the sign said before; else the wrong shop would come back, and confirm itself
        return (shop, head, layout);
    }

    /// <summary>The shop of a receipt that has only a name: a built-in chain or the owner's own shop of that name, else a new own one. Null when there is no name, or the name is nobody's word (the AI's, or unknown).</summary>
    private static async ValueTask<Guid?> ShopOfAsync(SqlTx tx, Guid receipt, Guid owner, Head head, DateTimeOffset now, CancellationToken ct)
    {
        if (head.Origin is not ("person" or "parser") || head.ShopText is not { } text || ReceiptParser.Norm(text) is not { Length: > 0 } norm) return null;
        var shops = await tx.QueryAsync("select id, name from shops where user_id is null or user_id = $1 order by user_id nulls first, created_at",
            static r => (Id: r.GetGuid(0), Name: r.GetString(1)), ct, owner);
        var id = shops.Where(s => ReceiptParser.Norm(s.Name) == norm).Select(s => (Guid?)s.Id).FirstOrDefault();
        if (id is null)
        {
            id = Guid.NewGuid();
            await tx.ExecAsync("insert into shops (id, user_id, name, created_at) values ($1, $2, $3, $4)", ct, id, owner, text.Trim(), now);
        }
        await tx.ExecAsync("update receipts set shop_id = $3 where id = $1 and user_id = $2", ct, receipt, owner, id);
        return id;
    }

    // forgetting one learned thing, for the delete services and the AI alike: the row as it was (json), or null when the person has no such row
    public static async ValueTask<string?> ForgetSignAsync(SqlTx tx, Guid person, Guid id, CancellationToken ct) =>
        (await tx.QueryAsync("delete from shop_signs g where id = $1 and user_id = $2 returning to_jsonb(g)::text", static r => r.GetString(0), ct, id, person)).FirstOrDefault();

    public static async ValueTask<string?> ForgetLineFixAsync(SqlTx tx, Guid person, Guid shop, string rawNorm, CancellationToken ct) =>
        (await tx.QueryAsync("delete from line_fixes f where user_id = $1 and shop_id = $2 and raw_norm = $3 returning to_jsonb(f)::text", static r => r.GetString(0), ct, person, shop, rawNorm)).FirstOrDefault();

    public static async ValueTask<string?> ForgetTokenFixAsync(SqlTx tx, Guid person, Guid shop, string wrong, string right, CancellationToken ct) =>
        (await tx.QueryAsync("""delete from token_fixes f where user_id = $1 and shop_id = $2 and wrong = $3 and "right" = $4 returning to_jsonb(f)::text""", static r => r.GetString(0), ct, person, shop, wrong, right)).FirstOrDefault();

    /// <summary>The parser's inputs for one person: the built-in and their own signs, their own fixes, the profiles of the chains and of their own shops.</summary>
    public static async ValueTask<Learned> ForParserAsync(SqlTx tx, Guid person, CancellationToken ct)
    {
        var signs = await tx.QueryAsync("select shop_id, kind, value_norm from shop_signs where user_id is null or user_id = $1 order by user_id nulls last, value_norm",
            static r => new ShopSign(r.GetGuid(0), r.GetString(1), r.GetString(2)), ct, person);
        var lines = await tx.QueryAsync("select shop_id, raw_norm, name, kind, item_id from line_fixes where user_id = $1 order by last_at desc limit $2",
            static r => new LineFix(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetGuid(4)), ct, person, MaxLineFixes);
        var words = await tx.QueryAsync("""select shop_id, wrong, "right", seen from token_fixes where user_id = $1""",
            static r => new TokenFix(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetInt32(3)), ct, person);
        var profiles = await tx.QueryAsync("""
            select p.shop_id, p.profile::text from shop_profiles p join shops s on s.id = p.shop_id where (s.user_id is null or s.user_id = $1) and p.version = $2
            """, static r => JsonSerializer.Deserialize<ShopProfile>(r.GetString(1), JsonSerializerOptions.Web)! with { ShopId = r.GetGuid(0) }, ct, person, ShopProfile.Version);
        return new Learned(signs, lines, words, profiles);
    }

    /// <summary>The profile of a shop from its last receipts that a person confirmed and that were read by text or OCR; only the column <c>layout</c> is read.</summary>
    public static async ValueTask RebuildProfileAsync(SqlTx tx, Guid shopId, DateTimeOffset now, CancellationToken ct)
    {
        // THE ONE EXCEPTION TO DATA-03 (ARCHITECTURE section 4, decision 10): a built-in chain (s.user_id is null) learns from every person's receipts. Only the layout is read, which holds no item text and no amount.
        // An own shop learns from its owner's receipts alone.
        var samples = await tx.QueryAsync("""
            select r.layout::text from receipts r join shops s on s.id = r.shop_id
            where r.shop_id = $1 and (s.user_id is null or r.user_id = s.user_id) and r.deleted_at is null and r.confirmed_by = 'person' and r.reader in ('text','ocr') and r.layout is not null
            order by r.confirmed_at desc limit $2
            """, static r => JsonSerializer.Deserialize<LayoutSample>(r.GetString(0), JsonSerializerOptions.Web)!, ct, shopId, Learning.LastReceipts);
        if (Learning.Rebuild(shopId, samples) is not { } profile)
        {
            await tx.ExecAsync("delete from shop_profiles where shop_id = $1", ct, shopId);
            return;
        }
        await tx.ExecAsync("""
            insert into shop_profiles (shop_id, profile, version, from_receipts, updated_at) values ($1, $2::jsonb, $3, $4, $5)
            on conflict (shop_id) do update set profile = excluded.profile, version = excluded.version, from_receipts = excluded.from_receipts, updated_at = excluded.updated_at
            """, ct, shopId, JsonSerializer.Serialize(profile, JsonSerializerOptions.Web), ShopProfile.Version, samples.Count, now);
    }
}
