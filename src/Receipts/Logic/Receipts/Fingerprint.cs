using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Receipts.Receipts;

/// <summary>
/// The fingerprint of the money of a receipt (R12): SHA-256 over the kind, quantity and amount of every line in position order, then the total and the currency. Never a name and never an item id, so renaming
/// or merging items cannot change it. An accepted difference and a confirmation are valid only while it stays the same.
/// </summary>
public static class Fingerprint
{
    public static byte[] Of(decimal? total, string currency, IReadOnlyList<SumLine> lines)
    {
        var text = new StringBuilder("v1");
        foreach (var l in lines)
            text.Append('|').Append(l.Kind).Append(':').Append(l.Quantity.ToString("0.000", CultureInfo.InvariantCulture)).Append(':').Append(l.Amount.ToString("0.00", CultureInfo.InvariantCulture));
        text.Append("|total:").Append(total is { } t ? t.ToString("0.00", CultureInfo.InvariantCulture) : "-").Append('|').Append(currency);
        return SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
    }
}
