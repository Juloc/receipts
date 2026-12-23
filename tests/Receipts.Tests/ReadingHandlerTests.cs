using System.Net;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Ocr;
using Base.Ui;
using Base.Web;
using Base.Web.Files;
using Base.Web.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Receipts.Reading;
using System.Text.Json;

namespace Receipts.Tests;

/// <summary>
/// The reading of a receipt in a job of base's queue (ARCHITECTURE section 3): the handler runs by hand here with a fake <see cref="IOcr"/> that gives the lines of a made-up corpus receipt. A sure receipt is confirmed and not told;
/// an unsure one waits with its reasons and is told once; a receipt that moved on keeps only the run; a failure after the last try is "failed"; B never sees A's runs; no line text or amount reaches a log (R21).
/// (A part of the class of the page tests, which holds the helpers.)
/// </summary>
public partial class ReceiptPagesTests
{
    private sealed class FakeOcr(Func<int, Result<OcrResult>> next, Action? during = null) : IOcr
    {
        public int Calls;
        public Task<Result<OcrResult>> ReadAsync(string path, string mediaType, CancellationToken ct)
        {
            during?.Invoke();
            return Task.FromResult(next(Calls++));
        }

        // the app reads whole originals only
        public Task<Result<OcrPage>> ReadPageAsync(string path, string mediaType, int page, int maxPages, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Logs : ILogger<ReadReceiptHandler>
    {
        public readonly List<string> Lines = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception) + " " + exception);
    }

    private static Result<OcrResult> Read(CorpusReceipt c, string engine = "pdf_text") =>
        new OcrResult([.. ReadLines.FromText(c.Text).Select(l => new OcrLine(l.Text, l.X0, l.Y0, l.X1, l.Y1, l.Confidence, l.Page))], engine, 1);

    private static ReadReceiptHandler Handler(AppKit kit, IOcr ocr, ILogger<ReadReceiptHandler>? log = null)
    {
        var s = kit.App.Services;
        return new ReadReceiptHandler(s.GetRequiredService<DataSources>(), s.GetRequiredService<FileDisk>(), ocr, s.GetRequiredService<Notifier>(), s.GetRequiredService<QuietHoursReader>(),
            s.GetRequiredService<TextCatalog>(), TimeProvider.System, s.GetRequiredService<LiveHub>(), log ?? new Logs());
    }

    private static JobContext Job(Guid receipt, int version, int tries = 1) =>
        new(1, ReadReceiptHandler.JobKind, receipt.ToString("D"), JsonDocument.Parse($"{{\"version\":{version}}}").RootElement.Clone(), tries);

    /// <summary>The made-up shops of the corpus, once (built-in: no owner).</summary>
    private static async Task Shops(AppKit kit)
    {
        await Exec(kit, "insert into shops (id, name, created_at) values ($1, 'Muster-Markt', now()) on conflict do nothing", CorpusReceipt.Markt);
        foreach (var s in CorpusReceipt.Signs.Where(s => s.ShopId == CorpusReceipt.Markt))
            await Exec(kit, "insert into shop_signs (id, shop_id, kind, value_norm) values (gen_random_uuid(), $1, $2, $3) on conflict do nothing", s.ShopId, s.Kind, s.ValueNorm);
    }

    /// <summary>A receipt being read with an original, that came in on the corpus receipt's upload day.</summary>
    private static async Task<(Guid Id, int Version)> Waiting(AppKit kit, Person who, CorpusReceipt c)
    {
        var (id, _) = await ReceiptWithOriginal(kit, who, [.. JpegBytes, .. Guid.NewGuid().ToByteArray()]);       // other bytes each time: the same original is never on two receipts
        await Exec(kit, "update receipts set created_at = $2 where id = $1", id, new DateTimeOffset(c.Upload.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        return (id, await Scalar<int>(kit, "select version from receipts where id = $1", id));
    }

    private static async Task<T> Scalar<T>(AppKit kit, string sql, params object[] args)
    {
        await using var cmd = kit.Data.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = a });
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    private static Task<long> Notices(AppKit kit, Guid person) => Scalar<long>(kit, "select count(*) from notifications where user_id = $1", person);

    [Fact]
    public async Task A_sure_receipt_is_confirmed_by_the_reading_and_nobody_is_told()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, version) = await Waiting(kit, a, c);

