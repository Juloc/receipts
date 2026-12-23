using System.Net;
using System.Text.RegularExpressions;
using Base.Web.Files;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Receipts.Tests;

/// <summary>
/// The page pictures (who may see them), the line editor's rows (a moved, removed and added line keeps the right printed text), amounts in the page's language, the Undo of a delete and emptying the bin.
/// (A part of the class of the page tests, which holds the helpers.)
/// </summary>
public partial class ReceiptPagesTests
{
    /// <summary>A made-up one-page PDF, text "Testladen".</summary>
    private static readonly byte[] PdfBytes = Convert.FromBase64String(
        "JVBERi0xLjQKMSAwIG9iago8PC9UeXBlL0NhdGFsb2cvUGFnZXMgMiAwIFI+PgplbmRvYmoKMiAwIG9iago8PC9UeXBlL1BhZ2VzL0NvdW50IDEvS2lkc1szIDAgUl0+PgplbmRvYmoKMyAwIG9iago8PC9UeXBlL1BhZ2UvUGFyZW50IDIgMCBSL01lZGlhQm94WzAgMCAxMjAgMjAwXS9SZXNvdXJjZXM8PC9Gb250PDwvRiA1IDAgUj4+Pj4vQ29udGVudHMgNCAwIFI+PgplbmRvYmoKNCAwIG9iago8PC9MZW5ndGggNjY+PnN0cmVhbQpCVCAvRiAxMiBUZiAxNiAxNzAgVGQgMTQgVEwgKFRlc3RsYWRlbikgVGogVCogKEJyb3QgMSwwMCkgVGogVCogRVQKZW5kc3RyZWFtCmVuZG9iago1IDAgb2JqCjw8L1R5cGUvRm9udC9TdWJ0eXBlL1R5cGUxL0Jhc2VGb250L0NvdXJpZXI+PgplbmRvYmoKeHJlZgowIDYKMDAwMDAwMDAwMCA2NTUzNSBmIAowMDAwMDAwMDA5IDAwMDAwIG4gCjAwMDAwMDAwNTQgMDAwMDAgbiAKMDAwMDAwMDEwNSAwMDAwMCBuIAowMDAwMDAwMjE2IDAwMDAwIG4gCjAwMDAwMDAzMjkgMDAwMDAgbiAKdHJhaWxlcgo8PC9TaXplIDYvUm9vdCAxIDAgUj4+CnN0YXJ0eHJlZgozOTAKJSVFT0YK");

    [GeneratedRegex("/r/[0-9a-f-]{36}/page/[0-9a-f-]{36}/\\d+")]
    private static partial Regex PictureAddress();

    [GeneratedRegex("name=\"(l\\d+_[a-z]+|total)\"(?: type=\"[a-z]+\")? value=\"([^\"]*)\"")]
    private static partial Regex FieldValue();

    private static async Task<string> Html(AppKit kit, Person who, string path, string? language = null)
    {
        var request = kit.Get(path, who.Cookie);
        if (language is not null) request.Headers.Add("Accept-Language", language);
        var response = await kit.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadAsStringAsync();
    }

    private static Task<HttpResponseMessage> Step(AppKit kit, Person who, Guid id, string act) => Post(kit, who, "/r/" + id, new() { ["act"] = act });

    [Fact]
    public async Task The_page_pictures_of_A_are_for_A_and_a_shared_person_and_nobody_once_the_receipt_is_in_the_bin()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var (id, pdf) = await ReceiptWithOriginal(kit, a, PdfBytes);
        await Exec(kit, "update files set media_type = 'application/pdf' where id = $1", pdf);
        await Exec(kit, "update receipts set state = 'to_check' where id = $1", id);

        // the first look makes the picture, once
        var picture = PictureAddress().Match(await Html(kit, a, "/r/" + id)).Value;
        Assert.NotEmpty(picture);
        await Html(kit, a, "/r/" + id);
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipt_pages"));

