using Base.Core;

namespace Receipts.Receipts;

/// <summary>A receipt of the person in the bin: who put it there (<c>person</c>, <c>ai</c>, or null for one older than this record; <paramref name="Name"/> is the person's) and when.</summary>
public sealed record BinRow(Guid Id, string Shop, DateOnly? Day, decimal? Total, string Currency, DateTimeOffset DeletedAt, string? DeletedBy, string Name);

public sealed record BinList(Page<BinRow> Rows);
