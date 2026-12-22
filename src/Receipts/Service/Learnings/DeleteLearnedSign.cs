using Base.Core;
using Base.Service;
using Receipts.Receipts;

namespace Receipts.Learnings;

/// <summary>Deletes one learned sign of the person. Another person's row is "not found", like a missing one.</summary>
[NoTool("the AI forgets through forget_learned")]
public sealed class DeleteLearnedSign : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        if (await LearningStore.ForgetSignAsync(c.Tx, c.UserId, c.In, c.Ct) is null) return Error.NotFound();
        return new None();
    }
}
