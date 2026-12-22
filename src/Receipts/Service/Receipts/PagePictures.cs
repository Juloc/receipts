using Base.Web.Files;
using Base.Core;
using Base.Data;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>A receipt and one page picture of one of its originals.</summary>
public sealed record PageAt(Guid Receipt, Guid Source, int Page);

/// <summary>
/// The first look at a receipt whose originals have no page pictures yet: they are made now, once (the reading job makes them before it reads, so this is for receipts from before). It runs outside a write (decoding is slow) and answers the pictures the receipt then has.
/// Own and shared receipts only; the bin and another person's receipt are "not found". The pictures are a copy of the originals, so a person who may only read makes them too.
/// </summary>
[NoTool("the pictures are made for the page; the AI reads a receipt's text")]
public sealed class EnsurePagePictures(DataSources data, FileDisk disk) : Service<Guid, PagePictureRow[]>
{
    public override ServiceInfo Info => new(Op.Execute, "receipts.read");

    protected override async ValueTask<Result<PagePictureRow[]>> Run(Call<Guid> c)
    {
        var owner = await data.Write.QueryAsync("select user_id from visible_receipts($2) where id = $1", static r => r.GetGuid(0), c.Ct, c.In, c.UserId);
        if (owner.Count != 1) return Error.NotFound();
        await PagePictures.EnsureAsync(data.Write, disk, c.In, owner[0], c.Ct);
        return (await data.Write.QueryAsync(ReceiptQuery.PagesSql, ReceiptQuery.Picture, c.Ct, c.In, c.UserId)).ToArray();
    }
}

/// <summary>
/// The bytes of one page picture, for the door <c>/r/{id}/page/{source}/{page}</c>: of a receipt the person may see (their own or one shared with them, through <c>visible_receipts</c>, so never one in the bin). Anything else is "not found".
/// </summary>
[NoTool("a picture for the page")]
public sealed class ReadPagePicture : Service<PageAt, byte[]>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override async ValueTask<Result<byte[]>> Run(Call<PageAt> c)
    {
        var rows = await c.Sql.QueryAsync("""
            select p.webp from receipt_pages p
            join receipt_sources s on s.id = p.source_id
            join visible_receipts($4) r on r.id = s.receipt_id and r.user_id = s.user_id
            where r.id = $1 and s.id = $2 and p.page = $3 and p.width > 0
            """, static r => r.GetFieldValue<byte[]>(0), c.Ct, c.In.Receipt, c.In.Source, c.In.Page, c.UserId);
        return rows.Count == 1 ? rows[0] : Error.NotFound();
    }
}
