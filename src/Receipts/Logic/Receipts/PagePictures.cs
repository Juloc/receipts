using Base.Web.Files;
using Base.Data;
using Base.Ocr;
using Base.Web.Images;
using Npgsql;

namespace Receipts.Receipts;

/// <summary>
/// The page pictures of a receipt's originals (table <c>receipt_pages</c>): a photo upright, at most <see cref="PhotoSide"/> pixels on its longest side and without metadata (<see cref="ImageDerivatives"/>), a PDF page by page (<see cref="PdfRender"/>).
/// The original file stays as it is. It runs outside a write (decoding is slow), one insert per source, so a source has all its pictures or none; a source that cannot be drawn gets one row of width 0 and is not tried again.
/// </summary>
internal static class PagePictures
{
    public const int PhotoSide = 1600, PdfWidth = 1200;

    private const string MissingSql = """
        select s.id, s.file_id, f.media_type from receipt_sources s join files f on f.id = s.file_id and f.user_id = s.user_id and f.deleted_at is null
        where s.receipt_id = $1 and s.user_id = $2 and not exists (select 1 from receipt_pages p where p.source_id = s.id) order by s.position
        """;

    private const string InsertSql = """
        insert into receipt_pages (source_id, page, width, height, webp)
        select $1, t.page, t.width, t.height, t.webp from unnest($2::smallint[], $3::int[], $4::int[], $5::bytea[]) as t(page, width, height, webp)
        on conflict do nothing
        """;

    private sealed record Drawn(int Width, int Height, byte[] Webp);

    /// <summary>Makes the pictures that are missing for the originals of the receipt. The caller has found the receipt as one the person may see and passes its owner.</summary>
    public static async Task EnsureAsync(NpgsqlDataSource db, FileDisk disk, Guid receipt, Guid owner, CancellationToken ct)
    {
        var missing = await db.QueryAsync(MissingSql, static r => (Source: r.GetGuid(0), File: r.GetGuid(1), Type: r.GetString(2)), ct, receipt, owner);
        foreach (var (source, file, type) in missing)
        {
            var path = disk.PathOf(file);
            if (!File.Exists(path)) continue;                                  // the bytes are gone: nothing to mark, the upkeep takes the row
            if (await DrawAsync(path, type, ct) is not { } pages) continue;    // could not be drawn now; tried again at the next look
            try
            {
                await db.ExecAsync(InsertSql, ct, source,
                    Enumerable.Range(0, pages.Count).Select(i => (short)i).ToArray(), pages.Select(p => p.Width).ToArray(), pages.Select(p => p.Height).ToArray(), pages.Select(p => p.Webp).ToArray());
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.ForeignKeyViolation) { /* the source was taken off meanwhile */ }
        }
    }

    /// <summary>The pictures of one original; a single picture of width 0 when it can never be drawn; null when it could not be drawn this time.</summary>
    private static async Task<IReadOnlyList<Drawn>?> DrawAsync(string path, string type, CancellationToken ct)
    {
        Drawn[] never = [new(0, 0, [])];
        if (type != "application/pdf")
        {
            try
            {
                var webp = await ImageDerivatives.WebpAsync(path, PhotoSide, ct: ct);
                return Sized(webp) is { } photo ? [photo] : never;
            }
            catch (ImageRefusedException e) { return e.Reason is ImageRefusal.TooSlow or ImageRefusal.Unavailable ? null : never; }
        }
        int? count;
        await using (var stream = File.OpenRead(path)) count = SourceRules.CountPages(stream, ct);
        if (count is not (> 0 and <= SourceRules.MaxPdfPages)) return never;
        var render = new PdfRender();
        var drawn = new List<Drawn>(count.Value);
        for (var i = 0; i < count.Value; i++)
        {
            var page = await render.RenderPageAsync(path, i, PdfWidth, ct);
            if (!page.Ok) return page.Error!.Code == "ocr_timeout" ? null : never;
            if (Sized(page.Value) is not { } p) return never;
            drawn.Add(p);
        }
        return drawn;
    }

    private static Drawn? Sized(byte[] picture) => ImageHeader.Read(picture) is { } size ? new Drawn(size.W, size.H, picture) : null;
}
