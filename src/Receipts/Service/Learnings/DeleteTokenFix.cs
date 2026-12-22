using Base.Core;
using Base.Service;

namespace Receipts.Learnings;

/// <summary>Deletes one token fix of the person. Another person's row is "not found", like a missing one.</summary>
[NoTool("forgetting what was learned is the person's own step")]
public sealed class DeleteTokenFix : Service<TokenFixKey, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<TokenFixKey> c)
    {
        var gone = await c.Tx.ExecAsync("""delete from token_fixes where user_id = $1 and shop_id = $2 and wrong = $3 and "right" = $4""", c.Ct, c.UserId, c.In.ShopId, c.In.Wrong, c.In.Right);
        if (gone == 0) return Error.NotFound();
        return new None();
    }
}
