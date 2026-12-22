namespace Receipts.Reading;

/// <summary>
/// What a confirmed receipt teaches (ARCHITECTURE section 4), pure. Signs and fixes are the person's own; a profile holds features and words of the frame only. A line of the AI teaches nothing (R11).
/// </summary>
public static class Learning
{
    public const int MinReceipts = 3, LastReceipts = 20, MaxTokenEdits = 2, TokenFromSeen = 2;
    public const double Agreement = 0.90;

    /// <summary>
    /// Name and VAT sign of a receipt whose shop a person's confirm stands for: picked by them (<c>person</c>), or the printed name the parser found and they confirmed (<c>parser</c>). Empty for an invoice or an order and for a shop of the AI.
    /// Never an address or a phone number: only the header name and the VAT id.
    /// </summary>
    public static IReadOnlyList<ShopSign> SignsOf(LayoutSample layout, Guid shopId, string receiptKind, string? shopOrigin)
    {
        if (receiptKind != "receipt" || shopOrigin is not ("person" or "parser")) return [];
        var signs = new List<ShopSign>(2);
        if (layout.HeaderName is { } header && ReceiptParser.Norm(header) is { Length: > 0 } name) signs.Add(new ShopSign(shopId, "name", name));
        if (layout.VatId is { } id && ReceiptParser.Norm(id) is { Length: > 0 } vat) signs.Add(new ShopSign(shopId, "vat", vat));
        return signs;
    }

    /// <summary>One fix for each line the person changed against what the parser makes of its printed line: another name or another kind.</summary>
    public static IReadOnlyList<LineFix> LineFixesOf(Guid shopId, IReadOnlyList<TaughtLine> lines) =>
    [
        .. Changed(lines)
            .Where(l => l.Name != ReceiptParser.NameOf(l.Raw!) || l.Kind != ReceiptParser.KindOf(l.Raw!))
            .Select(l => new LineFix(shopId, ReceiptParser.FixKey(l.Raw!), l.Name, l.Kind, l.ItemId))
            .Where(f => f.RawNorm.Length > 0)
            .GroupBy(f => f.RawNorm, StringComparer.Ordinal).Select(g => g.Last()),
    ];

    /// <summary>The misread words of the changed lines: printed name and new name have as many words, and a word differs by one or two letters (case apart). Each pair once per receipt.</summary>
    public static IReadOnlyList<(string Wrong, string Right)> TokenPairsOf(IReadOnlyList<TaughtLine> lines)
    {
        var pairs = new List<(string, string)>();
        foreach (var line in Changed(lines))
        {
            var printed = ReceiptParser.NameOf(line.Raw!).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var written = line.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (printed.Length != written.Length) continue;
            for (var i = 0; i < printed.Length; i++)
            {
                if (!Word(printed[i]) || !Word(written[i])) continue;
                var away = Distance(printed[i].ToLowerInvariant(), written[i].ToLowerInvariant());
                if (away >= 1 && away <= MaxTokenEdits) pairs.Add((printed[i], written[i]));
            }
        }
        return [.. pairs.Distinct()];

        static bool Word(string w) => w.Count(char.IsLetter) >= 4 && !w.Any(char.IsDigit);
    }

    /// <summary>
    /// The sample with the first word of each printed discount, deposit and return line that the parser or a person stands for. Only the word as printed enters: never the name a person typed, so a line added by hand says nothing.
    /// </summary>
    public static LayoutSample WithFrameWords(LayoutSample layout, IReadOnlyList<TaughtLine> lines)
    {
        string[] Words(string[] had, string kind) =>
        [
            .. had.Concat(lines.Where(l => l.Kind == kind && l.Origin is "person" or "parser" && l.Raw is not null)
                .Select(l => ReceiptParser.FrameWord(ReceiptParser.NameOf(l.Raw!))).OfType<string>()).Distinct(StringComparer.Ordinal),
        ];
        return layout with { DiscountWords = Words(layout.DiscountWords, "discount"), DepositWords = Words(layout.DepositWords, "deposit"), ReturnWords = Words(layout.ReturnWords, "deposit_return") };
    }

    /// <summary>
    /// The profile of a shop from its last receipts: a feature enters when at least <see cref="MinReceipts"/> of them show it and it is in at least <see cref="Agreement"/> of those that show that feature at all.
    /// Null with too few receipts or when nothing is agreed on. Header name, VAT id and shop of a sample are never read.
    /// </summary>
    public static ShopProfile? Rebuild(Guid shopId, IReadOnlyList<LayoutSample> samples)
    {
        if (samples.Count < MinReceipts) return null;
        var profile = new ShopProfile(shopId,
            Agreed(samples.Select(s => s.TotalWord is { } w ? [w] : Array.Empty<string>())),
            Agreed(samples.Select(s => s.QuantityBefore)),
            Agreed(samples.Select(s => s.TaxLetterAfterPrice)),
            Agreed(samples.Select(s => s.DiscountWords)),
            Agreed(samples.Select(s => s.DepositWords)),
            Agreed(samples.Select(s => s.ReturnWords)));
        return profile.TotalWords.Length == 0 && profile.QuantityBefore is null && profile.TaxLetterAfterPrice is null && profile.DiscountWords.Length == 0 && profile.DepositWords.Length == 0 && profile.ReturnWords.Length == 0 ? null : profile;
    }

    private static bool Enough(int with, int of) => with >= MinReceipts && with >= Agreement * of;

    private static bool? Agreed(IEnumerable<bool?> values)
    {
        var shown = values.OfType<bool>().ToList();
        var yes = shown.Count(v => v);
        return Enough(yes, shown.Count) ? true : Enough(shown.Count - yes, shown.Count) ? false : null;
    }

    private static string[] Agreed(IEnumerable<string[]> perReceipt)
    {
        var shown = perReceipt.Where(w => w.Length > 0).ToList();
        return [.. shown.SelectMany(w => w.Distinct(StringComparer.Ordinal)).GroupBy(w => w, StringComparer.Ordinal).Where(g => Enough(g.Count(), shown.Count)).Select(g => g.Key).Order(StringComparer.Ordinal)];
    }

    private static IEnumerable<TaughtLine> Changed(IReadOnlyList<TaughtLine> lines) => lines.Where(l => l.Origin == "person" && !string.IsNullOrWhiteSpace(l.Raw));

    /// <summary>The Levenshtein distance: how many letters must be put in, taken out or changed.</summary>
    private static int Distance(string a, string b)
    {
        var row = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(row[j - 1] + 1, above + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }
}
