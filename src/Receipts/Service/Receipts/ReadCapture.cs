using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>The receipt being filled with originals, for its owner alone (another person's receipt is "not found"): its sources in order, and the files that were put on it but not taken because the same bytes are a source already. One trip.</summary>
[NoTool("the originals are the person's own")]
public sealed class ReadCapture : Service<Guid, CaptureView>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.write");

    private const string StateSql = "select state from receipts where id = $1 and user_id = $2 and deleted_at is null";

    private const string SourcesSql = """
        select s.id, s.file_id, s.position, f.name, f.media_type from receipt_sources s join files f on f.id = s.file_id and f.user_id = s.user_id and f.deleted_at is null
        where s.receipt_id = $1 and s.user_id = $2 order by s.position
        """;

    // a file with this receipt's key that is no source of anybody; Other: the receipt that already has the same bytes
    private const string StraysSql = """
        select f.id, f.name, (select s.receipt_id from receipt_sources s join receipts r on r.id = s.receipt_id and r.user_id = s.user_id where s.user_id = f.user_id and s.sha256 = f.sha256 and r.deleted_at is null order by r.created_at limit 1)
        from files f where f.user_id = $2 and f.owner_key = 'receipt:' || $1::text and f.deleted_at is null
          and not exists (select 1 from receipt_sources s where s.file_id = f.id) order by f.created_at
        """;

    protected override async ValueTask<Result<CaptureView>> Run(Call<Guid> c)
    {
        var batch = c.Sql.Batch();
        var state = batch.Add(StateSql, static r => r.GetString(0), c.In, c.UserId);
        var sources = batch.Add(SourcesSql, static r => new SourceRow(r.GetGuid(0), r.GetGuid(1), r.GetInt16(2), r.GetString(3), r.GetString(4)), c.In, c.UserId);
        var strays = batch.Add(StraysSql, static r => new StrayFile(r.GetGuid(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetGuid(2)), c.In, c.UserId);
        var pages = batch.Add(ReceiptQuery.PagesSql, ReceiptQuery.Picture, c.In, c.UserId);
        await batch.RunAsync(c.Ct);
        if (state.Items.Count != 1) return Error.NotFound();
        return new CaptureView(c.In, state.Items[0], sources.Items, strays.Items) { Pages = pages.Items };
    }
}
