using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Receipts.Receipts;

namespace Receipts.Reading;

/// <param name="Kind">As <c>receipt_lines.kind</c>: <c>item</c>, <c>discount</c>, <c>deposit</c> or <c>deposit_return</c>.</param>
/// <param name="SourceLines">The numbers (counting from 1, empty lines left out) of the lines it was made from.</param>
public sealed record ParsedLine(string Kind, string Name, decimal? Quantity, string? Unit, decimal? UnitPrice, decimal Amount, char? TaxLetter, int[] SourceLines)
{
    /// <summary>The item of the person's catalogue, when a learned line fix names one.</summary>
    public Guid? ItemId { get; init; }

    /// <summary>The printed line that carries the name, as read (blanks collapsed); what a fix of this line is keyed on.</summary>
    public string? Raw { get; init; }
}

public sealed record VatRow(char? Letter, decimal Rate, decimal Net, decimal Tax, decimal Gross);

/// <param name="Unclassified">The numbers of the lines inside the item block that no rule could place.</param>
/// <param name="DigitRepaired">A digit was guessed from a letter (an O for a 0): a repair is a guess, so the receipt cannot confirm itself.</param>
/// <param name="MinPriceConfidence">The lowest confidence of a line that holds a number that enters the sum (price, quantity line with an amount, subtotal, rounding, total).</param>
/// <param name="Payment"><c>card</c> or <c>cash</c> when a line after the total says so (<see cref="ReceiptParser.PaymentOf"/>), else null.</param>
/// <param name="TotalTwice">A second total line has another amount that the lines between the two do not explain.</param>
public sealed record ParsedReceipt(string? ShopName, Guid? ShopId, DateOnly? Day, TimeOnly? Time, string? ReceiptNo,
    decimal? Total, decimal? Subtotal, decimal? Rounding, decimal? Paid, IReadOnlyList<ParsedLine> Lines, IReadOnlyList<VatRow> Vat,
    IReadOnlyList<int> Unclassified, bool DigitRepaired, float MinPriceConfidence, bool TotalTwice = false, LayoutSample? Layout = null, string? Payment = null);

/// <summary>How a shop is recognised in a header: <c>Kind</c> is <c>name</c> or <c>vat</c>, <c>ValueNorm</c> the value in <see cref="ReceiptParser.Norm"/> form.</summary>
public sealed record ShopSign(Guid ShopId, string Kind, string ValueNorm);

/// <summary>
/// Steps 2 to 6 of the parser (ARCHITECTURE section 3), pure: the header and the shop, the item block from the first price line to the total line, the numbers, the lines after the total. It guesses nothing it cannot say:
/// a line it cannot place is listed in <see cref="ParsedReceipt.Unclassified"/>, and the checks make a person look. What the person taught (step 5, <see cref="Learned"/>) is applied in a second pass, once the first one knows the shop.
/// </summary>
public static partial class ReceiptParser
{
    private const string Money = @"(?:[0-9]{1,3}(?:\.[0-9]{3})+,[0-9]{2}|[0-9]+[.,][0-9]{2})";
    private const string Digit = @"[0-9OolISB]";