        await Handler(kit, new FakeOcr(_ => Read(c))).RunAsync(Job(id, version), default);

        Assert.Equal("confirmed", await StateOf(kit, id));
        Assert.Equal("auto", await Scalar<string>(kit, "select confirmed_by from receipts where id = $1", id));
        Assert.Equal("text", await Scalar<string>(kit, "select reader from receipts where id = $1", id));
        Assert.Equal(c.LineCount, await Scalar<long>(kit, "select count(*) from receipt_lines where receipt_id = $1 and origin = 'parser'", id));
        Assert.Equal(c.Total, await Scalar<decimal>(kit, "select total from receipts where id = $1", id));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from read_runs where receipt_id = $1 and user_id = $2", id, a.Id));
        Assert.Equal(0, await Notices(kit, a.Id));
    }

    [Fact]
    public async Task An_unsure_receipt_waits_with_its_reasons_and_its_owner_is_told_once()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("34-unbekannter-laden");
        var (id, version) = await Waiting(kit, a, c);
        var handler = Handler(kit, new FakeOcr(_ => Read(c)));

        await handler.RunAsync(Job(id, version), default);

        Assert.Equal("to_check", await StateOf(kit, id));
        var reasons = await Scalar<string[]>(kit, "select reasons from receipts where id = $1", id);
        Assert.Contains("shop_unknown", reasons);
        Assert.Equal(c.Reasons.Order(), reasons.Where(r => c.Reasons.Contains(r)).Order());
        Assert.Equal(1, await Notices(kit, a.Id));
        Assert.Equal("/r/" + id.ToString("D"), await Scalar<string>(kit, "select link from notifications where user_id = $1", a.Id));
        Assert.Equal("Beleg braucht dich", await Scalar<string>(kit, "select title from notifications where user_id = $1", a.Id));

        await handler.RunAsync(Job(id, version), default);           // the same job again (a run cut off by a restart): it finds the work done
        Assert.Equal(1, await Notices(kit, a.Id));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from read_runs where receipt_id = $1", id));
    }

    [Fact]
    public async Task A_receipt_that_moved_on_during_the_reading_keeps_only_the_run()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, version) = await Waiting(kit, a, c);
        // the person saves the receipt by hand while the reader works: its version moves on
        var ocr = new FakeOcr(_ => Read(c), () => Exec(kit, "update receipts set version = version + 1, shop_text = 'von Hand' where id = $1", id).GetAwaiter().GetResult());

        await Handler(kit, ocr).RunAsync(Job(id, version), default);

        Assert.Equal("reading", await StateOf(kit, id));
        Assert.Equal("von Hand", await Scalar<string>(kit, "select shop_text from receipts where id = $1", id));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from receipt_lines where receipt_id = $1", id));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from read_runs where receipt_id = $1 and lines is not null", id));
        Assert.Equal("stale", await Scalar<string>(kit, "select result->>'outcome' from read_runs where receipt_id = $1", id));
        Assert.Equal(0, await Notices(kit, a.Id));
    }

    [Fact]
    public async Task A_failing_reading_is_tried_again_and_after_the_last_try_the_receipt_is_failed()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, version) = await Waiting(kit, a, c);
        var handler = Handler(kit, new FakeOcr(_ => Error.Invalid("ocr_timeout", "slow")));

        await Assert.ThrowsAnyAsync<Exception>(() => handler.RunAsync(Job(id, version, 1), default));
        await Assert.ThrowsAnyAsync<Exception>(() => handler.RunAsync(Job(id, version, 2), default));
        Assert.Equal("reading", await StateOf(kit, id));
        Assert.Equal(0, await Notices(kit, a.Id));

        await handler.RunAsync(Job(id, version, ReadReceiptHandler.Tries), default);

        Assert.Equal("failed", await StateOf(kit, id));
        Assert.Equal(["ocr_timeout"], await Scalar<string[]>(kit, "select reasons from receipts where id = $1", id));
        Assert.Equal(1, await Notices(kit, a.Id));
        Assert.Equal("Beleg konnte nicht gelesen werden", await Scalar<string>(kit, "select title from notifications where user_id = $1", a.Id));
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_at_all_fails_at_once()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var c = CorpusReceipt.Load("01-markt-karte");
        var (id, version) = await Waiting(kit, a, c);

        await Handler(kit, new FakeOcr(_ => Error.Invalid("ocr_unreadable", "no"))).RunAsync(Job(id, version, 1), default);

        Assert.Equal("failed", await StateOf(kit, id));
        Assert.Equal(["ocr_unreadable"], await Scalar<string[]>(kit, "select reasons from receipts where id = $1", id));
    }

    [Fact]
    public async Task Another_person_never_sees_the_runs_of_a_reading()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("34-unbekannter-laden");
        var (id, version) = await Waiting(kit, a, c);
        await Handler(kit, new FakeOcr(_ => Read(c))).RunAsync(Job(id, version), default);

        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from read_runs where receipt_id = $1 and user_id = $2", id, a.Id));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from read_runs where user_id = $1", b.Id));
        Assert.Equal(0, await Notices(kit, b.Id));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, "/r/" + id));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/capture/{id}/done", [])).StatusCode);
    }

    [Fact]
    public async Task Finishing_a_capture_queues_one_reading_job_in_the_same_write()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, _) = await ReceiptWithOriginal(kit, a, JpegBytes);
        var version = await Scalar<int>(kit, "select version from receipts where id = $1", id);

        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, $"/capture/{id}/done", [])).StatusCode);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, $"/capture/{id}/done", [])).StatusCode);

        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from jobs where kind = 'receipt.read' and key like $1 || '.%' and state = 'waiting'", id.ToString("D")));
        Assert.Equal(version, await Scalar<int>(kit, "select (payload->>'version')::int from jobs where kind = 'receipt.read' and key like $1 || '.%'", id.ToString("D")));
    }

    [Fact]
    public async Task A_reading_logs_no_line_text_and_no_amount()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        await Shops(kit);
        var c = CorpusReceipt.Load("01-markt-karte");
        var (ok, okVersion) = await Waiting(kit, a, c);
        var (bad, badVersion) = await Waiting(kit, a, c);
        var logs = new Logs();

        await Handler(kit, new FakeOcr(_ => Read(c)), logs).RunAsync(Job(ok, okVersion), default);
        await Handler(kit, new FakeOcr(_ => throw new InvalidOperationException("Muster-Markt 10,54")), logs).RunAsync(Job(bad, badVersion, ReadReceiptHandler.Tries), default).ContinueWith(_ => { });

        Assert.NotEmpty(logs.Lines);
        var text = string.Join('\n', logs.Lines);
        foreach (var secret in new[] { "Muster", "Beispielweg", "10,54", "10.54", "2,49", "2.49", "UID" }) Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public async Task The_same_receipt_twice_is_marked_as_a_duplicate_also_when_nobody_knows_its_shop()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var c = CorpusReceipt.Load("34-unbekannter-laden");
        var handler = Handler(kit, new FakeOcr(_ => Read(c)));
        var other = await Waiting(kit, b, c);
        await handler.RunAsync(Job(other.Id, other.Version), default);
        var first = await Waiting(kit, a, c);
        await handler.RunAsync(Job(first.Id, first.Version), default);
        var second = await Waiting(kit, a, c);
        await handler.RunAsync(Job(second.Id, second.Version), default);

        const string marked = "select 'maybe_duplicate' = any(reasons) from receipts where id = $1";
        Assert.False(await Scalar<bool>(kit, marked, first.Id));          // the same receipt of another person says nothing
        Assert.True(await Scalar<bool>(kit, marked, second.Id));
        var page = await (await kit.Client.SendAsync(kit.Get("/r/" + second.Id.ToString("D"), a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("/r/" + first.Id.ToString("D"), page);             // the way to the other one
    }

    [Fact]
    public void The_pages_of_later_originals_count_on_and_only_all_digital_text_is_rung_text()
    {
        var one = new OcrResult([new OcrLine("a", 0, 0, 1, 1, 1f, 1), new OcrLine("b", 0, 0, 1, 1, 1f, 2)], "pdf_text", 2);
        var two = new OcrResult([new OcrLine("c", 0, 0, 1, 1, 0.8f, 1)], "ocr", 1);

        var (lines, rung) = ReadMap.Join([one, two]);
        Assert.Equal([1, 2, 3], lines.Select(l => l.Page));
        Assert.Equal("ocr", rung);
        Assert.Equal("text", ReadMap.Join([one]).Rung);
        Assert.True(ReadFail.Final("ocr_unreadable"));
        Assert.False(ReadFail.Final("ocr_timeout"));
    }

    [Fact]
    public async Task What_a_person_confirms_makes_the_next_receipt_of_the_shop_confirm_itself_and_teaches_nobody_else()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var first = CorpusReceipt.Load("50-hofladen-erster");
        var second = CorpusReceipt.Load("51-hofladen-zweiter");
        var one = await Waiting(kit, a, first);
        await Handler(kit, new FakeOcr(_ => Read(first))).RunAsync(Job(one.Id, one.Version), default);
        Assert.Equal("to_check", await StateOf(kit, one.Id));
        await Confirm(kit, a, one.Id);

        var two = await Waiting(kit, a, second);
        await Handler(kit, new FakeOcr(_ => Read(second))).RunAsync(Job(two.Id, two.Version), default);

        Assert.Equal("confirmed", await StateOf(kit, two.Id));
        Assert.Equal("auto", await Scalar<string>(kit, "select confirmed_by from receipts where id = $1", two.Id));
        Assert.Equal(1, await Notices(kit, a.Id));                    // the first one only
        Assert.Equal(await Scalar<Guid>(kit, "select shop_id from receipts where id = $1", one.Id), await Scalar<Guid>(kit, "select shop_id from receipts where id = $1", two.Id));

        var others = await Waiting(kit, b, second);
        await Handler(kit, new FakeOcr(_ => Read(second))).RunAsync(Job(others.Id, others.Version), default);
        Assert.Equal("to_check", await StateOf(kit, others.Id));
        Assert.Contains("shop_unknown", await Scalar<string[]>(kit, "select reasons from receipts where id = $1", others.Id));
    }

    [Theory]
    [InlineData(true)]     // the first one is confirmed (it has a shop) and the second is read without knowing it
    [InlineData(false)]    // the first one has the printed name only and the second is read with a known shop
    public async Task A_duplicate_is_found_when_one_of_the_two_has_a_shop_and_the_other_only_the_printed_name(bool firstHasTheShop)
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var c = CorpusReceipt.Load("50-hofladen-erster");
        var handler = Handler(kit, new FakeOcr(_ => Read(c)));
        var first = await Waiting(kit, a, c);
        await handler.RunAsync(Job(first.Id, first.Version), default);
        if (firstHasTheShop)
        {
            await Confirm(kit, a, first.Id);
            await Exec(kit, "delete from shop_signs where user_id = $1", a.Id);
        }
        else
        {
            var shop = Guid.NewGuid();
            await Exec(kit, "insert into shops (id, user_id, name, created_at) values ($1, $2, 'Hofladen Beispiel', now())", shop, a.Id);
            await Exec(kit, "insert into shop_signs (id, shop_id, user_id, kind, value_norm) values (gen_random_uuid(), $1, $2, 'name', 'hofladenbeispiel')", shop, a.Id);
        }
        var second = await Waiting(kit, a, c);
        await handler.RunAsync(Job(second.Id, second.Version), default);

        Assert.Equal(!firstHasTheShop, await Scalar<bool>(kit, "select shop_id is not null from receipts where id = $1", second.Id));
        Assert.True(await Scalar<bool>(kit, "select 'maybe_duplicate' = any(reasons) from receipts where id = $1", second.Id));
        var page = await (await kit.Client.SendAsync(kit.Get("/r/" + second.Id.ToString("D"), a.Cookie))).Content.ReadAsStringAsync();
        Assert.Contains("/r/" + first.Id.ToString("D"), page);
    }
}
