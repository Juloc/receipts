using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>One receipt of the person (their own only) for the AI: head, sums, reasons in words and its lines, 100 at a time.</summary>
[Tool(Main = true)]
public sealed class ReadReceipt(TextCatalog texts) : Service<AiReceiptAt, AiReceipt>
{
    public const int LinesPerPage = 100;

    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override async ValueTask<Result<AiReceipt>> Run(Call<AiReceiptAt> c)
    {
        if (await ReceiptQuery.ReadAsync(c.Sql, c.In.Id, c.UserId, c.Ct) is not { Shared: false } v) return Error.NotFound();
        var from = Math.Max(0, c.In.FromLine ?? 0);
        var lines = v.Lines.Skip(from).Take(LinesPerPage).Select(l => new AiLine(l.Position, l.Kind, l.Name, l.Quantity.ToString("0.###", CultureInfo.InvariantCulture), l.Unit,
            l.UnitPrice?.ToString("0.00##", CultureInfo.InvariantCulture), l.Amount.ToString("0.00", CultureInfo.InvariantCulture), l.Origin)).ToList();
        var reasons = v.Sums.Reasons.Concat(v.Waiting ?? []).Distinct().Select(r => AiCommon.Words(texts, r)).ToList();
        return new AiReceipt(v.Id, v.Version, v.State, v.Kind, v.Shop, v.Day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), v.Time?.ToString("HH:mm", CultureInfo.InvariantCulture), v.Currency,
            AiCommon.Money(v.Total), v.Payment, v.Source, AiCommon.Money(v.Sums.LineTotal)!, AiCommon.Money(v.Sums.Difference), v.DifferenceAccepted, reasons, v.DuplicateOf, v.ConfirmedBy,
            v.Lines.Count, lines, from + LinesPerPage < v.Lines.Count ? from + LinesPerPage : null, v.AiChange?.Id);
    }
}
