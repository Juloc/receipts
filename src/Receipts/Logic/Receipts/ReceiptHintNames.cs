using Base.Data;
using Base.Service;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>The shop of the receipt a notice is about (the receipt may be in the bin by then), so no word of it travels in the cookie. Only the caller's own receipt; anything else has no name.</summary>
public sealed class ReceiptHintNames(DataSources data) : IHintNames
{
    public async ValueTask<string?> NameOf(string kind, Guid id, Caller caller, CancellationToken ct)
    {
        if (kind != "receipt") return null;
        var names = await data.Write.QueryAsync("""
            select coalesce(s.name, r.shop_text, '') from receipts r left join shops s on s.id = r.shop_id where r.id = $1 and r.user_id = $2
            """, static r => r.GetString(0), ct, id, caller.UserId);
        return names.Count == 1 && names[0].Length > 0 ? names[0] : null;
    }
}
