using System.Globalization;
using System.Text.RegularExpressions;
using Base.Core;

namespace Receipts.Receipts;

/// <summary>A line of a save once it is read; <paramref name="Index"/> is the form's row, which is the position of the stored line it came from (a new row lies behind the last one).</summary>
internal sealed record CleanLine(int Index, string Kind, string Name, decimal Quantity, decimal? UnitPrice, decimal Amount);

/// <summary>A save once it is read: every text that was a number or a day is one now.</summary>
internal sealed record CleanReceipt(string Shop, DateOnly? Day, TimeOnly? Time, string Kind, string? Payment, string Currency, decimal? Total, IReadOnlyList<CleanLine> Lines);

/// <summary>What the form of a receipt checks, once, for the save: the numbers parse (R1), the lengths hold, the choices are on their lists. Every wrong field is named at once (FORM-02).</summary>
internal static partial class ReceiptInput
{
    public const int MaxLines = 300, MaxName = 200;

    public static readonly string[] Kinds = ["receipt", "invoice", "order"];
    public static readonly string[] LineKinds = ["item", "discount", "deposit", "deposit_return"];
    public static readonly string[] Payments = ["", "card", "cash", "other"];

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyShape();

    private static readonly string[] DayFormats = ["yyyy-MM-dd", "d.M.yyyy", "dd.MM.yyyy"];
    private static readonly string[] TimeFormats = ["HH:mm", "H:mm", "HH:mm:ss"];

    public static (CleanReceipt? Value, Validator Check) Clean(SaveReceiptInput i)
    {
        var v = new Validator();
        var shop = v.OptionalText("shop", i.Shop, 200);
        DateOnly? day = null;
        if (!string.IsNullOrWhiteSpace(i.Day))
        {
            if (DateOnly.TryParseExact(i.Day.Trim(), DayFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is >= 1990 and <= 2100) day = d;
            else v.Fail("day", Validator.NotValid);
        }
        TimeOnly? time = null;
        if (!string.IsNullOrWhiteSpace(i.Time))
        {
            if (TimeOnly.TryParseExact(i.Time.Trim(), TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) time = t;
            else v.Fail("time", Validator.NotValid);
        }
        var kind = v.OneOf("kind", i.Kind, Kinds);
        var payment = string.IsNullOrEmpty(i.Payment) ? "" : v.OneOf("payment", i.Payment, Payments);
        if (!CurrencyShape().IsMatch(i.Currency ?? "")) v.Fail("currency", Validator.NotValid);
        decimal? total = null;
        if (!string.IsNullOrWhiteSpace(i.Total))
        {
            if (Amounts.Parse(i.Total) is { } t) total = t;
            else v.Fail("total", Validator.NotValid);
        }
        var lines = CleanLines(i.Lines, v);
        return v.Ok ? (new CleanReceipt(shop, day, time, kind, payment.Length == 0 ? null : payment, i.Currency!, total, lines), v) : (null, v);
    }

    /// <summary>The lines of a save, the same for the person's form and the AI's lines.</summary>
    public static List<CleanLine> CleanLines(IReadOnlyList<LineInput> input, Validator v)
    {
        if (input.Count > MaxLines) v.Fail("lines", Validator.OutOfRange);
        var lines = new List<CleanLine>(Math.Min(input.Count, MaxLines));
        foreach (var l in input.Take(MaxLines))
        {
            var p = "l" + l.Index.ToString(CultureInfo.InvariantCulture) + "_";
            var lkind = v.OneOf(p + "kind", l.Kind, LineKinds);
            var name = v.Text(p + "name", l.Name, MaxName);
            decimal qty = 1;
            if (!string.IsNullOrWhiteSpace(l.Quantity))
            {
                if (Amounts.ParseSmall(l.Quantity, 3) is { } q && q != 0) qty = q;
                else v.Fail(p + "qty", Validator.NotValid);
            }
            decimal? unit = null;
            if (!string.IsNullOrWhiteSpace(l.UnitPrice))
            {
                if (Amounts.ParseSmall(l.UnitPrice, 4, 8) is { } u) unit = u;
                else v.Fail(p + "unit", Validator.NotValid);
            }
            decimal amount = 0;
            if (string.IsNullOrWhiteSpace(l.Amount)) v.Fail(p + "amount", Validator.Required);
            else if (Amounts.Parse(l.Amount) is { } a) amount = a;
            else v.Fail(p + "amount", Validator.NotValid);
            lines.Add(new CleanLine(l.Index, lkind, name, qty, unit, amount));
        }
        return lines;
    }
}
