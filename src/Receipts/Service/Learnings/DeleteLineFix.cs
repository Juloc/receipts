using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Learnings;

/// <summary>Deletes one line fix of the person. Another person's row is "not found", like a missing one.</summary>
[NoTool("the AI forgets through forget_learned")]
public sealed class DeleteLineFix : Service<LineFixKey, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<LineFixKey> c)
    {
        if (await LearningStore.ForgetLineFixAsync(c.Tx, c.UserId, c.In.ShopId, c.In.RawNorm, c.Ct) is null) return Error.NotFound();
        return new None();
    }
}