        var own = await kit.Client.SendAsync(kit.Get(picture, a.Cookie));
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Equal("image/webp", own.Content.Headers.ContentType!.MediaType);
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, picture));

        await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, false)", id, b.Id);
        Assert.Equal(HttpStatusCode.OK, await Status(kit, b, picture));
        Assert.Equal(HttpStatusCode.OK, await Status(kit, b, $"/r/{id}/original"));

        Assert.Equal(HttpStatusCode.SeeOther, (await Step(kit, a, id, "delete")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, a, picture));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, picture));
    }

    [Fact]
    public async Task A_stale_form_with_a_wrong_field_is_refused_as_stale_and_keeps_its_version()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var old = await VersionOf(kit, a, id);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(old, "5,00", "5,00"))).StatusCode);

        // stale and wrong at once: the page shown again must not take the newer version, or the mended form would be saved over it
        var refused = await Post(kit, a, "/r/" + id, Form(old, "abc", "9,00"));
        Assert.Contains($"name=\"version\" value=\"{old}\"", await refused.Content.ReadAsStringAsync());
        Assert.NotEqual(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, Form(old, "9,00", "9,00"))).StatusCode);
        Assert.Equal(5.00m, await Scalar<decimal>(kit, "select total from receipts where id = $1", id));
    }

    [Fact]
    public async Task A_moved_removed_and_added_line_keeps_the_right_printed_text()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        string[] names = ["Milch", "Brot", "Apfel"];
        for (var i = 0; i < 3; i++)
            await Exec(kit, "insert into receipt_lines (id, receipt_id, user_id, position, kind, name, quantity, amount, raw, origin) values (gen_random_uuid(), $1, $2, $3, 'item', $4, 1, 1.00, $5, 'parser')", id, a.Id, (short)i, names[i], "RAW " + names[i]);

        var form = Form(await VersionOf(kit, a, id), "3,00", "1,00");
        for (var i = 0; i < 4; i++) { form[$"l{i}_kind"] = "item"; form[$"l{i}_qty"] = "1"; form[$"l{i}_unit"] = ""; form[$"l{i}_amount"] = "1,00"; }
        (form["l0_name"], form["l1_name"], form["l2_name"], form["l3_name"]) = ("Milch", "Brot", "Apfel", "Neu");
        // Apfel first, Milch behind it, Brot taken out, a new line at the end
        (form["l2_o"], form["l0_o"], form["l1_o"], form["l3_o"]) = ("1", "2", "3", "4");
        form["l1_x"] = "1";
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);

        Assert.Equal("Apfel=RAW Apfel;Milch=RAW Milch;Neu=-",
            await Scalar<string>(kit, "select string_agg(name || '=' || coalesce(raw, '-'), ';' order by position) from receipt_lines where receipt_id = $1", id));
    }

    [Theory]
    [InlineData("de", "18,86", "1,5")]
    [InlineData("en", "18.86", "1.5")]
    public async Task Amounts_are_written_with_the_languages_mark_and_come_back_the_same(string language, string amount, string quantity)
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var form = Form(await VersionOf(kit, a, id), "18.86", "18,86");
        form["l0_qty"] = "1,5";
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, form)).StatusCode);

        var html = await Html(kit, a, "/r/" + id, language);
        var written = FieldValue().Matches(html).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.Equal(amount, written["total"]);
        Assert.Equal(amount, written["l0_amount"]);
        Assert.Equal(quantity, written["l0_qty"]);

        var back = Form(await VersionOf(kit, a, id), written["total"], written["l0_amount"]);
        back["l0_qty"] = written["l0_qty"];
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/r/" + id, back)).StatusCode);
        Assert.Equal("18.86|18.86|1.500", await Scalar<string>(kit, "select r.total || '|' || l.amount || '|' || l.quantity from receipts r join receipt_lines l on l.receipt_id = r.id where r.id = $1", id));
    }

    [Fact]
    public async Task A_delete_goes_to_the_bin_without_a_question_and_its_undo_brings_it_back()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var id = await MakeReceipt(kit, a);
        var gone = await Step(kit, a, id, "delete");
        Assert.Equal(HttpStatusCode.SeeOther, gone.StatusCode);
        Assert.Equal("/", gone.Headers.Location!.OriginalString);
        Assert.Equal("person", await Scalar<string>(kit, "select deleted_by from receipts where id = $1", id));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, a, "/r/" + id));
        Assert.Contains($"/r/{id}/restore", Uri.UnescapeDataString(string.Join(' ', gone.Headers.GetValues("Set-Cookie"))));

        Assert.Contains($"/r/{id}/restore", await Html(kit, a, "/bin"));
        Assert.DoesNotContain($"/r/{id}/restore", await Html(kit, b, "/bin"));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/r/{id}/restore", [])).StatusCode);

        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, $"/r/{id}/restore", [])).StatusCode);
        Assert.Equal(HttpStatusCode.OK, await Status(kit, a, "/r/" + id));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1 and deleted_at is null and deleted_by is null", id));
    }

    [GeneratedRegex("data-part=\"([^\"]+)\"")]
    private static partial Regex PartAddress();

    /// <summary>The list and the bin scroll on: the part behind the first rows gives the others, each once, and only the person's own.</summary>
    [Theory]
    [InlineData("/?kind=month&day=2026-12-01", false)]
    [InlineData("/bin", true)]
    public async Task The_rows_after_the_first_page_come_through_the_part_and_only_the_persons_own(string page, bool binned)
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        await Exec(kit, "insert into receipts (id, user_id, state, shop_text, sort_day, source, created_at, updated_at, deleted_at) select gen_random_uuid(), $1, 'to_check', 'Testladen ' || lpad(n::text, 3, '0') || '.', date '2026-12-01' + n % 28, 'manual', now(), now(), case when $2 then now() - n * interval '1 minute' end from generate_series(1, 70) n", a.Id, binned);

        var first = await Html(kit, a, page);
        var part = WebUtility.HtmlDecode(PartAddress().Match(first).Groups[1].Value);
        Assert.NotEmpty(part);
        var rest = await Html(kit, a, part);
        for (var n = 1; n <= 70; n++) Assert.True(first.Contains($"Testladen {n:000}.") ^ rest.Contains($"Testladen {n:000}."), $"row {n}");
        Assert.DoesNotContain("Testladen ", await Html(kit, b, part));
    }

    [Fact]
    public async Task Emptying_the_bin_asks_first_and_removes_rows_and_files_of_the_person_only()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var (id, file) = await ReceiptWithOriginal(kit, a, PdfBytes);
        var (other, otherFile) = await ReceiptWithOriginal(kit, b, [.. PdfBytes, 10]);
        var disk = kit.App.Services.GetRequiredService<FileDisk>();
        await Step(kit, a, id, "delete");
        await Step(kit, b, other, "delete");

        Assert.Contains("/bin/empty", await Html(kit, a, "/bin/empty"));
        Assert.True(File.Exists(disk.PathOf(file)));                                              // the question removes nothing
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, "/bin/empty", [])).StatusCode);

        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from receipts where id = $1", id));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from files where id = $1", file));
        Assert.False(File.Exists(disk.PathOf(file)));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1", other));
        Assert.True(File.Exists(disk.PathOf(otherFile)));
    }
}
