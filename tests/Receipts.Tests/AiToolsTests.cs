using System.Net;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web;
using Base.Web.Files;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Receipts.Ai;
using Receipts.Reading;
using Receipts.Receipts;
using Receipts.Workers;

namespace Receipts.Tests;

/// <summary>
/// The AI's tools through the real tool door with an access token (TOOL-01 to TOOL-06): off until the person switches them on, only the person's own receipts, every change undone exactly, and the bin. A dangerous tool never runs with a token, even when freed,
/// so its effect is tested through the service runner with the journal the door gives a tool call. (A part of the class of the page tests, which holds the helpers.)
/// </summary>
public partial class ReceiptPagesTests
{
    private sealed record Model(string Token, Person Person);

    private sealed record Answer(bool IsError, JsonElement Value)
    {
        public string Error => Value.GetProperty("error").GetString()!;
        public string Text(string name) => Value.GetProperty(name).GetString()!;
        public int Number(string name) => Value.GetProperty(name).GetInt32();
    }

    private static readonly string[] Routine =
        ["create_receipt", "change_receipt", "change_receipt_lines", "confirm_receipt", "accept_difference", "reread_receipt", "undo_receipt_change", "restore_receipt"];

    private static async Task SwitchOn(AppKit kit, Person who) =>
        await Exec(kit, "insert into user_settings (user_id, key, value) values ($1, 'ai.tools', '\"on\"'::jsonb)", who.Id);

