using System.Net;
using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.DependencyInjection;
using Receipts.Learnings;
using Receipts.Reading;
using Receipts.Receipts;

namespace Receipts.Tests;

/// <summary>
/// What a person's confirm teaches, in the database (milestone 3): nothing crosses persons except the profile of a built-in chain, "auto" and the AI teach nothing, and a person deletes what is theirs.
/// (A part of the class of the page tests, which holds the helpers.)
/// </summary>
public partial class ReceiptPagesTests
{
    /// <summary>A line as the reading or a person left it.</summary>
    private sealed record Stored(string Raw, string Name, decimal Amount, string Origin = "parser", string Kind = "item");

    /// <summary>A line the person corrected (a misread word), one as read, and a discount.</summary>
    private static readonly Stored[] Corrected =
    [
        new("TOMATFN 1,99 B", "TOMATEN", 1.99m, "person"),
        new("HOFMILCH 1,29 B", "HOFMILCH", 1.29m),
        new("HOFBONUS -0,50", "HOFBONUS", -0.50m, Kind: "discount"),
    ];

    /// <summary>A read receipt that waits, written by SQL as the reading writes it.</summary>
    private static async Task<Guid> Waits(AppKit kit, Person who, Guid? shop, string shopText = "Hofladen Beispiel", Stored[]? lines = null, string reader = "text")
    {
        lines ??= Corrected;
        var id = Guid.NewGuid();
        var layout = JsonSerializer.Serialize(new LayoutSample(shopText, "de000000050", shop, "summe", null, null, [], [], []), JsonSerializerOptions.Web);
        await Exec(kit, """
            insert into receipts (id, user_id, state, source, reader, shop_id, shop_text, shop_origin, layout, day, sort_day, currency, total, reasons, created_at, updated_at)
            values ($1, $2, 'to_check', 'photo', $3, $4, $5, 'parser', $6::jsonb, current_date, current_date, 'EUR', $7, '{}', now(), now())
            """, id, who.Id, reader, shop is { } s ? s : DBNull.Value, shopText, layout, lines.Sum(l => l.Amount));
        for (var i = 0; i < lines.Length; i++)
            await Exec(kit, "insert into receipt_lines (id, receipt_id, user_id, position, kind, raw, name, amount, origin) values (gen_random_uuid(), $1, $2, $3, $4, $5, $6, $7, $8)",
                id, who.Id, (short)i, lines[i].Kind, lines[i].Raw, lines[i].Name, lines[i].Amount, lines[i].Origin);
        return id;
    }

