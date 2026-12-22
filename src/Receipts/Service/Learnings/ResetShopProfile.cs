using Base.Core;
using Base.Service;

namespace Receipts.Learnings;

/// <summary>Removes the profile of a built-in chain, which is shared by all persons; it grows again from later confirms. Only an administrator holds the permission. A person's own shop is "not found".</summary>
[NoTool("resetting what a chain's profile holds is the administrator's own step")]
public sealed class ResetShopProfile : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.learned.reset") { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var gone = await c.Tx.ExecAsync("delete from shop_profiles p using shops s where p.shop_id = $1 and s.id = p.shop_id and s.user_id is null", c.Ct, c.In);
        if (gone == 0) return Error.NotFound();
        return new None();
    }
}
