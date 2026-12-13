using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>Each check of "Sure" alone: a sure receipt, changed in one place, fails exactly that check.</summary>
public class SureChecksTests
{
    private static readonly DateOnly Upload = new(2026, 12, 13);
    private static readonly CheckContext Text = new(Rungs.Text, false, Upload, null);

    private static ParsedLine Item(decimal amount) => new("item", "ARTIKEL", null, null, null, amount, 'B', [1]);

    private static ParsedReceipt Sure() => new("Muster-Markt", Guid.NewGuid(), Upload, new TimeOnly(14, 32), "1", 3.68m, null, null, 3.68m, [Item(1.19m), Item(2.49m)],
        [new VatRow('B', 7m, 3.44m, 0.24m, 3.68m)], [], false, 1f);

    [Fact]
    public void A_sure_receipt_has_no_reason_and_may_confirm_itself()
    {
        Assert.Empty(SureChecks.Reasons(Sure(), Text));
        Assert.True(SureChecks.MayAutoConfirm([], Text));
    }

    [Fact] public void Lines_that_do_not_add_up() => Assert.Equal([Check.SumMismatch], SureChecks.Reasons(Sure() with { Total = 3.69m, Vat = [new VatRow('B', 7m, 3.45m, 0.24m, 3.69m)], Paid = 3.69m }, Text));
    [Fact] public void A_total_that_is_missing() => Assert.Equal([Check.SumMismatch, Check.NoCrossCheck], SureChecks.Reasons(Sure() with { Total = null }, Text));
    [Fact] public void Rounding_counts_in_the_equation() => Assert.Empty(SureChecks.Reasons(Sure() with { Total = 3.70m, Rounding = 0.02m, Paid = 3.70m, Vat = [new VatRow('B', 7m, 3.46m, 0.24m, 3.70m)] }, Text));
    [Fact] public void A_subtotal_that_matches_neither_sum() => Assert.Equal([Check.SumMismatch], SureChecks.Reasons(Sure() with { Subtotal = 9.99m }, Text));

    [Fact] public void Neither_the_tax_table_nor_the_paid_amount_agrees() => Assert.Equal([Check.NoCrossCheck], SureChecks.Reasons(Sure() with { Paid = 4m, Vat = [new VatRow('B', 7m, 3m, 0.21m, 3.21m)] }, Text));
    [Fact] public void The_paid_amount_alone_is_a_cross_check() => Assert.Empty(SureChecks.Reasons(Sure() with { Vat = [] }, Text));
    [Fact] public void The_tax_table_alone_is_a_cross_check() => Assert.Empty(SureChecks.Reasons(Sure() with { Paid = null }, Text));
    [Fact] public void A_tax_row_that_does_not_add_up_is_no_cross_check() => Assert.Equal([Check.NoCrossCheck], SureChecks.Reasons(Sure() with { Paid = null, Vat = [new VatRow('B', 7m, 3.45m, 0.24m, 3.68m)] }, Text));

    [Fact] public void One_line_is_too_few_unless_the_tax_table_is_the_cross_check()
    {
        var one = Sure() with { Total = 1.19m, Lines = [Item(1.19m)], Paid = 1.19m, Vat = [] };
        Assert.Equal([Check.TooFewLines], SureChecks.Reasons(one, Text));
        Assert.Empty(SureChecks.Reasons(one with { Vat = [new VatRow('B', 7m, 1.11m, 0.08m, 1.19m)] }, Text));
    }

    [Fact] public void A_line_nobody_placed() => Assert.Equal([Check.Unclassified], SureChecks.Reasons(Sure() with { Unclassified = [7] }, Text));
    [Fact] public void An_unknown_shop() => Assert.Equal([Check.ShopUnknown], SureChecks.Reasons(Sure() with { ShopId = null }, Text));

    [Fact] public void A_day_after_the_upload_or_too_long_before_it_or_missing()
    {
        Assert.Equal([Check.DayOutOfRange], SureChecks.Reasons(Sure() with { Day = Upload.AddDays(1) }, Text));
        Assert.Equal([Check.DayOutOfRange], SureChecks.Reasons(Sure() with { Day = Upload.AddDays(-61) }, Text));
        Assert.Empty(SureChecks.Reasons(Sure() with { Day = Upload.AddDays(-60) }, Text));
        Assert.Equal([Check.DayOutOfRange], SureChecks.Reasons(Sure() with { Day = null }, Text));
    }