    private static async Task Confirm(AppKit kit, Person who, Guid receipt)
    {
        var version = await Scalar<int>(kit, "select version from receipts where id = $1", receipt);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, who, "/r/" + receipt, new() { ["version"] = version.ToString(), ["act"] = "confirm" })).StatusCode);
    }

    private static async Task<Learned> ForParser(AppKit kit, Guid person)
    {
        await using var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<DataSources>().Write, default);
        return await LearningStore.ForParserAsync(tx, person, default);
    }

    private static async Task<Result<TOut>> Ask<TService, TIn, TOut>(AppKit kit, Person who, TIn input) where TService : Service<TIn, TOut>
    {
        await using var scope = kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        await request.ResolveCallerAsync(who.Cookie, default);
        return await request.Run(kit.App.Services.GetRequiredService<TService>(), input, default);
    }

    private static async Task<LearnedView> Learnt(AppKit kit, Person who) => (await Ask<ReadLearned, LearnedQuery, LearnedView>(kit, who, new LearnedQuery())).Value;

    private static Task<long> Learnings(AppKit kit, Guid person) => Scalar<long>(kit,
        "select (select count(*) from shop_signs where user_id = $1) + (select count(*) from line_fixes where user_id = $1) + (select count(*) from token_fixes where user_id = $1)", person);

    [Fact]
    public async Task Nothing_learned_crosses_persons()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        await Confirm(kit, a, await Waits(kit, a, null));                                  // a shop of A's own
        await Confirm(kit, a, await Waits(kit, a, CorpusReceipt.Markt, "Muster-Markt"));   // a built-in chain

        var of = await ForParser(kit, a.Id);
        var own = await Scalar<Guid>(kit, "select id from shops where user_id = $1", a.Id);
        Assert.Contains(of.Signs, s => s.ShopId == own);
        Assert.NotEmpty(of.LineFixes);
        Assert.NotEmpty(of.TokenFixes);
        var other = await ForParser(kit, b.Id);
        Assert.DoesNotContain(other.Signs, s => s.ShopId == own || s.ValueNorm == "de000000050");
        Assert.Empty(other.LineFixes);
        Assert.Empty(other.TokenFixes);
        Assert.DoesNotContain(other.Profiles, p => p.ShopId == own);

        var seen = await Learnt(kit, b);
        Assert.Empty(seen.Signs);
        Assert.Empty(seen.LineFixes);
        Assert.Empty(seen.TokenFixes);
        var mine = await Learnt(kit, a);
        var count = await Learnings(kit, a.Id);
        var sign = mine.Signs[0].Id;
        var line = new LineFixKey(mine.LineFixes[0].ShopId, mine.LineFixes[0].RawNorm);
        var word = new TokenFixKey(mine.TokenFixes[0].ShopId, mine.TokenFixes[0].Wrong, mine.TokenFixes[0].Right);
        Assert.Equal("not_found", (await Ask<DeleteLearnedSign, Guid, None>(kit, b, sign)).Error!.Code);
        Assert.Equal("not_found", (await Ask<DeleteLineFix, LineFixKey, None>(kit, b, line)).Error!.Code);
        Assert.Equal("not_found", (await Ask<DeleteTokenFix, TokenFixKey, None>(kit, b, word)).Error!.Code);
        Assert.Equal(count, await Learnings(kit, a.Id));
        Assert.True((await Ask<DeleteLearnedSign, Guid, None>(kit, a, sign)).Ok);
        Assert.True((await Ask<DeleteLineFix, LineFixKey, None>(kit, a, line)).Ok);
        Assert.True((await Ask<DeleteTokenFix, TokenFixKey, None>(kit, a, word)).Ok);
        Assert.Equal(count - 3, await Learnings(kit, a.Id));

        // the other direction
        await Confirm(kit, b, await Waits(kit, b, null, "Kiosk Probe", [new("WURSTEL 2,00 B", "WUERSTEL", 2.00m, "person")]));
        Assert.DoesNotContain((await ForParser(kit, a.Id)).LineFixes, f => f.RawNorm == "wurstel");
        Assert.DoesNotContain((await Learnt(kit, a)).LineFixes, f => f.RawNorm == "wurstel");

        // B confirms a receipt of A that is shared with the right to write: it teaches its owner
        var shared = await Waits(kit, a, null, "Marktstand Probe", [new("EIFR 3,00 B", "EIER", 3.00m, "person")]);
        await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, true)", shared, b.Id);
        var before = await Learnings(kit, b.Id);
        await Confirm(kit, b, shared);
        Assert.Contains((await ForParser(kit, a.Id)).LineFixes, f => f.RawNorm == "eifr");
        Assert.Equal(before, await Learnings(kit, b.Id));
    }

    [Fact]
    public async Task A_chain_profile_is_the_only_shared_thing_and_holds_no_text_of_a_line()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        foreach (var who in new[] { a, b, a }) await Confirm(kit, who, await Waits(kit, who, CorpusReceipt.Markt, "Muster-Markt"));
        var c = await kit.AddPersonAsync("Person C", "member");

        var profile = Assert.Single((await ForParser(kit, c.Id)).Profiles);
        Assert.Equal(CorpusReceipt.Markt, profile.ShopId);
        Assert.Equal(["hofbonus"], profile.DiscountWords);
        var json = await Scalar<string>(kit, "select profile::text from shop_profiles where shop_id = $1", CorpusReceipt.Markt);
        foreach (var text in new[] { "tomat", "hofmilch", "muster" }) Assert.DoesNotContain(text, json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(json, char.IsDigit);
        Assert.Equal(0, await Learnings(kit, c.Id));
    }

    [Fact]
    public async Task Auto_and_the_AI_teach_nothing()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        const string all = "select (select count(*) from shop_signs where user_id is not null) + (select count(*) from line_fixes) + (select count(*) from token_fixes) + (select count(*) from shop_profiles)";
        for (var i = 0; i < 3; i++)
        {
            var id = await Waits(kit, a, CorpusReceipt.Markt, "Muster-Markt");
            await using var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<DataSources>().Write, default);
            var row = (await ReceiptStore.LockAsync(tx, id, a.Id, default))!;
            var (sums, print) = ReceiptStore.Weigh(row, await ReceiptStore.LinesAsync(tx, id, a.Id, default));
            await ReceiptStore.ConfirmAsync(tx, id, row, sums, print, "auto", null, DateTimeOffset.UtcNow, default);
            await tx.CommitAsync(default);
        }
        Assert.Equal(0, await Scalar<long>(kit, all));

        Stored[] ai = [.. Corrected.Select(l => l with { Origin = "ai" })];
        for (var i = 0; i < 3; i++) await Confirm(kit, a, await Waits(kit, a, CorpusReceipt.Markt, "Muster-Markt", ai, "ai_text"));
        Assert.Equal(0, await Scalar<long>(kit, "select (select count(*) from line_fixes) + (select count(*) from token_fixes)"));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from shop_profiles"));       // a receipt of the AI's text never enters a profile
    }

    [Fact]
    public async Task A_shop_put_right_on_a_confirmed_receipt_replaces_what_its_signs_said()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await Waits(kit, a, null, "Hofladen Beispiel", [new("HOFMILCH 1,29 B", "HOFMILCH", 1.29m), new("Tomaten 1,99 B", "Tomaten", 1.99m)]);
        await Confirm(kit, a, id);
        const string signs = "select string_agg(distinct k.name, ',') from shop_signs s join shops k on k.id = s.shop_id where s.user_id = $1";
        Assert.Equal("Hofladen Beispiel", await Scalar<string>(kit, signs, a.Id));

        var form = new Dictionary<string, string>
        {
            ["version"] = (await Scalar<int>(kit, "select version from receipts where id = $1", id)).ToString(), ["act"] = "save", ["shop"] = "Bauernmarkt Muster", ["day"] = DateTime.UtcNow.ToString("yyyy-MM-dd"), ["time"] = "",
            ["kind"] = "receipt", ["payment"] = "", ["currency"] = "EUR", ["total"] = "3,28",
            ["l0_kind"] = "item", ["l0_name"] = "HOFMILCH", ["l0_qty"] = "1", ["l0_unit"] = "", ["l0_amount"] = "1,29",
            ["l1_kind"] = "item", ["l1_name"] = "Tomaten", ["l1_qty"] = "1", ["l1_unit"] = "", ["l1_amount"] = "1,99",
        };
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);

        Assert.Equal("confirmed", await Scalar<string>(kit, "select state from receipts where id = $1", id));
        Assert.Equal("Bauernmarkt Muster", await Scalar<string>(kit, signs, a.Id));                 // the next receipt with this header is read as the right shop
        Assert.Equal("Bauernmarkt Muster", await Scalar<string>(kit, "select k.name from receipts r join shops k on k.id = r.shop_id where r.id = $1", id));
    }

    [Fact]
    public async Task A_save_keeps_the_printed_line_and_emptying_the_bin_forgets_the_signs_of_a_deleted_receipt()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await Waits(kit, a, null, "Hofladen Beispiel", [new("HOFMILCH 1,29 B", "HOFMILCH", 1.29m), new("TOMATFN 1,99 B", "TOMATFN", 1.99m)]);
        var form = new Dictionary<string, string>
        {
            ["version"] = "1", ["act"] = "confirm", ["shop"] = "Hofladen Beispiel", ["day"] = DateTime.UtcNow.ToString("yyyy-MM-dd"), ["time"] = "", ["kind"] = "receipt", ["payment"] = "", ["currency"] = "EUR", ["total"] = "3,28",
            ["l0_kind"] = "item", ["l0_name"] = "HOFMILCH", ["l0_qty"] = "1", ["l0_unit"] = "", ["l0_amount"] = "1,29",
            ["l1_kind"] = "item", ["l1_name"] = "Tomaten", ["l1_qty"] = "1", ["l1_unit"] = "", ["l1_amount"] = "1,99",
        };
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);

        const string line = "select raw || '|' || origin from receipt_lines where receipt_id = $1 and position = $2";
        Assert.Equal("HOFMILCH 1,29 B|parser", await Scalar<string>(kit, line, id, (short)0));
        Assert.Equal("TOMATFN 1,99 B|person", await Scalar<string>(kit, line, id, (short)1));
        Assert.Equal("parser", await Scalar<string>(kit, "select shop_origin from receipts where id = $1", id));     // the same name is not a new word about the shop
        Assert.Equal("Tomaten", await Scalar<string>(kit, "select name from line_fixes where user_id = $1 and raw_norm = 'tomatfn'", a.Id));
        Assert.Equal(2, await Scalar<long>(kit, "select count(*) from shop_signs where source_receipt = $1", id));

        Assert.Equal(HttpStatusCode.SeeOther, (await Step(kit, a, id, "delete")).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/bin/empty", [])).StatusCode);
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from shop_signs where user_id = $1", a.Id));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from line_fixes where user_id = $1", a.Id));
    }

    [Fact]
    public async Task Only_an_administrator_resets_the_profile_of_a_chain()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var made = await kit.AddPersonAsync("Admin", "admin");
        var admin = new Person(made.Id, made.Token);
        for (var i = 0; i < 3; i++) await Confirm(kit, a, await Waits(kit, a, CorpusReceipt.Markt, "Muster-Markt"));
        for (var i = 0; i < 3; i++) await Confirm(kit, a, await Waits(kit, a, null));
        var own = await Scalar<Guid>(kit, "select id from shops where user_id = $1", a.Id);
        Assert.Equal(2, (await Learnt(kit, a)).Profiles.Count);

        Assert.False((await Ask<ResetShopProfile, Guid, None>(kit, a, CorpusReceipt.Markt)).Ok);
        Assert.Equal("not_found", (await Ask<ResetShopProfile, Guid, None>(kit, admin, own)).Error!.Code);
        Assert.Equal(2, await Scalar<long>(kit, "select count(*) from shop_profiles"));
        Assert.True((await Ask<ResetShopProfile, Guid, None>(kit, admin, CorpusReceipt.Markt)).Ok);
        Assert.Equal(own, await Scalar<Guid>(kit, "select shop_id from shop_profiles"));
    }
}
