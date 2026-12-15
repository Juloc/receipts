using System.Net;
using Base.Web.Files;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Receipts.Tests;

/// <summary>
/// Who may touch a receipt's originals and its sharing (DATA-03, FILE-03, R15): another person cannot see, open, download from, change or delete a receipt until it is shared with them (the share row is made by SQL here: the Teilen dialog waits for a base part, see docs/STATE.md); after sharing they see what the share allows and nothing more;
/// after taking it back it is 404 again; deleting the receipt puts its files in the bin. (A part of the class of the page tests, which holds the helpers.)
/// </summary>
public partial class ReceiptPagesTests
{
    private static readonly byte[] JpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0x4A, 0x46, 0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x10, 0x00, 0x10, 0x01, 0x01, 0x11, 0x00, 0xFF, 0xD9];

    private static async Task Exec(AppKit kit, string sql, params object[] args)
    {
        await using var cmd = kit.Data.CreateCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a });
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>A receipt of <paramref name="who"/> that is being read, with one stored original (its bytes on disk, its row, its source).</summary>
    private static async Task<(Guid Receipt, Guid File)> ReceiptWithOriginal(AppKit kit, Person who, byte[] bytes)
    {
        var made = await Post(kit, who, "/new/upload", new() { ["m"] = "photo" });
        Assert.Equal(HttpStatusCode.SeeOther, made.StatusCode);
        var receipt = Guid.Parse(made.Headers.Location!.OriginalString["/capture/".Length..]);
        var file = Guid.NewGuid();
        var disk = kit.App.Services.GetRequiredService<FileDisk>();
        await using (var temp = disk.NewTemp(out var path)) { await temp.WriteAsync(bytes); await temp.FlushAsync(); disk.Place(path, file); }
        var sha = System.Security.Cryptography.SHA256.HashData(bytes);
        await Exec(kit, "insert into files (id, user_id, owner_key, name, media_type, declared_type, size, sha256, created_at) values ($1, $2, $3, 'bon.jpg', 'image/jpeg', 'image/jpeg', $4, $5, now())", file, who.Id, "receipt:" + receipt, (long)bytes.Length, sha);
        await Exec(kit, "insert into receipt_sources (id, receipt_id, user_id, position, file_id, sha256) values ($1, $2, $3, 0, $4, $5)", Guid.NewGuid(), receipt, who.Id, file, sha);
        return (receipt, file);
    }

    private static async Task<HttpStatusCode> Status(AppKit kit, Person who, string path) => (await kit.Client.SendAsync(kit.Get(path, who.Cookie))).StatusCode;

    [Fact]
    public async Task Another_person_cannot_open_finish_or_change_the_originals_of_a_receipt()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var (id, file) = await ReceiptWithOriginal(kit, a, JpegBytes);
        var source = await SourceIdOf(kit, id);

        Assert.Equal(HttpStatusCode.OK, await Status(kit, a, "/capture/" + id));
        Assert.Equal(HttpStatusCode.OK, await Status(kit, a, "/files/" + file));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, "/capture/" + id));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/files/{file}"));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/files/{file}/thumb"));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/r/{id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/capture/{id}/done", [])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/capture/{id}/remove", new() { ["s"] = source.ToString() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/capture/{id}/up", new() { ["s"] = source.ToString() })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/r/{id}/delete", [])).StatusCode);
        Assert.Equal(1, await Count(kit, "select count(*) from receipt_sources where receipt_id = $1", id));        // nothing of A's moved
    }

    [Fact]
    public async Task A_share_gives_exactly_what_it_says_and_taking_it_back_makes_the_receipt_404_again()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var (id, file) = await ReceiptWithOriginal(kit, a, JpegBytes);

        // shared read-only
        await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, false)", id, b.Id);
        var page = await (await kit.Client.SendAsync(kit.Get($"/r/{id}", b.Cookie))).Content.ReadAsStringAsync();
        Assert.DoesNotContain("name=\"shop\"", page);                                         // no form: read-only
        Assert.Contains($"/files/{file}", page);                                              // the original is shown
        Assert.Equal(HttpStatusCode.OK, await Status(kit, b, $"/files/{file}"));              // and opens for B
        var version = await VersionOf(kit, a, id);                                     // B's read-only page has no form and no version
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/r/{id}", Form(version, "9,99", "9,99"))).StatusCode);       // cannot change
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/capture/{id}"));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/r/{id}/delete"));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/r/{id}/delete", [])).StatusCode);
        Assert.Equal(1, await Count(kit, "select count(*) from receipts where id = $1", id));

        // with "darf ändern" B edits (a form), and still cannot delete
        await Exec(kit, "update receipt_shares set can_write = true where receipt_id = $1", id);
        Assert.Contains("name=\"shop\"", await (await kit.Client.SendAsync(kit.Get($"/r/{id}", b.Cookie))).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, b, $"/r/{id}", Form(await VersionOf(kit, b, id), "2,00", "2,00"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(kit, b, $"/r/{id}/delete", [])).StatusCode);

        // taken back: 404 again, for the page and for the file
        await Exec(kit, "delete from receipt_shares where receipt_id = $1", id);
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/r/{id}"));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, b, $"/files/{file}"));
    }

    [Fact]
    public async Task Deleting_a_receipt_puts_its_files_in_the_bin()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var (id, file) = await ReceiptWithOriginal(kit, a, JpegBytes);
        Assert.Equal(HttpStatusCode.SeeOther, (await Post(kit, a, $"/r/{id}/delete", [])).StatusCode);
        Assert.Equal(0, await Count(kit, "select count(*) from receipts where id = $1", id));
        Assert.Equal(1, await Count(kit, "select count(*) from files where id = $1 and deleted_at is not null", file));
        Assert.Equal(HttpStatusCode.NotFound, await Status(kit, a, $"/files/{file}"));
    }

    [Fact]
    public async Task Finish_takes_out_an_original_the_rules_refuse_and_names_it()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var heic = new byte[] { 0, 0, 0, 0x18, 0x66, 0x74, 0x79, 0x70, 0x68, 0x65, 0x69, 0x63, 0, 0, 0, 0 };
        var (id, file) = await ReceiptWithOriginal(kit, a, heic);
        var done = await Post(kit, a, $"/capture/{id}/done", []);
        Assert.Equal(HttpStatusCode.SeeOther, done.StatusCode);
        Assert.Equal($"/capture/{id}", done.Headers.Location!.OriginalString);                 // none left: back to the capture page
        Assert.Equal(0, await Count(kit, "select count(*) from receipt_sources where receipt_id = $1", id));
        Assert.Equal(1, await Count(kit, "select count(*) from files where id = $1 and deleted_at is not null", file));
    }

    private static async Task<Guid> SourceIdOf(AppKit kit, Guid receipt)
    {
        await using var cmd = kit.Data.CreateCommand("select id from receipt_sources where receipt_id = $1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = receipt });
        return (Guid)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<long> Count(AppKit kit, string sql, Guid id)
    {
        await using var cmd = kit.Data.CreateCommand(sql);
        cmd.Parameters.Add(new NpgsqlParameter { Value = id });
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