    [Fact] public void The_lowest_confidence_of_a_photo_counts_but_not_of_a_text_layer()
    {
        var shaky = Sure() with { MinPriceConfidence = 0.89f };
        Assert.Equal([Check.LowConfidence], SureChecks.Reasons(shaky, Text with { Rung = Rungs.Ocr }));
        Assert.Equal([Check.LowConfidence], SureChecks.Reasons(shaky, Text with { Rung = Rungs.PaperlessText }));
        Assert.Empty(SureChecks.Reasons(shaky, Text));
        Assert.Empty(SureChecks.Reasons(Sure() with { MinPriceConfidence = 0.90f }, Text with { Rung = Rungs.Ocr }));
    }

    [Fact] public void A_repaired_digit() => Assert.Equal([Check.DigitRepaired], SureChecks.Reasons(Sure() with { DigitRepaired = true }, Text));
    [Fact] public void A_possible_duplicate() => Assert.Equal([Check.MaybeDuplicate], SureChecks.Reasons(Sure(), Text with { DuplicateOf = Guid.NewGuid() }));

    [Fact] public void Reasons_come_in_the_order_of_the_table() =>
        Assert.Equal([Check.SumMismatch, Check.TotalTwice, Check.NoCrossCheck, Check.TooFewLines, Check.Unclassified, Check.ShopUnknown, Check.DayOutOfRange, Check.LowConfidence, Check.DigitRepaired, Check.MaybeDuplicate],
            SureChecks.Reasons(new ParsedReceipt(null, null, null, null, null, null, null, null, null, [], [], [1], true, 0.1f, true), Text with { Rung = Rungs.Ocr, DuplicateOf = Guid.NewGuid() }));

    [Fact] public void Only_the_text_rung_or_a_shop_with_a_profile_confirms_itself()
    {
        Assert.False(SureChecks.MayAutoConfirm([], Text with { Rung = Rungs.Ocr }));
        Assert.False(SureChecks.MayAutoConfirm([], Text with { Rung = Rungs.PaperlessText }));
        Assert.True(SureChecks.MayAutoConfirm([], Text with { Rung = Rungs.Ocr, ShopHasProfile = true }));
        Assert.False(SureChecks.MayAutoConfirm([Check.ShopUnknown], Text));
    }

    // R1: decision 8, the AI never confirms, with or without a profile
    [Theory]
    [InlineData(Rungs.AiText, false)]
    [InlineData(Rungs.AiText, true)]
    [InlineData(Rungs.AiImage, false)]
    [InlineData(Rungs.AiImage, true)]
    public void An_ai_rung_never_confirms_itself(string rung, bool profile) =>
        Assert.False(SureChecks.MayAutoConfirm([], Text with { Rung = rung, ShopHasProfile = profile }));

    // R7
    [Fact] public void Two_totals_are_a_reason_of_their_own() => Assert.Equal([Check.TotalTwice], SureChecks.Reasons(Sure() with { TotalTwice = true }, Text));

    // R14: the subtotal is the sum of the items, with the discounts, with the deposits too, or of all lines
    private static ParsedReceipt WithDiscountAndDeposit(decimal? subtotal) => Sure() with
    {
        Lines = [Item(4.99m), new ParsedLine("discount", "RABATT", null, null, null, -1.00m, null, [2]), new ParsedLine("deposit", "PFAND", null, null, null, 0.25m, null, [3]), Item(1.00m)],
        Total = 5.24m, Paid = 5.24m, Subtotal = subtotal, Vat = [],
    };

    [Theory]
    [InlineData(5.99, true)]   // items only
    [InlineData(4.99, true)]   // items less the discount, before the deposit
    [InlineData(5.24, true)]   // all lines
    [InlineData(5.00, false)]
    public void A_subtotal_may_stand_before_or_after_the_discounts_and_the_deposits(double subtotal, bool agrees) =>
        Assert.Equal(agrees, !SureChecks.Reasons(WithDiscountAndDeposit((decimal)subtotal), Text).Contains(Check.SumMismatch));

    // R16: the check and the sums of the receipt are one reconciliation
    [Theory]
    [InlineData(3.68, 0.00)]
    [InlineData(3.70, 0.02)]
    [InlineData(3.70, 0.00)]
    [InlineData(3.65, -0.03)]
    public void The_check_agrees_with_the_sums_of_the_receipt(double total, double rounding)
    {
        var p = Sure() with { Total = (decimal)total, Rounding = (decimal)rounding, Vat = [], Paid = (decimal)total };
        var sums = Receipts.Sums.Of(p.Lines.Select(l => new Receipts.SumLine(l.Kind, 1m, l.Amount)).ToList(), p.Total, null, p.Rounding);
        Assert.Equal(!sums.Reasons.Contains(Receipts.Reason.SumDiffers), !SureChecks.Reasons(p, Text).Contains(Check.SumMismatch));
    }
}
