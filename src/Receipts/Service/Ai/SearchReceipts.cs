using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The AI's search in the person's own receipts: every word must be in the shop's name or in a line's name.</summary>
[Tool(Main = true)]
public sealed class SearchReceipts : Service<AiSearchQuery, AiReceiptRows>
{
    private const int MaxWords = 8;

    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override Error? Validate(AiSearchQuery q)
    {
        var v = new Validator();
        v.Text("query", q.Query, 100);
        if (q.From is not null) ReadReceipts.Day(v, "from", q.From);
        if (q.To is not null) ReadReceipts.Day(v, "to", q.To);
        if (q.State is not null && !ReceiptStates.Filters.Contains(q.State)) v.Fail("state", Validator.NotValid);
        return v.Ok ? null : v.Error;
    }

    protected override async ValueTask<Result<AiReceiptRows>> Run(Call<AiSearchQuery> c)
    {
        var v = new Validator();
        var words = c.In.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(MaxWords).ToList();
        return await AiList.ReadAsync(c.Sql, c.UserId, new AiListFilter(c.In.From is null ? null : ReadReceipts.Day(v, "from", c.In.From), c.In.To is null ? null : ReadReceipts.Day(v, "to", c.In.To),
            ReadReceipts.States(c.In.State), words, c.In.After), null, c.Ct);
    }
}
