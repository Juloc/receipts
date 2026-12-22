using Base.Core;
using Base.Service;
using Base.Web;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>Takes a receipt of the person out of the bin, within 30 days, exactly as it was.</summary>
[Tool]
public sealed class RestoreReceipt(TimeProvider clock, Jobs jobs) : Service<Guid, ReceiptChanged>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override async ValueTask<Result<ReceiptChanged>> Run(Call<Guid> c)
    {
        if (!await ReceiptRemoval.FromBinAsync(c.Tx, jobs, c.In, c.UserId, clock.GetUtcNow(), c.Ct)) return Error.NotFound();
        var head = (await c.Tx.QueryAsync("select version, state, reasons from receipts where id = $1 and user_id = $2",
            static r => (Version: r.GetInt32(0), State: r.GetString(1), Reasons: r.GetFieldValue<string[]>(2)), c.Ct, c.In, c.UserId))[0];
        if (c.Recording) c.Changed("update", "receipt", c.In.ToString("D"), null, await AiCommon.ShownAsync(c.Tx, c.In, c.UserId, c.Ct));
        return new ReceiptChanged(c.In, head.Version, head.State, head.Reasons);
    }
}
