using Base.Core;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// One receipt the person may see (their own or shared with them), with its lines, its sums and reasons, whether they may write and the version a save must name. Head and lines are ONE trip. Another person's receipt is "not found" (DATA-03): the read
/// goes through <c>visible_receipts</c> for the caller, and the lines are read with the owner's id found by the same function.
/// </summary>
[NoTool("the AI reads a receipt through read_receipt, its own only")]
public sealed class ReadReceipt : Service<Guid, ReceiptView>
{
    public override ServiceInfo Info => new(Op.Read, "receipts.read");

    protected override async ValueTask<Result<ReceiptView>> Run(Call<Guid> c) => await ReceiptQuery.ReadAsync(c.Sql, c.In, c.UserId, c.Ct) is { } view ? view : Error.NotFound();
}
