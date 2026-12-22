using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Learnings;

/// <summary>Deletes one token fix of the person. Another person's row is "not found", like a missing one.</summary>
[NoTool("the AI forgets through forget_learned")]
public sealed class DeleteTokenFix : Service<TokenFixKey, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<TokenFixKey> c)
    {
        if (await LearningStore.ForgetTokenFixAsync(c.Tx, c.UserId, c.In.ShopId, c.In.Wrong, c.In.Right, c.Ct) is null) return Error.NotFound();
        return new None();
    }
}
