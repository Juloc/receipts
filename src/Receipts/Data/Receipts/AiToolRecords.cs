namespace Receipts.Receipts;

// What the AI's tools take and answer. Amounts, quantities and days are strings (a point as the decimal mark, yyyy-MM-dd), so no digit is lost on the way.

public sealed record AiReceiptsQuery(string From, string To, string? State = null, string? After = null);

public sealed record AiSearchQuery(string Query, string? From = null, string? To = null, string? State = null, string? After = null);

public sealed record AiQueueQuery(string? After = null);

public sealed record AiReceiptRow(Guid Id, int Version, string State, string? Day, string? Time, string Shop, string? Total, string Currency, IReadOnlyList<string> Reasons, int Lines);

/// <summary>One page of receipts; <paramref name="Next"/> is the <c>after</c> of the next one, null on the last.</summary>
public sealed record AiReceiptRows(IReadOnlyList<AiReceiptRow> Receipts, string? Next);

public sealed record AiReceiptAt(Guid Id, int? FromLine = null);

public sealed record AiLine(int Position, string Kind, string Name, string Quantity, string? Unit, string? UnitPrice, string Amount, string Origin);

public sealed record AiReceipt(Guid Id, int Version, string State, string Kind, string Shop, string? Day, string? Time, string Currency, string? Total, string Payment, string Source, string LineTotal, string? Difference,
    bool DifferenceAccepted, IReadOnlyList<string> Reasons, Guid? DuplicateOf, string? ConfirmedBy, int LineCount, IReadOnlyList<AiLine> Lines, int? NextLine, Guid? UndoId);

public sealed record AiTextQuery(Guid Id, int Page = 1);

public sealed record AiText(Guid Id, int Page, int Pages, IReadOnlyList<string> Lines, string? Note);

/// <summary>A line as the AI sends it. <paramref name="Amount"/> is signed as printed: a discount is negative.</summary>
public sealed record AiLineInput(string Name, string Amount, string? Kind = null, string? Quantity = null, string? UnitPrice = null);

public sealed record AiCreateReceipt(string? Shop = null, string? Day = null, string? Time = null, string? Kind = null, string? Payment = null, string? Currency = null, string? Total = null, IReadOnlyList<AiLineInput>? Lines = null);

/// <summary>A change of the head: a field that is left out stays, an empty text clears it.</summary>
public sealed record AiHeadChange(Guid Id, int Version, string? Shop = null, string? Day = null, string? Time = null, string? Kind = null, string? Payment = null, string? Currency = null, string? Total = null);

public sealed record AiLinesChange(Guid Id, int Version, IReadOnlyList<AiLineInput> Lines);

public sealed record AiAccept(Guid Id, int Version, string Difference);

/// <summary>What a write answers. <paramref name="Id"/> is the CHANGE, what <c>undo_receipt_change</c> takes: base records the <c>id</c> of a tool's answer and hands it to the undo, so its Undo button takes back exactly this change.</summary>
public sealed record ReceiptChanged(Guid Id, Guid ReceiptId, int Version, string State, IReadOnlyList<string> Reasons);

/// <summary>What an undo and a restore answer: the receipt as it stands now.</summary>
public sealed record ReceiptNow(Guid ReceiptId, int Version, string State, IReadOnlyList<string> Reasons);

/// <param name="What"><c>sign</c> (then <paramref name="Id"/> is the sign), <c>line_fix</c> or <c>token_fix</c> (then <paramref name="Id"/> is the shop).</param>
public sealed record AiForget(string What, Guid Id, string? Raw = null, string? Wrong = null, string? Right = null);
