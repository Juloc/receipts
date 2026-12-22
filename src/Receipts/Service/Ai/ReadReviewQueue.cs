using Base.Core;
using Base.Service;
using Base.Ui;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The person's own receipts that wait for them (to check, or not readable), with the reasons in words.</summary>
[Tool(Main = true)]
public sealed class ReadReviewQueue(TextCatalog texts) : Service<AiQueueQuery, AiReceiptRows>
{
    private const int Rows = 30;

    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override async ValueTask<Result<AiReceiptRows>> Run(Call<AiQueueQuery> c) =>
        await AiList.ReadAsync(c.Sql, c.UserId, new AiListFilter(States: [ReceiptStates.ToCheck, ReceiptStates.Failed], After: c.In.After, Limit: Rows), r => AiCommon.Words(texts, r), c.Ct);
}
