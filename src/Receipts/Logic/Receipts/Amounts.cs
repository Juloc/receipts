using System.Globalization;

namespace Receipts.Receipts;

/// <summary>
/// Reads an amount a person typed, with no culture involved (R1): the same text means the same number on every machine and in every language of the page.
/// The last <c>,</c> or <c>.</c> that is followed by exactly one or two digits at the end of the text is the decimal mark; every other separator is a thousands mark and must
/// stand between groups of exactly three digits, all of one kind. <c>"1,29"</c>, <c>"1.29"</c>, <c>"1.234,56"</c>, <c>"1,234.56"</c> and <c>"-0,50"</c> are amounts; <c>"1,2,3"</c>, letters and an empty text are not.
/// </summary>
public static class Amounts
{
    /// <summary>The largest amount a column of <c>numeric(12,2)</c> holds.</summary>
    public const decimal Largest = 9_999_999_999.99m;

    /// <summary>The amount, or null when the text is not one (or does not fit the column).</summary>
    public static decimal? Parse(string? text)
    {
        if (!Split(text, out var negative, out var body)) return null;
        var markAt = LastMark(body);
        string whole, fraction = "";
        if (markAt >= 0 && body.Length - markAt - 1 is 1 or 2) { whole = body[..markAt]; fraction = body[(markAt + 1)..]; }
        else whole = body;
        if (fraction.Length > 0 && whole.Contains(body[markAt])) return null;       // one mark for both thousands and decimals: "1.234.56", "1,234,56"
        if (!Digits(whole, out var digits)) return null;
        return Build(digits, fraction, negative, Largest);
    }

    /// <summary>
    /// A quantity or a unit price: one decimal mark with up to <paramref name="decimals"/> digits after it, at most <paramref name="maxWhole"/> whole digits (what the column holds: 9 for <c>numeric(12,3)</c>, 8 for <c>numeric(12,4)</c>) and no thousands marks (a weight of 1,234 kg is one and a quarter kilogram, not 1234). Null when it is not one.
    /// </summary>
    public static decimal? ParseSmall(string? text, int decimals, int maxWhole = 9)
    {
        if (!Split(text, out var negative, out var body)) return null;
        var markAt = LastMark(body);
        var whole = markAt >= 0 ? body[..markAt] : body;
        var fraction = markAt >= 0 ? body[(markAt + 1)..] : "";
        if (markAt >= 0 && (fraction.Length is 0 || fraction.Length > decimals || whole.Contains(',') || whole.Contains('.'))) return null;
        if (whole.Length is 0 || whole.Length > maxWhole || !whole.All(char.IsAsciiDigit) || !fraction.All(char.IsAsciiDigit)) return null;
        return Build(whole, fraction, negative, decimal.Parse(new string('9', maxWhole) + "." + new string('9', decimals), CultureInfo.InvariantCulture));
    }

    private static bool Split(string? text, out bool negative, out string body)
    {
        negative = false; body = "";
        if (text is null) return false;
        var t = text.Trim();
        if (t.Length == 0 || t.Length > 30) return false;
        if (t[0] is '-' or '−') { negative = true; t = t[1..]; }
        else if (t[0] == '+') t = t[1..];
        if (t.Length == 0) return false;
        foreach (var ch in t) if (!(char.IsAsciiDigit(ch) || ch is ',' or '.')) return false;
        body = t;
        return true;
    }

    private static int LastMark(string body) => body.LastIndexOfAny([',', '.']);

    /// <summary>The digits of the whole part, with its thousands marks checked: groups of exactly three after the first (one to three digits), all marks the same.</summary>
    private static bool Digits(string whole, out string digits)
    {
        digits = "";
        if (whole.Length == 0) { digits = "0"; return false; }
        if (!whole.Contains(',') && !whole.Contains('.')) { digits = whole; return whole.Length <= 11; }
        var mark = whole.Contains(',') ? ',' : '.';
        if (whole.Contains(mark == ',' ? '.' : ',')) return false;
        var groups = whole.Split(mark);
        if (groups[0].Length is < 1 or > 3 || groups.Skip(1).Any(g => g.Length != 3)) return false;
        digits = string.Concat(groups);
        return digits.Length <= 11;
    }

    private static decimal? Build(string whole, string fraction, bool negative, decimal limit)
    {
        if (whole.Length == 0 && fraction.Length == 0) return null;
        var text = (whole.Length == 0 ? "0" : whole) + (fraction.Length > 0 ? "." + fraction : "");
        if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value > limit) return null;
        return negative ? -value : value;
    }
}
