using System.Globalization;
using Base.Core;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>The fields of a receipt as a person types them, one form for a stored receipt (<see cref="ReceiptPage"/>) and a new one (<see cref="ReceiptNewPage"/>): the head, then the lines in base's <c>LineEditor</c>; and how the post of it is read.</summary>
internal static class ReceiptForm
{
    public const string Id = "receipt-form";

    /// <summary>The columns of the line editor, in the order the editor posts them.</summary>
    private static readonly LineColumn[] Columns =
    [
        new("name", "receipt.line_name", LineKind.Text, ReceiptInput.MaxName, Wide: true),
        new("kind", "receipt.line_kind", LineKind.Choice, Options: [new("item", "receipt.line_item"), new("discount", "receipt.line_discount"), new("deposit", "receipt.line_deposit"), new("deposit_return", "receipt.line_deposit_return")]),
        new("qty", "receipt.line_qty", LineKind.Number, 12, Start: "1"),
        new("unit", "receipt.line_unit", LineKind.Money, 14),
        new("amount", "receipt.line_amount", LineKind.Money, 16),
    ];

    public static SaveReceiptInput Read(Guid id, int version, FormData form) =>
        new(id, version, form.Get("shop"), form.Get("day"), form.Get("time"), form.Get("kind"), form.Get("payment"), form.Get("currency"), form.Get("total"),
            [.. LineEditor.Read(form, "l", Columns, ReceiptInput.MaxLines).Select(e => new LineInput(e.Index, e.Values[1], e.Values[0], e.Values[2], e.Values[3], e.Values[4]))]);

    /// <summary>The fields with what <paramref name="v"/> holds; a new receipt (<paramref name="focus"/>) has nothing stored to show and starts with the cursor in "Laden".</summary>
    public static IComponent Fields(FormState state, ReceiptView v, bool isNew = false, bool focus = false) => new Localised((format, _) =>
    {
        var mark = format.Decimal;
        var shop = new FormControl("shop", "receipt.shop", state, maxLength: 200, start: v.Shop).Hints("off");
        if (focus) shop.Autofocus();
        // the head as it is looked at most: Laden, Tag, Zeit, Summe; the rest folds away, open when one of its fields is wrong
        var head = new Card("receipt.head", new El(Tag.Div,
            shop,
            new FieldPair(
                new FormControl("day", "receipt.day", state, ControlKind.Date, start: v.Day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""),
                new FormControl("time", "receipt.time", state, ControlKind.Time, start: v.Time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "")),
            new FormControl("total", "receipt.total", state, maxLength: 16, start: Number(v.Total, "0.00", mark)).Hint("receipt.total_hint")).Class("stack"));
        var more = new List<IComponent>
        {
            new FieldPair(
                new FormSelect("payment", "receipt.payment", state, [new("", "receipt.payment_none"), new("card", "receipt.payment_card"), new("cash", "receipt.payment_cash"), new("other", "receipt.payment_other")], v.Payment),
                new FormSelect("kind", "receipt.kind", state, [new("receipt", "receipt.kind_receipt"), new("invoice", "receipt.kind_invoice"), new("order", "receipt.kind_order")], v.Kind)),
            new FormControl("currency", "receipt.currency", state, maxLength: 3, start: v.Currency),
        };
        if (!isNew) more.Add(History(v));
        var fold = new FoldCard("receipt.more", new El(Tag.Div, [.. more]).Class("stack"))
        {
            Open = state.Error("payment") is not null || state.Error("kind") is not null || state.Error("currency") is not null,
        };

        var rows = v.Lines.Select(l => new[] { l.Name, l.Kind, Number(l.Quantity, "0.####", mark), Number(l.UnitPrice, "0.####", mark), Number(l.Amount, "0.00", mark) }).ToList();
        Span<char> sum = stackalloc char[Format.BufferSize];
        var lines = new LineEditor("l", "receipt.lines", state, Columns, rows, ReceiptInput.MaxLines)
        {
            SumColumn = "amount", SumText = new string(sum[..Format.Number(sum, (double)v.Sums.LineTotal, 2, format)]), SumSuffix = ReceiptWords.Sign(v.Currency),
        };
        return new El(Tag.Div, head, fold, new Card("receipt.lines", lines)).Class("stack");
    });

    public static IComponent History(ReceiptView v) => new Facts(("receipt.created", new Who(v.Created)), ("receipt.changed_last", new Who(v.Changed)));

    private static string Number(decimal? value, string pattern, string mark) => value is { } v ? v.ToString(pattern, CultureInfo.InvariantCulture).Replace(".", mark) : "";

    /// <summary>When and by whom: the moment, then the person's name, or "KI" or "Erkennung".</summary>
    internal sealed class Who(Stamp stamp) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Stamp(stamp.At);
            if (stamp.By == "ai") { h.Text(" · "); h.T("who.ai"); }
            else if (stamp.By == "reading") { h.Text(" · "); h.T("who.reading"); }
            else if (stamp.By == "person" && stamp.Name is { Length: > 0 } name) { h.Text(" · "); h.Text(name); }
        }
    }
}

/// <summary>A part that needs the language of the page while it is written (the decimal mark of an input, the words of a plain attribute).</summary>
internal sealed class Localised(Func<FormatSpec, TextSet, IComponent> make) : IComponent
{
    public void Write(ref Html h) => make(h.Texts.Format, h.Texts).Write(ref h);
}
