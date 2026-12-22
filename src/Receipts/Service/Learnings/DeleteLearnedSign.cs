using Base.Core;
using Base.Service;

namespace Receipts.Learnings;

/// <summary>Deletes one learned sign of the person. Another person's row is "not found", like a missing one.</summary>
[NoTool("forgetting what was learned is the person's own step")]
public sealed class DeleteLearnedSign : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var gone = await c.Tx.ExecAsync("delete from shop_signs where id = $1 and user_id = $2", c.Ct, c.In, c.UserId);
        if (gone == 0) return Error.NotFound();
        return new None();
    }
}
