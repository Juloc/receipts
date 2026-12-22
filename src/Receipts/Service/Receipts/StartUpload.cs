using Base.Core;
using Base.Data;
using Base.Service;

namespace Receipts.Receipts;

/// <summary>
/// "Foto" and "Datei" of the list: an empty receipt of the caller in state "reading", with no lines, that the capture page fills with originals (base's upload door stores them, <see cref="ReceiptFiles"/> makes them its sources). The input is how it
/// came in: <c>photo</c>, <c>upload</c> or <c>share</c> (the column <c>source</c>). The reading is queued later, by "Lesen" (<see cref="FinishCapture"/>), when the originals are in; until then the person may fill it in by hand.
/// </summary>
[NoTool("making a receipt from a photo or a file is the person's own step")]
public sealed class StartUpload(TimeProvider clock) : Service<string, Guid>
{
    public override ServiceInfo Info => new(Op.Write, "receipts.write");

    protected override Error? Validate(string how) => how is "photo" or "upload" or "share" ? null : Error.Invalid("invalid", "Unknown way in.");

    protected override async ValueTask<Result<Guid>> Run(Call<string> c)
    {
        var id = Ids.New();
        var now = clock.GetUtcNow();
        await c.Tx.ExecAsync("""
            insert into receipts (id, user_id, state, source, sort_day, created_at, updated_at, created_by, updated_by, updated_user)
            values ($1, $2, 'reading', $3, $4, $5, $5, 'person', 'person', $2)
            """, c.Ct, id, c.UserId, c.In, DateOnly.FromDateTime(now.UtcDateTime), now);
        return id;
    }
}