    /// <summary>A price at the end of a line: digits, the decimal mark and two digits (letters that look like digits allowed: those are repairs), an optional minus after it, an optional tax letter.</summary>
    [GeneratedRegex(@"^(?<name>.*?)\s*(?<![\w.,])(?<amt>(?:-\s?)?[0-9]" + Digit + @"*(?:[.,][0-9]{3})*[.,]" + Digit + @"{2}-?)(?![\w.,])(?:\s+(?<tax>[A-Z1-9])|\s*(?<tax>\*))?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PriceTail();

    [GeneratedRegex(@"^" + Numbers.QuantityCore + @"\s*(?:[xX*]|à)\s*(?<p>[0-9]+[.,][0-9]{1,4})\s*(?:EUR|€)?\s*(?:/\s*(?:kg|g|l|ml|stk|stück|stueck|st)\.?)?(?:\s+(?<amt>-?[0-9]+[.,][0-9]{2}-?)(?:\s+(?<tax>[A-Z1-9]|\*))?)?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QuantityLine();

    [GeneratedRegex(@"^(summe|zu zahlen|total|gesamt|gesamtsumme|gesamtbetrag|endbetrag)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TotalWord();

    [GeneratedRegex(@"^(zwischensumme|zwischensume|subtotal|teilsumme)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SubtotalWord();

    [GeneratedRegex(@"^(rundung|rundungsdifferenz|rundungsausgleich)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoundingWord();

    [GeneratedRegex(@"^(pfandrück|pfand rück|pfandrueck|pfandbon|leergut)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReturnWord();

    /// <summary>A deposit is the word "Pfand" (also after "Einweg" or "Mehrweg"); "EINWEGGRILL" or "MEHRWEG JOGHURT" are items.</summary>
    [GeneratedRegex(@"^((einweg|mehrweg)\s*)?pfand", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DepositWord();

    /// <summary>A discount word as the whole name (R6): "RABATT", "COUPON 5%". "AKTION KAFFEE", "SPARPREIS BUTTER" and "GUTSCHEINKARTE" are items; a negative amount makes a discount whatever the name.</summary>
    [GeneratedRegex(@"^(rabatt|aktion|coupon|gutschein|preisvorteil|ermäßigung|nachlass|sparpreis|preisnachlass)\b[\s0-9%.,:-]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DiscountWord();

    [GeneratedRegex(@"^(gegeben|bar\b|bargeld|ec\b|ec-karte|karte|kartenzahlung|girocard|visa|mastercard|bezahlt|gezahlt|zahlung|kreditkarte|geg\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PaidWord();

    /// <summary>What was handed over in cash: "Gegeben", "Geg. BAR", "Bar".</summary>
    [GeneratedRegex(@"^(gegeben|geg\b|bar\b|bargeld)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GivenWord();

    [GeneratedRegex(@"^(rückgeld|rueckgeld|wechselgeld)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ChangeWord();

    [GeneratedRegex(@"^(?<l>[A-Z])?\s*(?<r>[0-9]{1,2}(?:[.,][0-9]{1,2})?)\s*%\s+(?<a>" + Money + @")\s+(?<b>" + Money + @")\s+(?<c>" + Money + @")\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex VatLine();

    [GeneratedRegex(@"(?<![0-9])(?<d>[0-9]{2})\.(?<m>[0-9]{2})\.(?<y>[0-9]{4}|[0-9]{2})(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex DayText();

    [GeneratedRegex(@"(?<![0-9])(?<h>[01][0-9]|2[0-3]):(?<n>[0-5][0-9])(?::[0-5][0-9])?(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex TimeText();

    [GeneratedRegex(@"(beleg|bon|kassenbon)[-\s]*(nr|nummer)?\.?\s*:?\s*(?<n>[0-9]{2,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReceiptNoText();

    [GeneratedRegex(@"(?<![0-9.,])[0-9]+,[0-9]{2}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex CommaAmount();

    [GeneratedRegex(@"(?<![A-Za-z0-9])DE\s?[0-9]{9}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex VatId();

    /// <summary>The words that name a card, as whole words ("Kundenkarte" or "Treue-Karte" name none).</summary>
    [GeneratedRegex(@"(?<![\p{L}\p{N}-])(karte|kartenzahlung|ec|ec-karte|girocard|visa|mastercard|kreditkarte|debit)(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CardWord();

    [GeneratedRegex(@"(?<![\p{L}\p{N}-])(bar|barzahlung|bargeld)(?![\p{L}\p{N}-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CashWord();

    /// <summary>How it was paid, from the lines after the total: <c>card</c> or <c>cash</c>; null when they say both or neither.</summary>
    public static string? PaymentOf(IEnumerable<string> afterTotal)
    {
        var (card, cash) = (false, false);
        foreach (var line in afterTotal)
        {
            card |= CardWord().IsMatch(line);
            cash |= CashWord().IsMatch(line);
        }
        if (card == cash) return null;
        return card ? "card" : "cash";
    }

    /// <summary>The form of a name or an id that signs compare in: lower case letters and digits only.</summary>
    public static string Norm(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var ch in s.ToLowerInvariant()) if (char.IsLetterOrDigit(ch)) b.Append(ch);
        return b.ToString();
    }

    private sealed record TextLine(int No, string Text, float MinConfidence);

    private enum K { Blank, Price, Qty, Name, Total, Subtotal, Rounding }

    private sealed record Cls(int Index, K Kind, string Text)
    {
        public string Name = "";
        public decimal Amount;
        public char? Tax;
        public decimal Q, UnitPrice;
        public string? Unit;
        public decimal? QtyAmount;
        public bool Used;
        public List<int> Sources = [Index];
        public string Raw = Text;
        /// <summary>For a price line that a quantity line was joined to: true when the quantity line stood before it.</summary>
        public bool? QtyBefore;
    }

    public static ParsedReceipt Parse(IReadOnlyList<ReadLine> input, IReadOnlyList<ShopSign> signs) => Parse(input, Learned.None with { Signs = signs });

    public static ParsedReceipt Parse(IReadOnlyList<ReadLine> input, Learned learned)
    {
        var lines = input.Where(l => !string.IsNullOrWhiteSpace(l.Text)).Select((l, i) => new TextLine(i + 1, l.Text.Trim(), l.Confidence)).ToList();
        var first = Pass(lines, learned.Signs, null);
        if (first.ShopId is not { } shop || Known.Of(learned, shop) is not { } known) return first;
        var second = Pass(lines, learned.Signs, known);
        // the shop and the header stay as they were read: a token fix is for the lines, never for what the signs are learned from
        return second with
        {
            ShopName = first.ShopName, ShopId = first.ShopId,
            Layout = second.Layout! with { HeaderName = first.Layout!.HeaderName, VatId = first.Layout.VatId, ParserShop = first.Layout.ParserShop },
        };
    }

    /// <summary>What was learned for one shop, ready for the lines; null when there is nothing.</summary>
    private sealed record Known(Dictionary<string, LineFix> Lines, Dictionary<string, string> Words, ShopProfile? Profile)
    {
        public static Known? Of(Learned learned, Guid shop)
        {
            var fixes = learned.LineFixes.Where(f => f.ShopId == shop && f.RawNorm.Length > 0).GroupBy(f => f.RawNorm).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var words = new Dictionary<string, string>(StringComparer.Ordinal);
            // a word with a digit is never written or replaced: a token fix cannot change money
            foreach (var g in learned.TokenFixes.Where(f => f.ShopId == shop && f.Seen >= Learning.TokenFromSeen && !f.Wrong.Any(char.IsDigit) && !f.Right.Any(char.IsDigit)).GroupBy(f => f.Wrong, StringComparer.Ordinal))
            {
                var most = g.Where(f => f.Seen == g.Max(x => x.Seen)).Select(f => f.Right).Distinct(StringComparer.Ordinal).ToList();
                if (most.Count == 1) words[g.Key] = most[0];
            }
            var profile = learned.Profiles.FirstOrDefault(p => p.ShopId == shop);
            return fixes.Count == 0 && words.Count == 0 && profile is null ? null : new Known(fixes, words, profile);
        }

        public string Apply(string text) => Words.Count == 0 ? text : string.Join(' ', Regex.Replace(text, @"\s+", " ").Split(' ').Select(w => Words.GetValueOrDefault(w, w)));
    }

    private static ParsedReceipt Pass(List<TextLine> lines, IReadOnlyList<ShopSign> signs, Known? known)
    {
        // a point as decimal mark ("1.29") is read only on a receipt that has no comma form at all
        var allowDot = !lines.Any(l => CommaAmount().IsMatch(l.Text));
        var repaired = false;
        var cls = new List<Cls>(lines.Count);
        foreach (var l in lines)
        {
            var c = Classify(known is null ? l : l with { Text = known.Apply(l.Text) }, allowDot, ref repaired);
            c.Raw = Regex.Replace(l.Text, @"\s+", " ").Trim();
            if (c.Kind == K.Price && known?.Profile is { } profile && profile.TotalWords.Any(w => Norm(c.Name).StartsWith(w, StringComparison.Ordinal))) c = new Cls(c.Index, K.Total, c.Text) { Name = c.Name, Amount = c.Amount, Tax = c.Tax, Raw = c.Raw };
            cls.Add(c);
        }

        var totalAt = cls.FindIndex(c => c.Kind == K.Total);
        var firstTotalAt = totalAt;
        var totalTwice = false;
        if (totalAt >= 0) (totalAt, totalTwice) = LastTotal(cls, totalAt, known);
        var firstPrice = cls.FindIndex(c => c.Kind is K.Price or K.Qty && (totalAt < 0 || c.Index < totalAt));
        // a name line right before a quantity line that carries its own amount belongs to the block
        if (firstPrice > 0 && cls[firstPrice] is { Kind: K.Qty, QtyAmount: not null } && cls[firstPrice - 1].Kind == K.Name) firstPrice--;
        var blockEnd = totalAt >= 0 ? totalAt : cls.Count;

        var header = firstPrice >= 0 ? cls.Take(firstPrice).ToList() : cls.Take(blockEnd).ToList();
        var (shopName, shopId) = FindShop(header, signs);
        var vatId = header.Take(10).Select(h => VatId().Match(h.Text)).Where(m => m.Success).Select(m => Norm(m.Value)).FirstOrDefault();

        var parsed = new List<ParsedLine>();
        var unclassified = new List<int>();
        var sides = new List<bool>();   // where the joined quantity lines stood
        decimal? subtotal = null, rounding = null;
        if (firstPrice >= 0)
        {
            var block = cls.Skip(firstPrice).Take(blockEnd - firstPrice).ToList();
            JoinQuantities(block, known?.Profile?.QuantityBefore);
            for (var i = 0; i < block.Count; i++)
            {
                var c = block[i];
                switch (c.Kind)
                {
                    case K.Blank: break;
                    case K.Total: break;   // the first of two totals that the lines between them explain
                    case K.Subtotal: subtotal ??= c.Amount; break;
                    case K.Rounding: rounding ??= c.Amount; break;
                    case K.Price when firstTotalAt >= 0 && c.Index > firstTotalAt && IsPayment(c): break;   // between two totals: paid, change and VAT rows are no lines
                    case K.Price:
                        parsed.Add(ToLine(c, known));
                        if (c.QtyBefore is { } side) sides.Add(side);
                        break;
                    default:
                        if (!c.Used) unclassified.Add(lines[c.Index].No);
                        break;
                }
            }
        }

        decimal? total = totalAt >= 0 ? cls[totalAt].Amount : null;
        var after = cls.Skip(totalAt >= 0 ? totalAt + 1 : cls.Count).ToList();
        if (rounding is null) rounding = after.Where(c => c.Kind == K.Rounding).Select(c => (decimal?)c.Amount).FirstOrDefault();
        var vat = new List<VatRow>();
        decimal? paid = null, given = null, change = null;
        foreach (var c in after)
        {
            var text = c.Text;
            if (VatLine().Match(text) is { Success: true } v && Rate(v.Groups["r"].Value) is { } rate
                && Numbers.TryAmount(v.Groups["a"].Value, out var a) && Numbers.TryAmount(v.Groups["b"].Value, out var b) && Numbers.TryAmount(v.Groups["c"].Value, out var cc))
            {
                var (net, tax, gross) = a + b == cc ? (a, b, cc) : b + cc == a ? (b, cc, a) : (a, b, cc);
                vat.Add(new VatRow(v.Groups["l"].Success ? v.Groups["l"].Value[0] : null, rate, net, tax, gross));
            }
            else if (c.Kind == K.Price && ChangeWord().IsMatch(c.Name)) change ??= Math.Abs(c.Amount);   // some tills print the change negative
            else if (c.Kind == K.Price && PaidWord().IsMatch(c.Name))
            {
                if (GivenWord().IsMatch(c.Name)) given ??= c.Amount;
                paid ??= c.Amount;
            }
        }
        // cash: what was given less the change is what was paid
        if (change is { } ch && given is { } g) paid = g - ch;

        var day = FindDay(lines, firstPrice, totalAt, out var time, out var no);

        // every number that enters the sum counts: price lines, a quantity line with an amount, subtotal, rounding, total
        var priceWords = lines.Where(l => cls[l.No - 1] is { Kind: K.Price or K.Total or K.Subtotal or K.Rounding } or { Kind: K.Qty, QtyAmount: not null }).Select(l => l.MinConfidence).ToList();
        return new ParsedReceipt(shopName, shopId, day, time, no, total, subtotal, rounding, paid, parsed, vat, unclassified, repaired, priceWords.Count == 0 ? 1f : priceWords.Min(), totalTwice,
            new LayoutSample(shopName, vatId, shopId, totalAt >= 0 ? FrameWord(cls[totalAt].Name) : null,
                sides.Count > 0 && sides.All(x => x == sides[0]) ? sides[0] : null,
                parsed.Count > 0 && parsed.All(l => l.TaxLetter is not null) ? true : null, [], [], []),
            PaymentOf(after.Select(c => c.Text)));
    }

    /// <summary>The first word of a name as a word of the receipt's frame: in <see cref="Norm"/> form, letters only, 3 to 20 long; else null.</summary>
    internal static string? FrameWord(string name)
    {
        var word = Norm(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "");
        return word.Length is >= 3 and <= 20 && word.All(char.IsLetter) ? word : null;
    }

    /// <summary>The name part of a price line: without the currency, the price and the tax letter. A line that is no price line is its own name.</summary>
    public static string NameOf(string rawLine)
    {
        var text = Regex.Replace(rawLine, @"\s+", " ").Trim();
        return PriceTail().Match(WithoutCurrency(text)) is { Success: true } m ? m.Groups["name"].Value.Trim() : text;
    }

    /// <summary>The key of a line fix: the name without price and tax letter, so a fix survives a new price.</summary>
    public static string FixKey(string rawLine) => Norm(NameOf(rawLine));

    private static string WithoutCurrency(string text) =>
        Regex.Replace(Regex.Replace(text, @"(?<![A-Za-z/])(EUR|€)(?![\w/])", " ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), @"\s+", " ").Trim();

    private static bool IsPayment(Cls c) => PaidWord().IsMatch(c.Name) || ChangeWord().IsMatch(c.Name) || VatLine().IsMatch(c.Text);

    /// <summary>
    /// A second total line (a name without digits, so no VAT row) with another amount is a reason, unless what the lines between the two print explains the difference:
    /// then the later one is the total and the lines between belong to the receipt.
    /// </summary>
    private static (int At, bool Twice) LastTotal(List<Cls> cls, int first, Known? known)
    {
        var at = first;
        var twice = false;
        for (var j = first + 1; j < cls.Count; j++)
        {
            var c = cls[j];
            if (c.Kind != K.Total || c.Name.Any(char.IsDigit) || c.Amount == cls[at].Amount) continue;
            var between = cls.Skip(at + 1).Take(j - at - 1).ToList();
            var explained = cls[at].Amount + between.Where(x => x.Kind == K.Price && !IsPayment(x)).Sum(x => ToLine(x, known).Amount) + between.Where(x => x.Kind == K.Rounding).Sum(x => x.Amount);
            if (explained == c.Amount) at = j; else twice = true;
        }
        return (at, twice);
    }

    private static decimal? Rate(string s) => Numbers.TryAmount(s.Contains(',') || s.Contains('.') ? s : s + ",00", out var v) ? v : null;

    private static Cls Classify(TextLine line, bool allowDot, ref bool repaired)
    {
        var text = Regex.Replace(line.Text, @"\s+", " ").Trim();
        var c = new Cls(line.No - 1, K.Name, text) { Name = text };
        if (!text.Any(char.IsLetterOrDigit)) return new Cls(c.Index, K.Blank, text);   // a rule of dashes
        if (QuantityLine().Match(text) is { Success: true } q && Numbers.TryQuantity(q.Groups["q"].Value + (q.Groups["u"].Success ? " " + q.Groups["u"].Value : ""), out var qty, out var unit)
            && Amounts.ParseSmall(q.Groups["p"].Value, 4) is { } unitPrice)
        {
            var k = new Cls(c.Index, K.Qty, text) { Q = qty, Unit = unit, UnitPrice = unitPrice };
            if (q.Groups["amt"].Success && Numbers.TryAmount(q.Groups["amt"].Value, out var qa)) { k.QtyAmount = qa; k.Tax = q.Groups["tax"].Success ? q.Groups["tax"].Value[0] : null; }
            return k;
        }
        var noEur = WithoutCurrency(text);
        if (PriceTail().Match(noEur) is { Success: true } m)
        {
            var token = m.Groups["amt"].Value;
            var fixedToken = token.Replace(" ", "").Replace('O', '0').Replace('o', '0').Replace('l', '1').Replace('I', '1').Replace('S', '5').Replace('B', '8');
            var decimalMark = fixedToken.TrimEnd('-')[^3];
            if ((decimalMark == ',' || allowDot) && Numbers.TryAmount(fixedToken, out var amount))
            {
                if (fixedToken != token) repaired = true;
                var name = m.Groups["name"].Value.Trim();
                var kind = TotalWord().IsMatch(name) ? K.Total : SubtotalWord().IsMatch(name) ? K.Subtotal : RoundingWord().IsMatch(name) ? K.Rounding : K.Price;
                return new Cls(c.Index, kind, text) { Name = name, Amount = amount, Tax = m.Groups["tax"].Success ? m.Groups["tax"].Value[0] : null };
            }
        }
        return c;
    }

    /// <summary>
    /// Quantity lines belong to a price line. With a printed amount they can stand alone (<c>0,734 kg x 2,49  1,83</c>, with a name line before them) or be a line of their own; without one, the price line they multiply to is the one before or the one after
    /// (the first that fits: quantity times unit price is its amount; the shop's profile says which one is tried first).
    /// </summary>
    private static void JoinQuantities(List<Cls> block, bool? quantityFirst)
    {
        for (var i = 0; i < block.Count; i++)
        {
            var q = block[i];
            if (q.Kind != K.Qty) continue;
            if (q.QtyAmount is { } qa)
            {
                if (i > 0 && block[i - 1] is { Kind: K.Name, Used: false } n && Math.Round(q.Q * q.UnitPrice, 2, MidpointRounding.AwayFromZero) == qa)
                {
                    n.Used = true; q.Used = true;
                    block[i] = new Cls(q.Index, K.Price, q.Text) { Name = n.Text, Amount = qa, Tax = q.Tax, Q = q.Q, Unit = q.Unit, UnitPrice = q.UnitPrice, Sources = [n.Index, q.Index], Raw = n.Raw, QtyBefore = false };
                }
                continue;
            }
            var amount = Math.Round(q.Q * q.UnitPrice, 2, MidpointRounding.AwayFromZero);
            var prev = i > 0 && block[i - 1] is { Kind: K.Price, UnitPrice: 0 } p && p.Amount == amount ? p : null;
            var next = i + 1 < block.Count && block[i + 1] is { Kind: K.Price, UnitPrice: 0 } n2 && n2.Amount == amount ? n2 : null;
            // the shop's profile says which neighbour is tried first: true is the price line after the quantity line
            var target = quantityFirst == true ? next ?? prev : prev ?? next;
            if (target is null) continue;
            target.Q = q.Q; target.Unit = q.Unit; target.UnitPrice = q.UnitPrice;
            target.Used = true; q.Used = true;
            target.QtyBefore = q.Index < target.Index;
            target.Sources.Add(q.Index);
        }
    }

    private static ParsedLine ToLine(Cls c, Known? known)
    {
        var profile = known?.Profile;
        var first = FrameWord(c.Name);
        bool Learnt(string[]? words) => first is not null && words is not null && words.Contains(first);
        var deposit = DepositWord().IsMatch(c.Name) || Learnt(profile?.DepositWords);
        var kind = ReturnWord().IsMatch(c.Name) || Learnt(profile?.ReturnWords) || deposit && c.Amount < 0 ? "deposit_return"
            : deposit ? "deposit" : c.Amount < 0 || DiscountWord().IsMatch(c.Name) || Learnt(profile?.DiscountWords) ? "discount" : "item";
        var name = c.Name;
        Guid? item = null;
        if (known is not null && known.Lines.TryGetValue(FixKey(c.Raw), out var fix)) (name, kind, item) = (fix.Name, fix.Kind, fix.ItemId);
        var amount = kind is "discount" or "deposit_return" ? -Math.Abs(c.Amount) : c.Amount;
        return new ParsedLine(kind, name, c.UnitPrice != 0 ? c.Q : null, c.Unit, c.UnitPrice != 0 ? c.UnitPrice : null, amount, c.Tax, c.Sources.Select(x => x + 1).Order().ToArray()) { Raw = c.Raw, ItemId = item };
    }

    /// <summary>The kind the parser gives a printed line by itself, without anything learned.</summary>
    public static string KindOf(string rawLine)
    {
        var repaired = false;
        var c = Classify(new TextLine(1, rawLine, 1f), true, ref repaired);
        return ToLine(c.Kind == K.Price ? c : new Cls(0, K.Price, c.Text) { Name = c.Text }, null).Kind;
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Word();

    /// <summary>A sign matches when whole words of one line, put together, are the sign ("Muster-Markt GmbH" has "mustermarkt"; "Grimaldi" has no "aldi").</summary>
    private static bool LineHasSign(string line, string valueNorm)
    {
        var words = Word().Matches(line).Select(m => Norm(m.Value)).ToList();
        for (var i = 0; i < words.Count; i++)
        {
            var acc = "";
            for (var j = i; j < words.Count && acc.Length < valueNorm.Length; j++)
            {
                acc += words[j];
                if (acc == valueNorm) return true;
            }
        }
        return false;
    }

    private static (string? Name, Guid? Id) FindShop(List<Cls> header, IReadOnlyList<ShopSign> signs)
    {
        var head = header.Take(10).ToList();
        var name = head.FirstOrDefault(h => h.Text.Any(char.IsLetter))?.Text;
        foreach (var s in signs.Where(s => s.Kind == "name" && s.ValueNorm.Length > 0))
            if (head.Any(h => LineHasSign(h.Text, s.ValueNorm))) return (name, s.ShopId);
        foreach (var h in head)
            if (VatId().Match(h.Text) is { Success: true } v)
            {
                var id = Norm(v.Value);
                if (signs.FirstOrDefault(s => s.Kind == "vat" && s.ValueNorm == id) is { } hit) return (name, hit.ShopId);
            }
        return (name, null);
    }

    /// <summary>
    /// The day of the receipt: the date on or next to a line with a time (the till prints both together); else the last date after the total; else the first date of the header.
    /// A date inside the item block ("gültig ab", "MHD") is never the day.
    /// </summary>
    private static DateOnly? FindDay(IReadOnlyList<TextLine> lines, int firstPrice, int totalAt, out TimeOnly? time, out string? no)
    {
        time = null; no = null;
        var dates = new List<(int At, DateOnly Day)>();
        var times = new List<(int At, TimeOnly Time)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var text = lines[i].Text;
            foreach (Match d in DayText().Matches(text))
            {
                var y = int.Parse(d.Groups["y"].Value, CultureInfo.InvariantCulture);
                if (d.Groups["y"].Value.Length == 2) y += 2000;
                if (y >= 1 && int.TryParse(d.Groups["m"].Value, out var mo) && int.TryParse(d.Groups["d"].Value, out var dd) && mo is >= 1 and <= 12 && dd >= 1 && dd <= DateTime.DaysInMonth(y, mo)) dates.Add((i, new DateOnly(y, mo, dd)));
            }
            if (TimeText().Match(text) is { Success: true } t) times.Add((i, new TimeOnly(int.Parse(t.Groups["h"].Value, CultureInfo.InvariantCulture), int.Parse(t.Groups["n"].Value, CultureInfo.InvariantCulture))));
            if (no is null && ReceiptNoText().Match(text) is { Success: true } n) no = n.Groups["n"].Value;
        }
        DateOnly? day = null;
        var near = dates.SelectMany(d => times.Select(t => (Date: d, Time: t, Dist: Math.Abs(d.At - t.At)))).Where(x => x.Dist <= 1).OrderBy(x => x.Dist).ThenByDescending(x => x.Date.At).ToList();
        if (near.Count > 0) { day = near[0].Date.Day; time = near[0].Time.Time; }
        else if (totalAt >= 0 && dates.Any(d => d.At > totalAt)) day = dates.Last(d => d.At > totalAt).Day;
        else if (dates.Any(d => d.At < (firstPrice >= 0 ? firstPrice : lines.Count))) day = dates.First(d => d.At < (firstPrice >= 0 ? firstPrice : lines.Count)).Day;
        if (time is null && times.Count > 0) { var later = totalAt >= 0 ? times.FindIndex(t => t.At > totalAt) : -1; time = times[later >= 0 ? later : 0].Time; }
        return day;
    }
}
