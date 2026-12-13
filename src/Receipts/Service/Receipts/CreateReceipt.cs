using Base.Core;
using Base.Data;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>An empty receipt by hand: no shop, no day, no lines. It waits in "to check" with its reasons, and the person fills it in. Its sort day is today in the person's zone (LIST-01: the key is never null).</summary>
[NoTool("making a receipt by hand is the person's own step; the AI reads receipts, it does not invent them")]
public sealed class CreateReceipt(TimeProvider clock, Zones zones) : Service<None, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<Guid>> Run(Call<None> c)
    {
        var id = Ids.New();
        var now = clock.GetUtcNow();
        await c.Tx.ExecAsync("""
            insert into receipts (id, user_id, state, source, sort_day, reasons, created_at, updated_at)
            values ($1, $2, 'to_check', 'manual', $3, $4, $5, $5)
            """, c.Ct, id, c.UserId, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zones.For(c.Caller)).DateTime), new[] { Reason.NoLines, Reason.NoTotal, Reason.NoShop, Reason.NoDay }, now);
        return id;
    }
}
