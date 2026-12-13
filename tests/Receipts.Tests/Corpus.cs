using System.Globalization;
using Receipts.Reading;

namespace Receipts.Tests;

/// <summary>One made-up receipt of the corpus: the text lines as printed and what the header comment says it must give.</summary>
internal sealed record CorpusReceipt(string Name, string Text, decimal? Total, int LineCount, string[] Reasons, DateOnly Upload, string Rung, float Confidence, bool Duplicate, string Shop, DateOnly? Day, decimal? Paid, string Items)
{
    public static readonly Guid Markt = Guid.Parse("00000000-0000-0000-0000-000000000001"), Drogerie = Guid.Parse("00000000-0000-0000-0000-000000000002"),
        Baeckerei = Guid.Parse("00000000-0000-0000-0000-000000000003"), Elektro = Guid.Parse("00000000-0000-0000-0000-000000000004");

    /// <summary>The signs of the made-up shops (a name and a VAT id each).</summary>
    public static readonly ShopSign[] Signs =
    [
        new(Markt, "name", "mustermarkt"), new(Markt, "vat", "de000000001"),
        new(Drogerie, "name", "beispieldrogerie"), new(Drogerie, "vat", "de000000002"),
        new(Baeckerei, "name", "baeckereimustermann"), new(Baeckerei, "vat", "de000000003"),
        new(Elektro, "name", "elektroprobe"), new(Elektro, "vat", "de000000004"),
    ];

    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Corpus");

    public static IEnumerable<object[]> All() => Directory.GetFiles(Folder, "*.txt").Order().Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

    public static CorpusReceipt Load(string name)
    {
        var head = new Dictionary<string, string>();
        var body = new List<string>();
        foreach (var line in File.ReadAllLines(Path.Combine(Folder, name + ".txt")))
        {
            if (line.StartsWith('#')) { var at = line.IndexOf(':'); if (at > 0) head[line[1..at].Trim()] = line[(at + 1)..].Trim(); }
            else body.Add(line);
        }
        return new CorpusReceipt(name, string.Join('\n', body),
            head["total"] == "none" ? null : decimal.Parse(head["total"], CultureInfo.InvariantCulture), int.Parse(head["lines"], CultureInfo.InvariantCulture),
            head["reasons"].Length == 0 ? [] : head["reasons"].Split(','), DateOnly.ParseExact(head["upload"], "yyyy-MM-dd", CultureInfo.InvariantCulture), head["rung"],
            head.TryGetValue("conf", out var c) ? float.Parse(c, CultureInfo.InvariantCulture) : 1f, head.ContainsKey("dup"),
            head["shop"], head["day"] == "none" ? null : DateOnly.ParseExact(head["day"], "yyyy-MM-dd", CultureInfo.InvariantCulture),
            head["paid"] == "none" ? null : decimal.Parse(head["paid"], CultureInfo.InvariantCulture), head["items"]);
    }

    /// <summary>The key of the shop in the header: <c>markt</c>, <c>drogerie</c>, <c>baeckerei</c>, <c>elektro</c> or <c>none</c>.</summary>
    public static string ShopKey(Guid? id) => id == Markt ? "markt" : id == Drogerie ? "drogerie" : id == Baeckerei ? "baeckerei" : id == Elektro ? "elektro" : "none";

    /// <summary>Every line as <c>kind:amount</c>, in order, as the header <c>items</c> lists them.</summary>
    public static string ItemsOf(ParsedReceipt p) => string.Join(' ', p.Lines.Select(l => $"{l.Kind}:{l.Amount.ToString(CultureInfo.InvariantCulture)}"));

    public ParsedReceipt Parse() => ReceiptParser.Parse(ReadLines.FromText(Text, Confidence), Signs);

    public CheckContext Context() => new(Rung, false, Upload, Duplicate ? Guid.NewGuid() : null);
}

/// <summary>Lines as a reader would give them: one line of text is one <see cref="ReadLine"/>, with made-up boxes.</summary>
internal static class ReadLines
{
    public static IReadOnlyList<ReadLine> FromText(string text, float confidence = 1f) =>
        text.Split('\n').Where(l => l.Trim().Length > 0).Select((l, i) => new ReadLine(l.Trim(), 0, i * 14f, l.Length * 5f, i * 14f + 10, confidence, 1)).ToList();
}
