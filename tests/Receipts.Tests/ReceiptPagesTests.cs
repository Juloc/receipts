using System.Net;
using System.Text.RegularExpressions;
using Npgsql;

namespace Receipts.Tests;

/// <summary>
/// The receipt pages as a browser uses them: a person makes a receipt, saves it, accepts a difference and confirms it; another person never sees or changes it (DATA-03). The pages are asked over HTTP with a session and the form token,
/// so the guard, the permission and the services are the real ones.
/// </summary>
public partial class ReceiptPagesTests
{
    [GeneratedRegex("name=\"_token\" value=\"([^\"]+)\"")]
    private static partial Regex TokenField();

    [GeneratedRegex("name=\"version\" value=\"(\\d+)\"")]
    private static partial Regex VersionField();

    private sealed record Person(Guid Id, string Cookie);

    private static async Task<(AppKit Kit, Person A, Person B)> StartAsync()
    {
        var kit = await AppKit.StartAsync();
        var a = await kit.AddPersonAsync("Person A", "member");
        var b = await kit.AddPersonAsync("Person B", "member");
        return (kit, new Person(a.Id, a.Token), new Person(b.Id, b.Token));
    }

    private static async Task<string> TokenOf(AppKit kit, Person who)
    {
        var page = await kit.Client.SendAsync(kit.Get("/r/new", who.Cookie));
        return TokenField().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> Post(AppKit kit, Person who, string path, Dictionary<string, string> fields)
    {
        fields["_token"] = await TokenOf(kit, who);
        var request = kit.Get(path, who.Cookie);
        request.Method = HttpMethod.Post;
        request.Headers.Add("Origin", "http://localhost");
        request.Content = new FormUrlEncodedContent(fields);
        return await kit.Client.SendAsync(request);
    }

    private static async Task<Guid> MakeReceipt(AppKit kit, Person who)
    {
        var made = await Post(kit, who, "/r/new", new() { ["kind"] = "receipt", ["currency"] = "EUR" });
        Assert.Equal(HttpStatusCode.SeeOther, made.StatusCode);
        return Guid.Parse(made.Headers.Location!.OriginalString["/r/".Length..]);
    }

    private static async Task<int> VersionOf(AppKit kit, Person who, Guid id) =>
        int.Parse(VersionField().Match(await (await kit.Client.SendAsync(kit.Get("/r/" + id, who.Cookie))).Content.ReadAsStringAsync()).Groups[1].Value);

    /// <summary>The head and one line, as the form posts them; <paramref name="line"/> is the amount of the line, <paramref name="total"/> the total on the receipt.</summary>
    private static Dictionary<string, string> Form(int version, string total, string line, string act = "save") => new()
    {
        ["version"] = version.ToString(), ["act"] = act, ["shop"] = "Frischmarkt Süd", ["day"] = "2026-12-10", ["time"] = "17:42", ["kind"] = "receipt", ["payment"] = "card", ["currency"] = "EUR", ["total"] = total,
        ["l0_kind"] = "item", ["l0_name"] = "Vollmilch", ["l0_qty"] = "1", ["l0_unit"] = "", ["l0_amount"] = line,
        ["l1_kind"] = "item", ["l1_name"] = "", ["l1_qty"] = "1", ["l1_unit"] = "", ["l1_amount"] = "",         // a spare line nobody filled
    };

    private static async Task<string?> StateOf(AppKit kit, Guid id)
    {
        await using var cmd = kit.Data.CreateCommand("select state from receipts where id = $1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = id });
        return (string?)await cmd.ExecuteScalarAsync();
    }

    [Fact]
    public async Task A_save_with_an_old_version_is_refused_and_writes_nothing()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var version = await VersionOf(kit, a, id);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(version, "2,18", "2,18"))).StatusCode);

        var stale = await Post(kit, a, "/r/" + id, Form(version, "9,99", "9,99"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, stale.StatusCode);          // the page again, with the notice
        var staleHtml = await stale.Content.ReadAsStringAsync();
        Assert.Contains("Jemand hat den Beleg geändert", staleHtml);
        Assert.Contains($"href=\"/r/{id}\"", staleHtml);                           // the reload link
        // P1: the form keeps the version the typed values are based on, so a second save is refused again (it does not overwrite the other change)
        Assert.Equal(version, int.Parse(VersionField().Match(staleHtml).Groups[1].Value));
        var again = await Post(kit, a, "/r/" + id, Form(int.Parse(VersionField().Match(staleHtml).Groups[1].Value), "9,99", "9,99"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);
        await using var cmd = kit.Data.CreateCommand("select total from receipts where id = $1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = id });
        Assert.Equal(2.18m, (decimal)(await cmd.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task A_person_who_may_only_read_gets_no_form_no_bar_and_no_confirm_notice()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        // a viewer holds receipts.read only; the receipt is their own, so ownership alone must not open the editor (P2, P7)
        var viewer = await kit.AddPersonAsync("Reader", "viewer");
        var id = Guid.NewGuid();
        await using (var cmd = kit.Data.CreateCommand("insert into receipts (id, user_id, state, source, shop_text, day, sort_day, currency, total, reasons, created_at, updated_at) values ($1, $2, 'to_check', 'manual', 'Frischmarkt Süd', current_date, current_date, 'EUR', 2.00, '{}', now(), now())"))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = id });
            cmd.Parameters.Add(new NpgsqlParameter { Value = viewer.Id });
            await cmd.ExecuteNonQueryAsync();
        }
        var page = await kit.Client.SendAsync(kit.Get("/r/" + id, viewer.Token));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Frischmarkt Süd", html);
        Assert.DoesNotContain("receipt-form", html);
        Assert.DoesNotContain("name=\"version\"", html);
        Assert.DoesNotContain("Bestätigen", html);
        Assert.DoesNotContain("Du kannst den Beleg", html);

        // the owner with the write permission sees the editor and the bar
        var owner = await kit.Client.SendAsync(kit.Get("/r/" + await MakeReceipt(kit, a), a.Cookie));
        var ownerHtml = await owner.Content.ReadAsStringAsync();
        Assert.Contains("receipt-form", ownerHtml);
        Assert.Contains("Bestätigen", ownerHtml);
    }

    [Fact]
    public async Task Confirm_refuses_an_open_difference_and_takes_an_accepted_one()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        // the lines add up to 2,00 and the receipt says 2,40: a difference nobody accepted
        var open = await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,00", "confirm"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, open.StatusCode);
        Assert.Equal("to_check", await StateOf(kit, id));

        // accept it (saves what is typed, then accepts), then confirm
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,00", "accept"))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,00", "confirm"))).StatusCode);
        Assert.Equal("confirmed", await StateOf(kit, id));

        // another amount takes the acceptance and the confirmation back
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,10"))).StatusCode);
        Assert.Equal("to_check", await StateOf(kit, id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,10", "confirm"))).StatusCode);
    }

    [Fact]
    public async Task A_save_that_leaves_a_reason_takes_a_confirmed_receipt_back_to_check()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,00", "2,00", "confirm"))).StatusCode);
        Assert.Equal("confirmed", await StateOf(kit, id));

        // the money stays, the shop is cleared: ConfirmReceipt would refuse this state, so the receipt is "to check" again
        var form = Form(await VersionOf(kit, a, id), "2,00", "2,00");
        form["shop"] = "";
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);
        Assert.Equal("to_check", await StateOf(kit, id));
    }

    [Fact]
    public async Task A_unit_price_of_nine_whole_digits_is_a_field_error_not_a_server_error()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var form = Form(await VersionOf(kit, a, id), "2,00", "2,00");
        form["l0_unit"] = "123456789";
        var answer = await Post(kit, a, "/r/" + id, form);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.StatusCode);
    }

    [Fact]
    public async Task A_confirmed_receipt_cannot_be_confirmed_again_and_takes_no_acceptance()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,00", "accept"))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await VersionOf(kit, a, id), "2,40", "2,00", "confirm"))).StatusCode);
        Assert.Equal("confirmed", await StateOf(kit, id));
        var version = await VersionOf(kit, a, id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(kit, a, "/r/" + id, new() { ["version"] = version.ToString(), ["act"] = "confirm" })).StatusCode);       // B6
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(kit, a, "/r/" + id, new() { ["version"] = version.ToString(), ["act"] = "accept" })).StatusCode);        // B7
        Assert.Equal(version, await VersionOf(kit, a, id));
        Assert.Equal("confirmed", await StateOf(kit, id));
    }

    [Fact]
    public async Task Another_person_never_sees_changes_or_deletes_a_receipt()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var version = await VersionOf(kit, a, id);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(version, "2,00", "2,00"))).StatusCode);
        version = await VersionOf(kit, a, id);

        // A's receipt is in A's list, and not in B's
        Assert.Contains("Frischmarkt", await (await kit.Client.SendAsync(kit.Get("/?kind=month&day=2026-12-01", a.Cookie))).Content.ReadAsStringAsync());
        Assert.DoesNotContain("Frischmarkt", await (await kit.Client.SendAsync(kit.Get("/?kind=month&day=2026-12-01", b.Cookie))).Content.ReadAsStringAsync());

        // the page and every post: not found for B, and nothing changed
        Assert.Equal(HttpStatusCode.NotFound, (await kit.Client.SendAsync(kit.Get("/r/" + id, b.Cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, "/r/" + id, Form(version, "99,00", "99,00"))).StatusCode);                                       // save
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, "/r/" + id, new() { ["version"] = version.ToString(), ["act"] = "confirm" })).StatusCode);       // confirm
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, "/r/" + id, new() { ["version"] = version.ToString(), ["act"] = "accept" })).StatusCode);        // accept
        Assert.Equal(HttpStatusCode.NotFound, (await Step(kit, b, id, "delete")).StatusCode);                                                                             // delete

        Assert.Equal(version, await VersionOf(kit, a, id));
        Assert.Equal(HttpStatusCode.SeeOther, (await Step(kit, a, id, "delete")).StatusCode);                                                                      // the owner can
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1 and deleted_at is not null", id));
    }

    [Fact]
    public async Task A_receipt_being_read_shows_no_form_and_refuses_a_save()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var version = await VersionOf(kit, a, id);
        await Exec(kit, "update receipts set state = 'reading', read_due = true where id = $1", id);

        var html = await (await kit.Client.SendAsync(kit.Get("/r/" + id, a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("data-reading", html);
        Assert.DoesNotContain("name=\"shop\"", html);
        Assert.DoesNotContain("value=\"confirm\"", html);
        Assert.DoesNotContain("value=\"save\"", html);
        Assert.Contains("value=\"delete\"", html);

        var saved = await Post(kit, a, "/r/" + id, Form(version, "2,00", "2,00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, saved.StatusCode);
        Assert.Contains("wird gerade gelesen", await saved.Content.ReadAsStringAsync());
        await using var cmd = kit.Data.CreateCommand("select count(*) from receipt_lines where receipt_id = $1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = id });
        Assert.Equal(0L, await cmd.ExecuteScalarAsync());
        Assert.Equal("reading", await StateOf(kit, id));
    }

    [Fact]
    public async Task By_hand_stores_nothing_before_the_save()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var page = await (await kit.Client.SendAsync(kit.Get("/r/new", a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("receipt-form", page);
        Assert.Contains("autofocus", page);
        var count = async () =>
        {
            await using var cmd = kit.Data.CreateCommand("select count(*) from receipts");
            return (long)(await cmd.ExecuteScalarAsync())!;
        };
        Assert.Equal(0, await count());

        var wrong = await Post(kit, a, "/r/new", Form(0, "abc", "2,00"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Equal(0, await count());

        var saved = await Post(kit, a, "/r/new", Form(0, "2,00", "2,00"));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
        var id = Guid.Parse(saved.Headers.Location!.OriginalString["/r/".Length..]);
        Assert.Equal(1, await count());
        await using var line = kit.Data.CreateCommand("select r.shop_text || '|' || l.name || '|' || l.origin from receipts r join receipt_lines l on l.receipt_id = r.id where r.id = $1");
        line.Parameters.Add(new NpgsqlParameter { Value = id });
        Assert.Equal("Frischmarkt Süd|Vollmilch|person", await line.ExecuteScalarAsync());
    }

    [Fact]
    public async Task The_further_facts_are_folded_and_open_when_one_of_them_is_wrong()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var page = await (await kit.Client.SendAsync(kit.Get("/r/" + id, a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("Weitere Angaben", page);
        Assert.DoesNotContain("fold-card\" open", page);
        var form = Form(await VersionOf(kit, a, id), "2,00", "2,00");
        form["currency"] = "Euro";
        var wrong = await Post(kit, a, "/r/" + id, form);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrong.StatusCode);
        Assert.Contains("fold-card\" open", await wrong.Content.ReadAsStringAsync());
    }
}
