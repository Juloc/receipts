using Base.Core;

namespace Receipts.Receipts;

/// <summary>The words of the states of a receipt, as keys of the texts.</summary>
public static class ReceiptStates
{
    public const string Reading = "reading", ToCheck = "to_check", Confirmed = "confirmed", Failed = "failed";
    /// <summary>The states a list can be filtered by, written once (the page and <c>ReadReceipts</c> both read this list); "all" is no filter.</summary>
    public static readonly string[] Filters = ["all", ToCheck, Reading, Failed, Confirmed];
}

/// <param name="Month">The month as <c>yyyy-MM</c>; null or a text that is no month is this month.</param>
/// <param name="State">One of <c>all</c>, <c>to_check</c>, <c>reading</c>, <c>failed</c>, <c>confirmed</c>; anything else is <c>all</c>.</param>
/// <param name="Search">A word of the shop or of a line, or null.</param>
/// <param name="After">The cursor of the previous page (its <c>next</c>); null starts the list.</param>
/// <param name="Limit">How many receipts at most; kept between 1 and 50.</param>
public sealed record ReceiptsQuery(string? Month = null, string? State = null, string? Search = null, string? After = null, int Limit = 50);

/// <summary>One row of the list. <paramref name="DaySum"/> is the sum of the totals of the same day and currency among the receipts that match the filter (the band of the day shows it).</summary>
public sealed record ReceiptListRow(Guid Id, string Shop, DateOnly? Day, DateOnly SortDay, decimal? Total, string Currency, int LineCount, string State, bool Shared, decimal? DaySum);

public sealed record ReceiptList(Page<ReceiptListRow> Rows);

public sealed record ReceiptLineRow(int Position, string Kind, string Name, decimal Quantity, string? Unit, decimal? UnitPrice, decimal Amount, string Origin);

/// <summary>A receipt for the editor: its head, its lines in order, the sums with the reasons, and what the person may do with it. <paramref name="Waiting"/> are the reason codes the reading stored (the checks of milestone 2); <paramref name="DuplicateOf"/> is the receipt it may duplicate.</summary>
public sealed record ReceiptView(
    Guid Id, int Version, string State, string Kind, string Shop, DateOnly? Day, TimeOnly? Time, string Currency, decimal? Total, string Payment, string Source,
    decimal? AcceptedDifference, bool DifferenceAccepted, bool CanWrite, bool Shared, DateTimeOffset CreatedAt,
    IReadOnlyList<ReceiptLineRow> Lines, SumsResult Sums, IReadOnlyList<SourceRow> Sources,
    IReadOnlyList<string>? Waiting = null, Guid? DuplicateOf = null, string? ConfirmedBy = null, AiOpenChange? AiChange = null);

/// <summary>The AI's change of a receipt that can still be undone (its owner is shown it), and when it was made.</summary>
public sealed record AiOpenChange(Guid Id, string Kind, DateTimeOffset At);

/// <summary>One line of the form as it was typed: the texts are read by the service (R1). <paramref name="Index"/> is the number the form gave the line; it names the wrong field.</summary>
public sealed record LineInput(int Index, string Kind, string Name, string Quantity, string UnitPrice, string Amount);

/// <summary>A save of the head and all lines of a receipt. <paramref name="Version"/> is the version the form was made from.</summary>
public sealed record SaveReceiptInput(Guid Id, int Version, string Shop, string Day, string Time, string Kind, string Payment, string Currency, string Total, IReadOnlyList<LineInput> Lines);

/// <summary>A receipt and the version the person saw: a step on the sums (accept, confirm) refuses when somebody changed it since.</summary>
public sealed record ReceiptAt(Guid Id, int Version);

/// <summary>One original of a receipt, in order: the stored file it is, its kind, its name, and (while the receipt is being read) whether it is the first.</summary>
public sealed record SourceRow(Guid Id, Guid FileId, int Position, string Name, string MediaType);

/// <summary>A file the person put on a receipt that did not become a source: the same bytes are already a source (of this receipt or another one, <paramref name="Other"/>).</summary>
public sealed record StrayFile(Guid FileId, string Name, Guid? Other);

/// <summary>What the capture page shows: the receipt being filled with photos, its sources in order, and the files that were not taken because they were there already.</summary>
public sealed record CaptureView(Guid Id, string State, IReadOnlyList<SourceRow> Sources, IReadOnlyList<StrayFile> Strays);

/// <summary>A source of a receipt, for a step on it (remove, move to the front).</summary>
public sealed record SourceAt(Guid Receipt, Guid Source);

/// <summary>What "Fertig" found: how many originals stay, and the code of the first one that was refused and removed (null: none).</summary>
public sealed record FinishResult(int Kept, string? Refused);
