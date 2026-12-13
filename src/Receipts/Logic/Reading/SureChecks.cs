using Receipts.Receipts;
namespace Receipts.Reading;

/// <summary>The rungs of the reading ladder (ARCHITECTURE section 3) that the checks tell apart.</summary>
public static class Rungs
{
    public const string Text = "text", Ocr = "ocr", PaperlessText = "paperless_text", AiText = "ai_text", AiImage = "ai_image";
}

/// <param name="Rung">The rung that read the receipt (<see cref="Rungs"/>).</param>
/// <param name="ShopHasProfile">The shop has a layout profile (milestone 3); false until then.</param>
/// <param name="UploadDay">The day the receipt came in (for Paperless: its own <c>created</c> day).</param>
/// <param name="DuplicateOf">The receipt of the person that has the same shop, day, total and receipt number or time.</param>
public sealed record CheckContext(string Rung, bool ShopHasProfile, DateOnly UploadDay, Guid? DuplicateOf);

/// <summary>The codes of the checks that a receipt must pass to confirm itself (ARCHITECTURE section 3, "Sure"); the words are the texts <c>reason.&lt;code&gt;</c>.</summary>
public static class Check
{
    public const string SumMismatch = "sum_mismatch", TotalTwice = "total_twice", NoCrossCheck = "no_cross_check", TooFewLines = "too_few_lines", Unclassified = "unclassified", ShopUnknown = "shop_unknown",
        DayOutOfRange = "day_out_of_range", LowConfidence = "low_confidence", DigitRepaired = "digit_repaired", MaybeDuplicate = "maybe_duplicate";

    public static readonly string[] All = [SumMismatch, TotalTwice, NoCrossCheck, TooFewLines, Unclassified, ShopUnknown, DayOutOfRange, LowConfidence, DigitRepaired, MaybeDuplicate];
}

/// <summary>
/// The checks of "Sure": every failing check is one code, in the order of the table. Each is judged alone, so a person sees all that is wrong at once. A receipt confirms itself only when the list is empty
/// and the rung is <c>text</c> (a born-digital text layer) or the shop has a layout profile (an AI rung never confirms, decision 8) (<see cref="MayAutoConfirm"/>).
/// </summary>
public static class SureChecks
{
    public const float LowestConfidence = 0.90f;
    public const int DaysBack = 60;

    public static IReadOnlyList<string> Reasons(ParsedReceipt p, CheckContext c)
    {
        var codes = new List<string>(10);
        var crossCheck = VatAddsUp(p) || (p.Paid is { } paid && p.Total is { } t && paid == t);
        if (!SumsAgree(p)) codes.Add(Check.SumMismatch);
        if (p.TotalTwice) codes.Add(Check.TotalTwice);
        if (!crossCheck) codes.Add(Check.NoCrossCheck);
        if (p.Lines.Count(l => l.Kind == "item") < 2 && !VatAddsUp(p)) codes.Add(Check.TooFewLines);
        if (p.Unclassified.Count > 0) codes.Add(Check.Unclassified);
        if (p.ShopId is null) codes.Add(Check.ShopUnknown);
        if (p.Day is not { } day || day > c.UploadDay || day < c.UploadDay.AddDays(-DaysBack)) codes.Add(Check.DayOutOfRange);
        if (c.Rung is Rungs.Ocr or Rungs.PaperlessText && p.MinPriceConfidence < LowestConfidence) codes.Add(Check.LowConfidence);
        if (p.DigitRepaired) codes.Add(Check.DigitRepaired);
        if (c.DuplicateOf is not null) codes.Add(Check.MaybeDuplicate);
        return codes;
    }

    public static bool MayAutoConfirm(IReadOnlyList<string> reasons, CheckContext c) => reasons.Count == 0 && (c.Rung == Rungs.Text || c.ShopHasProfile && c.Rung is not (Rungs.AiText or Rungs.AiImage));

    /// <summary>
    /// One reconciliation (R16): <see cref="Sums.Of"/> says whether lines + rounding = total, exactly. With a printed subtotal, the equation of the spec is subtotal - discounts + deposits + rounding = total:
    /// the subtotal is the sum of the items, or of the items and the discounts (before the deposits), or with the deposits too, or of all lines (R14).
    /// </summary>
    private static bool SumsAgree(ParsedReceipt p)
    {
        var sums = Sums.Of(p.Lines.Select(l => new SumLine(l.Kind, l.Quantity ?? 1m, l.Amount)).ToList(), p.Total, p.Subtotal, p.Rounding);
        if (p.Total is null || p.Lines.Count == 0 || sums.Difference != 0m) return false;
        if (p.Subtotal is not { } sub) return true;
        decimal Of(params string[] kinds) => p.Lines.Where(l => kinds.Contains(l.Kind)).Sum(l => l.Amount);
        return sub == Of("item") || sub == Of("item", "discount") || sub == Of("item", "discount", "deposit") || sub == sums.LineTotal;
    }

    /// <summary>Net + tax = gross in every row and Σ gross = total.</summary>
    private static bool VatAddsUp(ParsedReceipt p) =>
        p.Vat.Count > 0 && p.Total is { } total && p.Vat.All(v => v.Net + v.Tax == v.Gross) && p.Vat.Sum(v => v.Gross) == total;
}
