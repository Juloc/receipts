using System.Text.Json.Serialization;

namespace Receipts.Reading;

/// <summary>What a person corrected in a line of a shop: the line as printed (<see cref="ReceiptParser.FixKey"/>) and what it really is.</summary>
public sealed record LineFix(Guid ShopId, string RawNorm, string Name, string Kind, Guid? ItemId);

/// <summary>A word of a shop's lines that was misread and how it should be; applies from <see cref="Learning.TokenFromSeen"/> receipts on.</summary>
public sealed record TokenFix(Guid ShopId, string Wrong, string Right, int Seen);

/// <summary>
/// The frame of a shop's receipts, as many of them agree on it: words of the frame and two places. The words are in <see cref="ReceiptParser.Norm"/> form, letters only, 3 to 20 long, so never a digit, never a line of an item.
/// The shop is the key of the stored row and not part of the JSON.
/// </summary>
public sealed record ShopProfile([property: JsonIgnore] Guid ShopId, string[] TotalWords, bool? QuantityBefore, bool? TaxLetterAfterPrice, string[] DiscountWords, string[] DepositWords, string[] ReturnWords)
{
    public const int Version = 1;
}

/// <summary>One receipt's layout. <paramref name="HeaderName"/> and <paramref name="VatId"/> are for the signs only and never go into a profile.</summary>
public sealed record LayoutSample(string? HeaderName, string? VatId, Guid? ParserShop, string? TotalWord, bool? QuantityBefore, bool? TaxLetterAfterPrice, string[] DiscountWords, string[] DepositWords, string[] ReturnWords);

/// <summary>All the parser takes for one person: the built-in and their own signs, their own fixes, the profiles of the chains and of their own shops.</summary>
public sealed record Learned(IReadOnlyList<ShopSign> Signs, IReadOnlyList<LineFix> LineFixes, IReadOnlyList<TokenFix> TokenFixes, IReadOnlyList<ShopProfile> Profiles)
{
    public static readonly Learned None = new([], [], [], []);
}

/// <summary>A stored line as learning reads it: <paramref name="Raw"/> is the printed line (null for a line typed by hand), <paramref name="Origin"/> is <c>parser</c>, <c>ai</c> or <c>person</c>.</summary>
public sealed record TaughtLine(string? Raw, string Name, string Kind, Guid? ItemId, string Origin);
