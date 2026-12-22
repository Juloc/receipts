using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// Saves the head and ALL lines of a receipt in one write. The form carries the version it was made from: a receipt that changed since is the error <c>receipt.changed</c> and nothing is written. The receipt is found and locked
/// through the caller (their own, or shared with the right to write); every statement then names the owner (DATA-03). A change that alters the fingerprint of the money (R12) takes back what depended on it: an accepted difference, and
/// a confirmation (the receipt is "to check" again); so does a save that leaves a reason other than a difference (no shop, no day, no total, no lines). A line of the form keeps the printed text, source line and item of the stored line of its row; it stays by whom it was written while kind, name, quantity, unit price and amount are all as they were, else it is <c>origin = 'person'</c> (what learning reads). Returns the new version.
/// </summary>
[NoTool("editing a receipt is the person's own step for now (decided with the reading in milestone 2)")]
public sealed class SaveReceipt(TimeProvider clock, Zones zones) : Service<SaveReceiptInput, int>
{
    private sealed record OldLine(string? Raw, short? SourceIndex, Guid? ItemId, string Origin, string Kind, string Name, decimal Quantity, decimal? UnitPrice, decimal Amount);

    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<int>> Run(Call<SaveReceiptInput> c)
    {
        var (clean, check) = ReceiptInput.Clean(c.In);       // once: the wrong fields come back as the error of the save (FORM-02)
        if (clean is null) return check.Error!;
        if (await ReceiptStore.LockAsync(c.Tx, c.In.Id, c.UserId, c.Ct) is not { } row) return Error.NotFound();
        if (row.Version != c.In.Version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime.");

        var money = clean.Lines.Select(l => new SumLine(l.Kind, l.Quantity, l.Amount)).ToList();
        var sums = Sums.Of(money, clean.Total, row.Subtotal, row.Rounding, clean.Shop.Length > 0, clean.Day is not null);
        var print = Fingerprint.Of(clean.Total, clean.Currency, money);
        var moneyChanged = row.Fingerprint is { } old && !old.AsSpan().SequenceEqual(print);
        // a confirmed receipt goes back to "to check" when the money changed, or when the save leaves a reason ConfirmReceipt would refuse (no total, no lines, no shop, no day)
        var state = row.State == ReceiptStates.Confirmed && (moneyChanged || sums.Reasons.Any(r => r != Reason.SumDiffers)) ? ReceiptStates.ToCheck : row.State;
        var now = clock.GetUtcNow();

        // the form's row i is the i-th stored line (the version matched, so these are the lines the form was made from)
        var stored = await c.Tx.QueryAsync("select raw, source_index, item_id, origin, kind, name, quantity, unit_price, amount from receipt_lines where receipt_id = $1 and user_id = $2 order by position",
            static r => new OldLine(r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetInt16(1), r.IsDBNull(2) ? null : r.GetGuid(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetDecimal(6),
                r.IsDBNull(7) ? null : r.GetDecimal(7), r.GetDecimal(8)), c.Ct, c.In.Id, row.Owner);
        var was = clean.Lines.Select(l => l.Index >= 0 && l.Index < stored.Count ? stored[l.Index] : null).ToList();

        await c.Tx.ExecAsync("delete from receipt_lines where receipt_id = $1 and user_id = $2", c.Ct, c.In.Id, row.Owner);
        if (clean.Lines.Count > 0)
            await c.Tx.ExecAsync("""
                insert into receipt_lines (id, receipt_id, user_id, position, kind, name, quantity, unit_price, amount, raw, source_index, item_id, origin)
                select gen_random_uuid(), $1, $2, t.position, t.kind, t.name, t.quantity, t.unit_price, t.amount, t.raw, t.source_index, t.item_id, t.origin
                from unnest($3::smallint[], $4::text[], $5::text[], $6::numeric[], $7::numeric[], $8::numeric[], $9::text[], $10::smallint[], $11::uuid[], $12::text[])
                  as t(position, kind, name, quantity, unit_price, amount, raw, source_index, item_id, origin)
                """, c.Ct, c.In.Id, row.Owner,
                Enumerable.Range(0, clean.Lines.Count).Select(i => (short)i).ToArray(),
                clean.Lines.Select(l => l.Kind).ToArray(), clean.Lines.Select(l => l.Name).ToArray(),
                clean.Lines.Select(l => l.Quantity).ToArray(), clean.Lines.Select(l => l.UnitPrice).ToArray(), clean.Lines.Select(l => l.Amount).ToArray(),
                was.Select(o => o?.Raw).ToArray(), was.Select(o => o?.SourceIndex).ToArray(), was.Select(o => o?.ItemId).ToArray(),
                clean.Lines.Select((l, i) => was[i] is { } o && o.Kind == l.Kind && o.Name == l.Name && o.Quantity == l.Quantity && o.UnitPrice == l.UnitPrice && o.Amount == l.Amount ? o.Origin : "person").ToArray());

        // the shop: a text the person typed replaces the shop the receipt had only when it differs from the name shown (a later slice links shops; a link is not lost by saving the same name)
        var version = row.Version + 1;
        await c.Tx.ExecAsync("""
            update receipts set
                shop_text = case when $3 = coalesce((select name from shops where id = shop_id), shop_text, '') then shop_text else nullif($3, '') end,
                shop_id = case when $3 = coalesce((select name from shops where id = shop_id), shop_text, '') then shop_id else null end,
                shop_origin = case when $3 = coalesce((select name from shops where id = shop_id), shop_text, '') then shop_origin else 'person' end,
                day = $4, time = $5, kind = $6, payment = $7, currency = $8, total = $9,
                sort_day = coalesce($4, (created_at at time zone $15)::date), reasons = $10, version = $11, updated_at = $12, state = $13,
                accepted_difference = case when $14 then null else accepted_difference end,
                fingerprint = case when $14 then null else fingerprint end,
                confirmed_at = case when $13 = 'confirmed' then confirmed_at else null end,
                confirmed_by = case when $13 = 'confirmed' then confirmed_by else null end
            where id = $1 and user_id = $2
            """, c.Ct, c.In.Id, row.Owner, clean.Shop, clean.Day, clean.Time, clean.Kind, clean.Payment, clean.Currency, clean.Total, sums.Reasons.ToArray(), version, now, state, moneyChanged, zones.For(c.Caller).Id);
        // another shop on a receipt that stays confirmed is never confirmed again, so it teaches here (a confirmed receipt without a shop of its own is one whose shop was just changed)
        if (state == ReceiptStates.Confirmed && (await c.Tx.QueryAsync("select 1 from receipts where id = $1 and user_id = $2 and shop_id is null and shop_origin = 'person'", static r => r.GetInt32(0), c.Ct, c.In.Id, row.Owner)).Count > 0)
            await LearningStore.LearnShopAsync(c.Tx, c.In.Id, row.Owner, now, c.Ct);
        return version;
    }
}
