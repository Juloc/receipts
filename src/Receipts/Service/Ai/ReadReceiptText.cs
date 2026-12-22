using System.Text.Json;
using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The recognised text of the newest reading of a receipt of the person, a page at a time (a page of the original, at most 200 lines).</summary>
[Tool]
public sealed class ReadReceiptText : Service<AiTextQuery, AiText>
{
    private const int LinesPerPage = 200;

    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override async ValueTask<Result<AiText>> Run(Call<AiTextQuery> c)
    {
        var batch = c.Sql.Batch();
        var own = batch.Add("select 1 from receipts where id = $1 and user_id = $2 and deleted_at is null", static r => r.GetInt32(0), c.In.Id, c.UserId);
        var run = batch.Add("select lines::text from read_runs where receipt_id = $1 and user_id = $2 and rung <> 'none' order by created_at desc limit 1",
            static r => r.IsDBNull(0) ? null : r.GetString(0), c.In.Id, c.UserId);
        await batch.RunAsync(c.Ct);
        if (own.Items.Count != 1) return Error.NotFound();
        if (run.Items.Count == 0) return new AiText(c.In.Id, 1, 0, [], "This receipt was never read.");
        if (run.Items[0] is not { } json) return new AiText(c.In.Id, 1, 0, [], "The recognised text was cleared; it is kept for 90 days.");

        using var doc = JsonDocument.Parse(json);
        var pages = doc.RootElement.EnumerateArray().Select(l => (Page: l.GetProperty("p").GetInt32(), Text: l.GetProperty("t").GetString() ?? ""))
            .GroupBy(l => l.Page).OrderBy(g => g.Key).SelectMany(g => g.Select(l => l.Text).Chunk(LinesPerPage)).ToList();
        if (c.In.Page < 1 || c.In.Page > Math.Max(1, pages.Count)) return Error.NotFound();
        return new AiText(c.In.Id, c.In.Page, pages.Count, pages.Count == 0 ? [] : pages[c.In.Page - 1], null);
    }
}
