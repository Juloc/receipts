using Receipts.Reading;

namespace Receipts.Learnings;

/// <summary>What the page "Gelernt" asks for: everything, or what belongs to one shop.</summary>
public sealed record LearnedQuery(Guid? ShopId = null, int Offset = 0, int Limit = LearnedQuery.MaxLimit)
{
    public const int MaxLimit = 30;
}

public sealed record LearnedSignRow(Guid Id, Guid ShopId, string ShopName, string Kind, string ValueNorm);

public sealed record LineFixRow(Guid ShopId, string ShopName, string RawNorm, string Name, string Kind, int Seen, DateTimeOffset LastAt);

public sealed record TokenFixRow(Guid ShopId, string ShopName, string Wrong, string Right, int Seen, DateTimeOffset LastAt);

/// <summary><paramref name="Shared"/>: the profile of a built-in chain, which every person's confirmed receipts feed.</summary>
public sealed record ProfileRow(Guid ShopId, string ShopName, bool Shared, int FromReceipts, DateTimeOffset UpdatedAt, ShopProfile Profile);

/// <summary>The person's own signs and fixes, and the profiles of the chains and of their own shops (read-only).</summary>
public sealed record LearnedView(IReadOnlyList<LearnedSignRow> Signs, IReadOnlyList<LineFixRow> LineFixes, IReadOnlyList<TokenFixRow> TokenFixes, IReadOnlyList<ProfileRow> Profiles, bool More = false);

public sealed record LineFixKey(Guid ShopId, string RawNorm);

public sealed record TokenFixKey(Guid ShopId, string Wrong, string Right);
