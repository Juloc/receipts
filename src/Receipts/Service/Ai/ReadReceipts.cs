using System.Globalization;
using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>The AI's list of the person's own receipts in a range of days (at most 366), 50 a page.</summary>
[Tool(Main = true)]
public sealed class ReadReceipts : Service<AiReceiptsQuery, AiReceiptRows>
{
    public const int Days = 366;

    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override Error? Validate(AiReceiptsQuery q)
    {
        var v = new Validator();
        var (from, to) = (Day(v, "from", q.From), Day(v, "to", q.To));
        if (from is { } f && to is { } t && (t < f || t.DayNumber - f.DayNumber >= Days)) v.Fail("to", Validator.OutOfRange);
        if (q.State is not null && !ReceiptStates.Filters.Contains(q.State)) v.Fail("state", Validator.NotValid);
        return v.Ok ? null : v.Error;
    }

    /// <summary>A day as <c>yyyy-MM-dd</c>, or null with the field named.</summary>
    internal static DateOnly? Day(Validator v, string field, string? text)
    {
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        v.Fail(field, Validator.NotValid);
        return null;
    }

    internal static string[]? States(string? state) => state is null or "all" ? null : [state];

    protected override async ValueTask<Result<AiReceiptRows>> Run(Call<AiReceiptsQuery> c)
    {
        var v = new Validator();
        return await AiList.ReadAsync(c.Sql, c.UserId, new AiListFilter(Day(v, "from", c.In.From), Day(v, "to", c.In.To), States(c.In.State), After: c.In.After), null, c.Ct);
    }
}