    private static async Task<string> NewToken(AppKit kit, Person who, bool readOnly = false)
    {
        await using var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<DataSources>().Write, default);
        var made = await kit.App.Services.GetRequiredService<AccessTokenStore>().CreateAsync(tx, who.Id, who.Id, "test", 1, readOnly, DateTimeOffset.UtcNow, default);
        await tx.CommitAsync(default);
        return made!.Token;
    }

    private static async Task Free(AppKit kit, Person who, params string[] tools)
    {
        foreach (var tool in tools) await Exec(kit, "insert into freed_tools (user_id, tool, mode, freed_at) values ($1, $2, 'free', now()) on conflict do nothing", who.Id, tool);
    }

    /// <summary>A model of the person: the switch on, a token, the routine tools freed.</summary>
    private static async Task<Model> ModelOf(AppKit kit, Person who)
    {
        await SwitchOn(kit, who);
        await Free(kit, who, Routine);
        return new Model(await NewToken(kit, who), who);
    }

    private static async Task<JsonElement> Rpc(AppKit kit, string token, string method, object parameters)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp/v1")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method, @params = parameters }), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        var response = await kit.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("result").Clone();
    }

    private static async Task<Answer> Call(AppKit kit, string token, string tool, object arguments)
    {
        var result = await Rpc(kit, token, "tools/call", new { name = tool, arguments });
        var text = result.GetProperty("content")[0].GetProperty("text").GetString()!;
        return new Answer(result.GetProperty("isError").GetBoolean(), JsonDocument.Parse(text).RootElement.Clone());
    }

    private static async Task<Answer> Ok(AppKit kit, Model ai, string tool, object arguments)
    {
        var answer = await Call(kit, ai.Token, tool, arguments);
        Assert.False(answer.IsError, $"{tool}: {answer.Value}");
        return answer;
    }

    private static async Task Refused(AppKit kit, Model ai, string code, string tool, object arguments)
    {
        var answer = await Call(kit, ai.Token, tool, arguments);
        Assert.True(answer.IsError, $"{tool} ran");
        Assert.Equal(code, answer.Error);
    }

    /// <summary>A service as the door runs a tool that was approved (with the journal of a tool call), for the dangerous tools a token never runs.</summary>
    private static async Task<Result<TOut>> AsTool<TService, TIn, TOut>(AppKit kit, Person who, TIn input, bool recorded = true) where TService : Service<TIn, TOut>
    {
        await using var scope = kit.App.Services.CreateAsyncScope();
        var request = scope.ServiceProvider.GetRequiredService<RequestScope>();
        await request.ResolveCallerAsync(who.Cookie, default);
        if (recorded) request.NextWrite = new WriteHooks(Journal: new AiChangeJournal());
        return await request.Run(kit.App.Services.GetRequiredService<TService>(), input, default);
    }

    private static async Task Delete(AppKit kit, Person who, Guid id) =>
        Assert.True((await AsTool<Ai.DeleteReceipt, Guid, None>(kit, who, id)).Ok);

    /// <summary>A receipt of the person as the page makes it: a shop, a day, one line "Vollmilch".</summary>
    private static async Task<(Guid Id, int Version)> Saved(AppKit kit, Person who, string total = "2,18", string line = "2,18")
    {
        var id = await MakeReceipt(kit, who);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, who, "/r/" + id, Form(await VersionOf(kit, who, id), total, line))).StatusCode);
        return (id, await Version(kit, id));
    }

    private static Task<int> Version(AppKit kit, Guid id) => Scalar<int>(kit, "select version from receipts where id = $1", id);

    /// <summary>The receipt and its lines, every column but the version and the time of the write.</summary>
    private static Task<string> Whole(AppKit kit, Guid id) => Scalar<string>(kit, """
        select jsonb_build_object('head', to_jsonb(r) - 'version' - 'updated_at',
                 'lines', (select jsonb_agg(to_jsonb(l) order by l.position) from receipt_lines l where l.receipt_id = r.id))::text
        from receipts r where r.id = $1
        """, id);

    private static Task<long> AiChanges(AppKit kit, Guid id) => Scalar<long>(kit, "select count(*) from receipt_ai_changes where receipt_id = $1", id);

    /// <summary>A new upload of the person that has been given these bytes: the file is stored and the app's file observer is told, as base's upload door does.</summary>
    private static async Task<Guid> Uploaded(AppKit kit, Person who, byte[] bytes)
    {
        var made = await Post(kit, who, "/new/upload", new() { ["m"] = "photo" });
        var receipt = Guid.Parse(made.Headers.Location!.OriginalString["/capture/".Length..]);
        var file = Guid.NewGuid();
        var disk = kit.App.Services.GetRequiredService<FileDisk>();
        await using (var temp = disk.NewTemp(out var path)) { await temp.WriteAsync(bytes); await temp.FlushAsync(); disk.Place(path, file); }
        var sha = System.Security.Cryptography.SHA256.HashData(bytes);
        await Exec(kit, "insert into files (id, user_id, owner_key, name, media_type, declared_type, size, sha256, created_at) values ($1, $2, $3, 'bon.jpg', 'image/jpeg', 'image/jpeg', $4, $5, now())", file, who.Id, "receipt:" + receipt, (long)bytes.Length, sha);
        await kit.App.Services.GetServices<IFileObserver>().OfType<ReceiptFiles>().Single()
            .SavedAsync(new StoredFile(file, who.Id, "receipt:" + receipt, "bon.jpg", "image/jpeg", "image/jpeg", bytes.Length, sha, DateTimeOffset.UtcNow), disk.PathOf(file), default);
        return receipt;
    }

    private static object Line(string name, string amount) => new { name, amount };

    private static Guid Change(Answer write) => write.Value.GetProperty("id").GetGuid();

    private static string HiddenChange(string html) => System.Text.RegularExpressions.Regex.Match(html, "name=\"change\" value=\"([0-9a-f-]{36})\"").Groups[1].Value;

    [Fact]
    public async Task Bases_undo_button_takes_back_exactly_its_line_and_an_older_one_is_refused_and_stays_open()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a);
        await SwitchOn(kit, a);
        await Exec(kit, "insert into freed_tools (user_id, tool, mode, freed_at) select $1, t, 'do_and_tell', now() from unnest(array['change_receipt_lines', 'confirm_receipt']) t", a.Id);
        var model = new Model(await NewToken(kit, a), a);
        var start = await Whole(kit, id);
        var lines = await Ok(kit, model, "change_receipt_lines", new { id, version, lines = new[] { Line("Hafermilch", "2.18") } });
        var middle = await Whole(kit, id);
        await Ok(kit, model, "confirm_receipt", new { id, version = lines.Number("version") });
        var last = await Whole(kit, id);
        Task<long> LineOf(string tool) => Scalar<long>(kit, "select max(call_line) from ai_changes where user_id = $1 and tool = $2", a.Id, tool);
        Task<long> Marked(long line) => Scalar<long>(kit, "select count(*) from ai_changes where call_line = $1 and undone_at is not null", line);
        async Task<HttpStatusCode> Press(long line) => (await Post(kit, a, "/settings/ai-activity", new() { ["line"] = line.ToString() })).StatusCode;
        var (older, newer) = (await LineOf("change_receipt_lines"), await LineOf("confirm_receipt"));

        Assert.NotEqual(HttpStatusCode.SeeOther, await Press(older));
        Assert.Equal(0, await Marked(older));
        Assert.Equal(last, await Whole(kit, id));
        Assert.Equal(HttpStatusCode.SeeOther, await Press(newer));
        Assert.Equal(middle, await Whole(kit, id));
        Assert.Equal(HttpStatusCode.SeeOther, await Press(older));
        Assert.Equal(start, await Whole(kit, id));
        Assert.Equal(1, await Marked(older));
    }

    [Fact]
    public async Task The_tools_are_off_until_the_person_switches_them_on_and_a_write_asks_first()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a);
        var token = await NewToken(kit, a);
        Assert.Equal("tools_off", (await Call(kit, token, "read_receipt", new { id })).Error);

        await SwitchOn(kit, a);
        var model = new Model(token, a);
        await Ok(kit, model, "read_receipt", new { id });
        var before = await Whole(kit, id);
        await Refused(kit, model, "approval_needed", "change_receipt_lines", new { id, version, lines = new[] { Line("Brot", "3.00") } });
        await Refused(kit, model, "approval_needed", "confirm_receipt", new { id, version });
        await Refused(kit, new Model(await NewToken(kit, a, readOnly: true), a), "read_only", "confirm_receipt", new { id, version });
        Assert.Equal(before, await Whole(kit, id));
        Assert.Equal(version, await Version(kit, id));
    }

    [Fact]
    public async Task Delete_and_forget_are_listed_as_destructive_and_never_run_freed()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, _) = await Saved(kit, a);
        var model = await ModelOf(kit, a);
        await Free(kit, a, "delete_receipt", "forget_learned");

        var tools = (await Rpc(kit, model.Token, "tools/list", new { all = true })).GetProperty("tools").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.True(tools["delete_receipt"]);
        Assert.True(tools["forget_learned"]);
        Assert.False(tools["change_receipt_lines"]);
        await Refused(kit, model, "approval_needed", "delete_receipt", new { id });
        await Refused(kit, model, "approval_needed", "forget_learned", new { what = "sign", id });
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1 and deleted_at is null", id));
    }

    [Fact]
    public async Task A_write_that_did_not_come_through_the_tool_door_is_refused()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a);
        Assert.Equal("tool.only", (await AsTool<Ai.ConfirmReceipt, ReceiptAt, ReceiptChanged>(kit, a, new ReceiptAt(id, version), recorded: false)).Error!.Code);
        Assert.Equal("tool.only", (await AsTool<Ai.ChangeReceiptLines, AiLinesChange, ReceiptChanged>(kit, a, new AiLinesChange(id, version, []), recorded: false)).Error!.Code);
        Assert.Equal("tool.only", (await AsTool<Ai.DeleteReceipt, Guid, None>(kit, a, id, recorded: false)).Error!.Code);
        Assert.Equal(version, await Version(kit, id));
    }

    [Fact]
    public async Task Another_persons_receipt_is_not_found_in_every_tool_also_when_it_is_shared()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, b);
        var model = await ModelOf(kit, a);
        var owners = await ModelOf(kit, b);
        var theirs = (await Ok(kit, owners, "change_receipt", new { id, version, shop = "Laden B" })).Value.GetProperty("id").GetGuid();
        version = await Version(kit, id);
        var before = await Whole(kit, id);

        foreach (var shared in new[] { false, true })
        {
            if (shared) await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, true)", id, a.Id);
            await Refused(kit, model, "not_found", "read_receipt", new { id });
            await Refused(kit, model, "not_found", "read_receipt_text", new { id });
            await Refused(kit, model, "not_found", "change_receipt", new { id, version, shop = "Anderer Laden" });
            await Refused(kit, model, "not_found", "change_receipt_lines", new { id, version, lines = new[] { Line("Brot", "3.00") } });
            await Refused(kit, model, "not_found", "confirm_receipt", new { id, version });
            await Refused(kit, model, "not_found", "accept_difference", new { id, version, difference = "1.00" });
            await Refused(kit, model, "not_found", "reread_receipt", new { id, version });
            await Refused(kit, model, "not_found", "undo_receipt_change", new { id = theirs });
            await Refused(kit, model, "not_found", "restore_receipt", new { id });
            Assert.Equal("not_found", (await AsTool<Ai.DeleteReceipt, Guid, None>(kit, a, id)).Error!.Code);
            Assert.Empty((await Ok(kit, model, "read_receipts", new { from = "2026-12-01", to = "2026-12-31" })).Value.GetProperty("receipts").EnumerateArray());
            Assert.Empty((await Ok(kit, model, "search_receipts", new { query = "Vollmilch" })).Value.GetProperty("receipts").EnumerateArray());
            Assert.Empty((await Ok(kit, model, "read_review_queue", new { })).Value.GetProperty("receipts").EnumerateArray());
        }

        var shop = Guid.NewGuid();
        await Exec(kit, "insert into shops (id, user_id, name, created_at) values ($1, $2, 'Laden B', now())", shop, b.Id);
        var sign = Guid.NewGuid();
        await Exec(kit, "insert into shop_signs (id, shop_id, user_id, kind, value_norm) values ($1, $2, $3, 'name', 'ladenb')", sign, shop, b.Id);
        Assert.Equal("not_found", (await AsTool<ForgetLearned, AiForget, None>(kit, a, new AiForget("sign", sign))).Error!.Code);
        Assert.Empty((await Ok(kit, model, "read_learned", new { })).Value.GetProperty("signs").EnumerateArray());

        Assert.Equal(before, await Whole(kit, id));
        Assert.Equal(1, await AiChanges(kit, id));          // B's own model's, still open
    }

    [Fact]
    public async Task Changed_lines_are_the_ais_and_the_undo_restores_the_receipt_exactly_step_by_step()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, new() { ["version"] = version.ToString(), ["act"] = "confirm" })).StatusCode);
        version = await Version(kit, id);
        await Exec(kit, "update receipt_lines set raw = 'VOLLM 1L', unit = 'l', certainty = 0.93 where receipt_id = $1", id);
        var model = await ModelOf(kit, a);
        var start = await Whole(kit, id);

        // the same money with one line renamed and one kept: the receipt stays confirmed
        var kept = await Ok(kit, model, "change_receipt_lines", new { id, version, lines = new[] { Line("Vollmilch", "2.18") } });
        Assert.Equal("confirmed", kept.Text("state"));
        Assert.Equal("person:VOLLM 1L:l", await Scalar<string>(kit, "select origin || ':' || raw || ':' || unit from receipt_lines where receipt_id = $1", id));
        var first = await Whole(kit, id);

        // other money: back to "to check", the new line is the AI's
        var changed = await Ok(kit, model, "change_receipt_lines", new { id, version = kept.Number("version"), lines = new[] { Line("Vollmilch", "2.18"), Line("Brot", "3.00") } });
        Assert.Equal("to_check", changed.Text("state"));
        Assert.Equal("person,ai", await Scalar<string>(kit, "select string_agg(origin, ',' order by position) from receipt_lines where receipt_id = $1", id));

        await Refused(kit, model, "receipt.newer_first", "undo_receipt_change", new { id = Change(kept) });
        var back = await Ok(kit, model, "undo_receipt_change", new { id = Change(changed) });
        Assert.Equal(first, await Whole(kit, id));
        Assert.Equal(changed.Number("version") + 1, back.Number("version"));
        await Refused(kit, model, "receipt.nothing_to_undo", "undo_receipt_change", new { id = Change(changed) });
        await Ok(kit, model, "undo_receipt_change", new { id = Change(kept) });
        Assert.Equal(start, await Whole(kit, id));
    }

    [Fact]
    public async Task A_change_of_the_person_after_the_ai_stops_the_undo_and_their_save_keeps_the_ais_unchanged_lines()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a);
        var model = await ModelOf(kit, a);
        var mine = await Ok(kit, model, "change_receipt_lines", new { id, version, lines = new[] { Line("Vollmilch", "2.18"), Line("Brot", "3.00") } });
        var form = Form(await Version(kit, id), "2,18", "2,18");
        form["l1_name"] = "Brötchen";
        form["l1_amount"] = "3,00";
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);
        Assert.Equal("person,person", await Scalar<string>(kit, "select string_agg(origin, ',' order by position) from receipt_lines where receipt_id = $1", id));
        var after = await Whole(kit, id);

        await Refused(kit, model, "receipt.changed_since", "undo_receipt_change", new { id = Change(mine) });
        await Refused(kit, model, "receipt.changed", "change_receipt", new { id, version, shop = "x" });
        Assert.Equal(after, await Whole(kit, id));
    }

    [Fact]
    public async Task A_name_the_ai_wrote_teaches_nothing_until_the_person_changes_the_name()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, _) = await Saved(kit, a);
        // a line as a reading by AI leaves it: a printed text, a name of the AI
        await Exec(kit, "update receipt_lines set origin = 'ai', raw = 'VOLLMLCH FRISCH 2,18 A', name = 'Vollmilch' where receipt_id = $1", id);
        async Task Save(string name, string amount)
        {
            var form = Form(await Version(kit, id), amount, amount, "confirm");
            form["l0_name"] = name;
            Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);
        }
        Task<long> Fixes() => Scalar<long>(kit, "select (select count(*) from line_fixes where user_id = $1) + (select count(*) from token_fixes where user_id = $1)", a.Id);

        await Save("Vollmilch", "2,28");
        Assert.Equal("ai", await Scalar<string>(kit, "select origin from receipt_lines where receipt_id = $1", id));
        Assert.Equal(0, await Fixes());

        await Save("Vollmilch frisch", "2,38");          // other money, so it is to check again and can be confirmed
        Assert.Equal("person", await Scalar<string>(kit, "select origin from receipt_lines where receipt_id = $1", id));
        Assert.True(await Fixes() > 0);
    }

    [Fact]
    public async Task The_ai_confirms_and_accepts_under_the_persons_checks_and_teaches_nothing()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a, total: "2,40", line: "2,00");
        var model = await ModelOf(kit, a);
        await Refused(kit, model, "receipt.difference_open", "confirm_receipt", new { id, version });
        await Refused(kit, model, "receipt.difference_changed", "accept_difference", new { id, version, difference = "0.50" });
        var accepted = await Ok(kit, model, "accept_difference", new { id, version, difference = "0.40" });
        var beforeConfirm = await Whole(kit, id);
        var confirmed = await Ok(kit, model, "confirm_receipt", new { id, version = accepted.Number("version") });
        Assert.Equal("confirmed", confirmed.Text("state"));
        Assert.Equal("ai", await Scalar<string>(kit, "select confirmed_by from receipts where id = $1", id));
        Assert.Equal(0, await Scalar<long>(kit, "select (select count(*) from shop_signs where user_id = $1) + (select count(*) from line_fixes where user_id = $1) + (select count(*) from token_fixes where user_id = $1)", a.Id));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from shops where user_id = $1", a.Id));

        await Ok(kit, model, "undo_receipt_change", new { id = Change(confirmed) });
        Assert.Equal(beforeConfirm, await Whole(kit, id));

        var empty = await MakeReceipt(kit, a);
        await Refused(kit, model, "receipt.not_ready", "confirm_receipt", new { id = empty, version = 1 });
    }

    [Fact]
    public async Task The_ai_creates_and_changes_a_receipt_and_undoing_the_create_puts_it_in_the_bin()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var model = await ModelOf(kit, a);
        var made = await Ok(kit, model, "create_receipt", new { shop = "Bäckerei Korn", day = "2026-12-11", total = "3.00", lines = new[] { Line("Brot", "3.00") } });
        var id = made.Value.GetProperty("receiptId").GetGuid();
        Assert.Equal("to_check", made.Text("state"));
        Assert.Equal("ai:ai", await Scalar<string>(kit, "select r.shop_origin || ':' || l.origin from receipts r join receipt_lines l on l.receipt_id = r.id where r.id = $1", id));

        var renamed = await Ok(kit, model, "change_receipt", new { id, version = made.Number("version"), shop = "Gartenmarkt", time = "09:30" });
        var read = await Ok(kit, model, "read_receipt", new { id });
        Assert.Equal("Gartenmarkt", read.Text("shop"));
        Assert.Equal("09:30", read.Text("time"));
        Assert.Equal("2026-12-11", read.Text("day"));                 // left out: it stays
        Assert.Equal("3.00", read.Text("total"));
        Assert.Equal(renamed.Number("version"), read.Number("version"));
        Assert.Equal(Change(renamed), read.Value.GetProperty("undoId").GetGuid());

        await Ok(kit, model, "undo_receipt_change", new { id = Change(renamed) });
        Assert.Equal("Bäckerei Korn", await Scalar<string>(kit, "select shop_text from receipts where id = $1", id));
        Assert.Equal("deleted", (await Ok(kit, model, "undo_receipt_change", new { id = Change(made) })).Text("state"));
        await Refused(kit, model, "not_found", "read_receipt", new { id });
        await Ok(kit, model, "restore_receipt", new { id });
        await Ok(kit, model, "read_receipt", new { id });
    }

    [Fact]
    public async Task A_reread_is_undone_once_the_reading_has_written()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, _) = await Waiting(kit, a, c);
        var model = await ModelOf(kit, a);
        await Refused(kit, model, "receipt.still_being_read", "reread_receipt", new { id, version = await Version(kit, id) });
        // a receipt the person filled in by hand, with its photo
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await Version(kit, id), "2,18", "2,18"))).StatusCode);
        Assert.Equal("to_check", await StateOf(kit, id));
        var start = await Whole(kit, id);

        // the job of an older version still waits (the first upload's, that the person's typing overtook): the new reading gets a job of its own, else nothing would ever read the receipt
        await using (var tx = await SqlTx.BeginAsync(kit.App.Services.GetRequiredService<DataSources>().Write, default))
        {
            Assert.True(await ReadReceiptHandler.QueueAsync(kit.App.Services.GetRequiredService<Jobs>(), tx, id, 0, default));
            await tx.CommitAsync(default);
        }
        var again = await Ok(kit, model, "reread_receipt", new { id, version = await Version(kit, id) });
        Assert.Equal("reading", again.Text("state"));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from jobs where kind = 'receipt.read' and key = $1 and state = 'waiting'", ReadReceiptHandler.KeyOf(id, again.Number("version"))));
        await Refused(kit, model, "receipt.still_being_read", "undo_receipt_change", new { id = Change(again) });

        await Handler(kit, new FakeOcr(_ => Read(c))).RunAsync(Job(id, again.Number("version")), default);
        Assert.NotEqual(start, await Whole(kit, id));
        var text = await Ok(kit, model, "read_receipt_text", new { id });
        Assert.True(text.Value.GetProperty("lines").GetArrayLength() > 3);

        await Ok(kit, model, "undo_receipt_change", new { id = Change(again) });
        Assert.Equal(start, await Whole(kit, id));

        var manual = await MakeReceipt(kit, a);
        await Refused(kit, model, "receipt.no_original", "reread_receipt", new { id = manual, version = 1 });
    }

    [Fact]
    public async Task A_save_ends_a_first_reading_or_a_reread_and_the_late_job_writes_only_its_run()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, _) = await Waiting(kit, a, c);
        var model = await ModelOf(kit, a);
        var version = await Version(kit, id);
        // the person saves while the reader works on the first upload
        var during = new FakeOcr(_ => Read(c), () => Post(kit, a, "/r/" + id, Form(version, "2,18", "2,18")).GetAwaiter().GetResult());
        await Handler(kit, during).RunAsync(Job(id, version), default);
        Assert.Equal("to_check", await StateOf(kit, id));
        Assert.Equal("Frischmarkt Süd", await Scalar<string>(kit, "select shop_text from receipts where id = $1", id));
        Assert.Equal("stale", await Scalar<string>(kit, "select result->>'outcome' from read_runs where receipt_id = $1", id));

        // and while a reread is due
        var again = await Ok(kit, model, "reread_receipt", new { id, version = await Version(kit, id) });
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(again.Number("version"), "2,18", "2,18"))).StatusCode);
        Assert.Equal("to_check", await StateOf(kit, id));
        var saved = await Whole(kit, id);
        await Handler(kit, new FakeOcr(_ => Read(c))).RunAsync(Job(id, again.Number("version")), default);
        Assert.Equal(saved, await Whole(kit, id));
        await Refused(kit, model, "receipt.changed_since", "undo_receipt_change", new { id = Change(again) });
    }

    [Fact]
    public async Task A_receipt_in_the_bin_is_gone_for_everybody_and_restore_brings_it_back_exactly()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var bytes = (byte[])[.. JpegBytes, 9, 9];
        var (id, file) = await ReceiptWithOriginal(kit, a, bytes);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(await Version(kit, id), "2,18", "2,18"))).StatusCode);
        await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, true)", id, b.Id);
        var model = await ModelOf(kit, a);
        var version = await Version(kit, id);
        var start = await Whole(kit, id);

        await Delete(kit, a, id);

        foreach (var who in new[] { a, b })
        {
            Assert.Equal(HttpStatusCode.NotFound, await Status(kit, who, $"/r/{id}"));
            Assert.Equal(HttpStatusCode.NotFound, await Status(kit, who, $"/r/{id}/delete"));
            Assert.Equal(HttpStatusCode.NotFound, await Status(kit, who, $"/files/{file}"));
            Assert.Equal(HttpStatusCode.NotFound, await Status(kit, who, $"/capture/{id}"));
            Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, who, "/r/" + id, Form(version, "9,99", "9,99"))).StatusCode);
            Assert.DoesNotContain("Frischmarkt", await (await kit.Client.SendAsync(kit.Get("/?kind=month&day=2026-12-01", who.Cookie))).Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, a, $"/r/{id}/delete", [])).StatusCode);
        foreach (var tool in new[] { "read_receipt", "read_receipt_text" }) await Refused(kit, model, "not_found", tool, new { id });
        await Refused(kit, model, "not_found", "change_receipt_lines", new { id, version, lines = new[] { Line("Brot", "3.00") } });
        await Refused(kit, model, "not_found", "confirm_receipt", new { id, version });
        foreach (var (tool, arguments) in new (string, object)[] { ("read_receipts", new { from = "2026-01-01", to = "2026-12-31" }), ("search_receipts", new { query = "Vollmilch" }), ("read_review_queue", new { }) })
            Assert.Empty((await Ok(kit, model, tool, arguments)).Value.GetProperty("receipts").EnumerateArray());
        // the same bytes can be a new receipt's original meanwhile
        var other = await Uploaded(kit, a, bytes);
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipt_sources where receipt_id = $1", other));
        await Exec(kit, "delete from receipts where id = $1", other);

        await Ok(kit, model, "restore_receipt", new { id });
        Assert.Equal(start, await Whole(kit, id));
        Assert.Equal(version, await Version(kit, id));
        Assert.Equal(HttpStatusCode.OK, await Status(kit, a, $"/files/{file}"));
        Assert.Equal(HttpStatusCode.OK, await Status(kit, b, $"/r/{id}"));
        await Refused(kit, model, "not_found", "restore_receipt", new { id });
    }

    [Fact]
    public async Task The_reading_writes_nothing_for_a_receipt_in_the_bin_and_restore_queues_it_again()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, _) = await Waiting(kit, a, c);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, $"/capture/{id}/done", [])).StatusCode);          // "Fertig": the reading is due
        var version = await Version(kit, id);
        await Exec(kit, "delete from jobs where kind = 'receipt.read' and key like $1 || '.%'", id.ToString("D"));                 // the job ran (and did nothing) while the receipt was binned
        await Delete(kit, a, id);

        await Handler(kit, new FakeOcr(_ => Read(c))).RunAsync(Job(id, version), default);
        Assert.Equal("reading", await StateOf(kit, id));
        Assert.Equal(0, await Scalar<long>(kit, "select (select count(*) from receipt_lines where receipt_id = $1) + (select count(*) from read_runs where receipt_id = $1)", id));

        // binned while the reader works: nothing either
        var model = await ModelOf(kit, a);
        await Ok(kit, model, "restore_receipt", new { id });
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from jobs where kind = 'receipt.read' and key like $1 || '.%'", id.ToString("D")));
        await Handler(kit, new FakeOcr(_ => Read(c), () => Delete(kit, a, id).GetAwaiter().GetResult())).RunAsync(Job(id, version), default);
        Assert.Equal(0, await Scalar<long>(kit, "select (select count(*) from receipt_lines where receipt_id = $1) + (select count(*) from read_runs where receipt_id = $1)", id));
        Assert.Equal(0, await Notices(kit, a.Id));
    }

    [Fact]
    public async Task A_restored_receipts_original_counts_again_for_the_same_file()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var bytes = (byte[])[.. JpegBytes, 4];
        var first = await Uploaded(kit, a, bytes);
        await Delete(kit, a, first);
        var second = await Uploaded(kit, a, bytes);
        await Ok(kit, await ModelOf(kit, a), "restore_receipt", new { id = first });
        await Exec(kit, "delete from receipts where id = $1", second);

        var third = await Uploaded(kit, a, bytes);
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from receipt_sources where receipt_id = $1", third));
        Assert.Contains($"/r/{first}", await (await kit.Client.SendAsync(kit.Get($"/capture/{third}", a.Cookie))).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_unfinished_capture_comes_back_as_one_and_no_reading_is_queued()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, _) = await ReceiptWithOriginal(kit, a, [.. JpegBytes, 3]);
        await Delete(kit, a, id);
        await Ok(kit, await ModelOf(kit, a), "restore_receipt", new { id });
        Assert.Equal("reading", await StateOf(kit, id));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from jobs where kind = 'receipt.read' and key like $1 || '.%'", id.ToString("D")));
        Assert.Equal(HttpStatusCode.OK, await Status(kit, a, $"/capture/{id}"));
    }

    [Fact]
    public async Task After_30_days_the_bin_takes_rows_files_and_signs_and_a_younger_receipt_stays()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (old, oldFile) = await ReceiptWithOriginal(kit, a, [.. JpegBytes, 1]);
        var (young, youngFile) = await ReceiptWithOriginal(kit, a, [.. JpegBytes, 2]);
        var shop = Guid.NewGuid();
        await Exec(kit, "insert into shops (id, user_id, name, created_at) values ($1, $2, 'Laden', now())", shop, a.Id);
        await Exec(kit, "insert into shop_signs (id, shop_id, user_id, kind, value_norm, source_receipt) values (gen_random_uuid(), $1, $2, 'name', 'laden', $3)", shop, a.Id, old);
        await Delete(kit, a, old);
        await Delete(kit, a, young);
        foreach (var (id, days) in new[] { (old, 31), (young, 29) })
            await Exec(kit, """
                with t as (select now() - make_interval(days => $2) as at), f as (
                  update files set deleted_at = (select at from t) where owner_key = 'receipt:' || $1::text)
                update receipts set deleted_at = (select at from t) where id = $1
                """, id, days);
        var model = await ModelOf(kit, a);
        await Refused(kit, model, "not_found", "restore_receipt", new { id = old });

        Assert.Equal(1, await kit.App.Services.GetRequiredService<PurgeReceiptsWorker>().RunOnceAsync(default));
        var disk = kit.App.Services.GetRequiredService<FileDisk>();
        await new FilePurgeWorker(kit.Data, disk, [], TimeProvider.System, NullLogger<FilePurgeWorker>.Instance).RunOnceAsync(default);

        Assert.Equal(0, await Scalar<long>(kit, "select (select count(*) from receipts where id = $1) + (select count(*) from receipt_sources where receipt_id = $1) + (select count(*) from shop_signs where source_receipt = $1)", old));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from files where id = $1", oldFile));
        Assert.False(File.Exists(disk.PathOf(oldFile)));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from files where id = $1", youngFile));
        Assert.True(File.Exists(disk.PathOf(youngFile)));
        await Ok(kit, model, "restore_receipt", new { id = young });
    }

    [Fact]
    public async Task The_reads_page_their_answers_and_give_reasons_in_words()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var model = await ModelOf(kit, a);
        await Exec(kit, """
            insert into receipts (id, user_id, state, source, shop_text, day, sort_day, currency, total, reasons, created_at, updated_at)
            select gen_random_uuid(), $1, 'to_check', 'manual', 'Laden ' || g, date '2026-12-01', date '2026-12-01', 'EUR', 1.50, array['sum_differs'], now(), now() from generate_series(1, 55) g
            """, a.Id);
        var first = await Ok(kit, model, "read_receipts", new { from = "2026-12-01", to = "2026-12-31" });
        Assert.Equal(50, first.Value.GetProperty("receipts").GetArrayLength());
        var second = await Ok(kit, model, "read_receipts", new { from = "2026-12-01", to = "2026-12-31", after = first.Text("next") });
        Assert.Equal(5, second.Value.GetProperty("receipts").GetArrayLength());
        Assert.Equal("1.50", second.Value.GetProperty("receipts")[0].GetProperty("total").GetString());
        await Refused(kit, model, "invalid", "read_receipts", new { from = "2025-01-01", to = "2026-12-31" });
        var queue = await Ok(kit, model, "read_review_queue", new { });
        Assert.Contains("do not add up", queue.Value.GetProperty("receipts")[0].GetProperty("reasons")[0].GetString());

        var (long_, version) = await Saved(kit, a);
        var lines = Enumerable.Range(1, 150).Select(i => Line("Artikel " + i, "1.00")).ToArray();
        await Ok(kit, model, "change_receipt_lines", new { id = long_, version, lines });
        var head = await Ok(kit, model, "read_receipt", new { id = long_ });
        Assert.Equal(100, head.Value.GetProperty("lines").GetArrayLength());
        Assert.Equal(150, head.Number("lineCount"));
        Assert.Equal(50, (await Ok(kit, model, "read_receipt", new { id = long_, fromLine = head.Number("nextLine") })).Value.GetProperty("lines").GetArrayLength());
        Assert.Equal(long_, (await Ok(kit, model, "search_receipts", new { query = "artikel 150" })).Value.GetProperty("receipts")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task What_was_learned_is_read_and_one_thing_forgotten()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var model = await ModelOf(kit, a);
        var shop = Guid.NewGuid();
        await Exec(kit, "insert into shops (id, user_id, name, created_at) values ($1, $2, 'Laden', now())", shop, a.Id);
        await Exec(kit, "insert into line_fixes (user_id, shop_id, raw_norm, name, kind, last_at) values ($1, $2, 'vollm', 'Vollmilch', 'item', now())", a.Id, shop);
        var read = await Ok(kit, model, "read_learned", new { });
        Assert.Equal("vollm", read.Value.GetProperty("lineFixes")[0].GetProperty("rawNorm").GetString());

        Assert.True((await AsTool<ForgetLearned, AiForget, None>(kit, a, new AiForget("line_fix", shop, Raw: "vollm"))).Ok);
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from line_fixes where user_id = $1", a.Id));
        Assert.Equal("not_found", (await AsTool<ForgetLearned, AiForget, None>(kit, a, new AiForget("line_fix", shop, Raw: "vollm"))).Error!.Code);
    }

    [Fact]
    public async Task The_page_tells_the_owner_what_the_ai_did_and_takes_it_back()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var (id, version) = await Saved(kit, a);
        await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, true)", id, b.Id);
        var model = await ModelOf(kit, a);
        var start = await Whole(kit, id);
        await Ok(kit, model, "change_receipt_lines", new { id, version, lines = new[] { Line("Hafermilch", "2.18") } });

        var page = await (await kit.Client.SendAsync(kit.Get("/r/" + id, a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("Die KI hat Positionen geändert", page);
        Assert.Contains("value=\"ai_undo\"", page);
        Assert.DoesNotContain("Die KI hat", await (await kit.Client.SendAsync(kit.Get("/r/" + id, b.Cookie))).Content.ReadAsStringAsync());

        // the whole form is posted with the button: nothing of it is saved first
        var form = Form(await Version(kit, id), "9,99", "9,99", "ai_undo");
        form["change"] = HiddenChange(page);
        var stale = new Dictionary<string, string>(form) { ["version"] = version.ToString() };          // a page from before the AI's write
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Post(kit, a, "/r/" + id, stale)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, "/r/" + id, new(form))).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);
        Assert.Equal(start, await Whole(kit, id));
        Assert.DoesNotContain("value=\"ai_undo\"", await (await kit.Client.SendAsync(kit.Get("/r/" + id, a.Cookie))).Content.ReadAsStringAsync());

        // confirmed by the AI, then saved by the person: the button goes, the sentence about the confirmation stays
        var again = await Ok(kit, model, "confirm_receipt", new { id, version = await Version(kit, id) });
        var confirmed = await (await kit.Client.SendAsync(kit.Get("/r/" + id, a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("Die KI hat den Beleg bestätigt.", confirmed);
        Assert.Contains("value=\"ai_undo\"", confirmed);

        await Ok(kit, model, "undo_receipt_change", new { id = Change(again) });
        await Ok(kit, model, "change_receipt_lines", new { id, version = await Version(kit, id), lines = new[] { Line("Hafermilch", "2.18") } });
        var same = Form(await Version(kit, id), "2,18", "2,18");
        same["l0_name"] = "Hafermilch";
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, same)).StatusCode);
        var saved = await (await kit.Client.SendAsync(kit.Get("/r/" + id, a.Cookie))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("value=\"ai_undo\"", saved);
        Assert.Contains("Eine Position stammt von der KI.", saved);
    }
}
