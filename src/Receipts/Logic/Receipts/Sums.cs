namespace Receipts.Receipts;

/// <summary>One line as the sums see it: only the money (the kind and the amount, which is signed as printed: a discount is negative).</summary>
public readonly record struct SumLine(string Kind, decimal Quantity, decimal Amount);

/// <summary>The reason codes that make a receipt wait for a person (<c>receipts.reasons</c>); the words are the texts <c>reason.&lt;code&gt;</c>.</summary>
public static class Reason
{
    public const string SumDiffers = "sum_differs", NoTotal = "no_total", NoLines = "no_lines", NoShop = "no_shop", NoDay = "no_day";
}

/// <summary>What the sums box shows: the total of the lines, how far the printed total is from it (null while there is none), and why the receipt cannot be confirmed yet.</summary>
public sealed record SumsResult(decimal LineTotal, decimal? Difference, IReadOnlyList<string> Reasons);

/// <summary>
/// The sums of a receipt. The lines add up to the printed total, plus the printed rounding (cash is rounded to five cents in some countries): the difference is
/// <c>total - (lines + rounding)</c>. A difference is a reason to look, never a correction: the person decides (R4).
/// </summary>
public static class Sums
{
    /// <param name="subtotal">The printed subtotal. It is kept for the reading of later slices and takes no part in the difference.</param>
    public static SumsResult Of(IReadOnlyList<SumLine> lines, decimal? total, decimal? subtotal, decimal? rounding, bool hasShop = true, bool hasDay = true)
    {
        _ = subtotal;
        var lineTotal = 0m;
        foreach (var l in lines) lineTotal += l.Amount;
        decimal? difference = total is { } t ? t - (lineTotal + (rounding ?? 0m)) : null;
        var reasons = new List<string>(5);
        if (lines.Count == 0) reasons.Add(Reason.NoLines);
        if (total is null) reasons.Add(Reason.NoTotal);
        else if (lines.Count > 0 && difference != 0m) reasons.Add(Reason.SumDiffers);
        if (!hasShop) reasons.Add(Reason.NoShop);
        if (!hasDay) reasons.Add(Reason.NoDay);
        return new SumsResult(lineTotal, lines.Count == 0 ? null : difference, reasons);
    }
}
