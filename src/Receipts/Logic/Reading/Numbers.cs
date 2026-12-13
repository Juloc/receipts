using System.Text.RegularExpressions;
using Receipts.Receipts;

namespace Receipts.Reading;

/// <summary>
/// The one culture-free reading of the numbers on a receipt (R1). It is built on <see cref="Amounts"/>, the same reading that the forms use; the receipt-only forms are added around it:
/// a trailing minus (<c>0,50-</c>), a currency word, and quantities with a unit.
/// </summary>
public static partial class Numbers
{
    [GeneratedRegex(@"^(?<q>\d+(?:[.,]\d{1,3})?)\s*(?<u>kg|g|l|ml|stk|st)?\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuantityShape();

    [GeneratedRegex(@"^(?<q>\d+)\s*[xX*]$", RegexOptions.CultureInvariant)]
    private static partial Regex CountTimes();

    /// <summary>An amount: <c>1,29</c> <c>-0,50</c> <c>0,50-</c> <c>1.234,56</c> <c>12,34 EUR</c>. A point as the decimal mark (<c>1.29</c>) is read too: the parser decides when it may stand (only when the receipt has no comma form).</summary>
    public static bool TryAmount(string s, out decimal value)
    {
        value = 0;
        var t = s.Trim();
        t = Regex.Replace(t, @"\s*(EUR|€)\s*$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Trim();
        if (t.EndsWith('-') || t.EndsWith('−')) t = "-" + t[..^1];
        if (Amounts.Parse(t) is not { } v) return false;
        value = v;
        return true;
    }

    /// <summary>A quantity: <c>2 x</c> (a count), <c>0,734 kg</c>, <c>3 Stk</c>. The unit is <c>kg</c>, <c>g</c>, <c>l</c> or <c>ml</c>; a count has none.</summary>
    public static bool TryQuantity(string s, out decimal q, out string? unit)
    {
        q = 0; unit = null;
        var t = s.Trim();
        if (CountTimes().Match(t) is { Success: true } c) { q = decimal.Parse(c.Groups["q"].Value, System.Globalization.CultureInfo.InvariantCulture); return q != 0; }
        if (QuantityShape().Match(t) is not { Success: true } m) return false;
        if (Amounts.ParseSmall(m.Groups["q"].Value, 3) is not { } v || v == 0) return false;
        q = v;
        var u = m.Groups["u"].Value.ToLowerInvariant();
        unit = u is "kg" or "g" or "l" or "ml" ? u : null;
        return true;
    }
}
