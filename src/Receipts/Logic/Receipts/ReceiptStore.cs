using Base.Core;
using Base.Data;
using Base.Web;
using Receipts.Reading;
using Npgsql;

namespace Receipts.Receipts;

/// <summary>The row of a receipt that a write holds locked: who owns it and what the sums need.</summary>
internal sealed record LockedReceipt(Guid Owner, int Version, string State, decimal? Total, string Currency, decimal? Subtotal, decimal? Rounding, bool HasShop, bool HasDay, decimal? Accepted, byte[]? Fingerprint, bool ReadDue = false);

/// <summary>
/// What more than one service does with a receipt in a write: find it for the caller, lock it, read its lines, weigh it. It takes a transaction and never opens one (SVC-01). Every statement
/// names the owner (DATA-03): the receipt is found through <c>visible_receipts</c> for the caller, and its rows are then read and written with the owner's id, so a row can never hang under another person.
/// </summary>
internal static class ReceiptStore
{
    /// <summary>
    /// An empty capture, as a condition on the receipt <c>r</c>: "Foto" or "Datei" was pressed and nothing came of it (no original, no reading asked for, nothing typed). No list and no count shows it, and the upkeep removes it after a day.
    /// </summary>
    public const string EmptyCaptureSql = """
        (r.state = 'reading' and not r.read_due and r.total is null and not exists (select 1 from receipt_sources es where es.receipt_id = r.id and es.user_id = r.user_id)
          and not exists (select 1 from receipt_lines el where el.receipt_id = r.id and el.user_id = r.user_id))
        """;

    /// <summary>The owner of a receipt the caller may change: their own, or one shared with them with the right to write. Null: no such receipt for them (it may exist for somebody else).</summary>
    public static async ValueTask<Guid?> WritableOwnerAsync(SqlTx tx, Guid receipt, Guid caller, CancellationToken ct)
    {
        var rows = await tx.QueryAsync("""
            select r.user_id from visible_receipts($2) r
            where r.id = $1 and (r.user_id = $2 or exists (select 1 from receipt_shares sh where sh.receipt_id = r.id and sh.person_id = $2 and sh.can_write))
            """, static r => r.GetGuid(0), ct, receipt, caller);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>Finds and locks (<c>for update</c>) a receipt the caller may change. Two writes of one receipt run one after the other.</summary>
    public static async ValueTask<LockedReceipt?> LockAsync(SqlTx tx, Guid receipt, Guid caller, CancellationToken ct)
    {
        if (await WritableOwnerAsync(tx, receipt, caller, ct) is not { } owner) return null;
        var rows = await tx.QueryAsync("""
            select version, state, total, currency, subtotal, rounding, (coalesce(shop_text, '') <> '' or shop_id is not null), day is not null, accepted_difference, fingerprint, read_due
            from receipts where id = $1 and user_id = $2 and deleted_at is null for update
            """,
            r => new LockedReceipt(owner, r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetDecimal(2), r.GetString(3).Trim(), r.IsDBNull(4) ? null : r.GetDecimal(4), r.IsDBNull(5) ? null : r.GetDecimal(5),
                r.GetBoolean(6), r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetDecimal(8), r.IsDBNull(9) ? null : r.GetFieldValue<byte[]>(9), r.GetBoolean(10)), ct, receipt, owner);
        return rows.Count == 1 ? rows[0] : null;
    }

    /// <summary>The money of the lines of a receipt, in order.</summary>
    public static async ValueTask<List<SumLine>> LinesAsync(SqlTx tx, Guid receipt, Guid owner, CancellationToken ct) =>
        await tx.QueryAsync("select kind, quantity, amount from receipt_lines where receipt_id = $1 and user_id = $2 order by position",
            static r => new SumLine(r.GetString(0), r.GetDecimal(1), r.GetDecimal(2)), ct, receipt, owner);

    /// <summary>The sums and the fingerprint of a locked receipt as it stands in the database.</summary>
    public static (SumsResult Sums, byte[] Fingerprint) Weigh(LockedReceipt r, IReadOnlyList<SumLine> lines) =>
        (Sums.Of(lines, r.Total, r.Subtotal, r.Rounding, r.HasShop, r.HasDay), Fingerprint.Of(r.Total, r.Currency, lines));

    /// <summary>True while an accepted difference still counts: it is the difference there is, and the money has not changed since (R4).</summary>
    public static bool Accepted(LockedReceipt r, SumsResult sums, byte[] fingerprint) => Accepted(r.Accepted, r.Fingerprint, sums, fingerprint);

    /// <summary>The same rule for a receipt that is only read: what was stored (<paramref name="accepted"/>, <paramref name="stored"/>) against the sums and the fingerprint as they are now.</summary>
    public static bool Accepted(decimal? accepted, byte[]? stored, SumsResult sums, byte[] fingerprint) =>
        accepted is { } a && sums.Difference is { } d && a == d && stored is { } f && f.AsSpan().SequenceEqual(fingerprint);

    /// <summary>
    /// What a confirm checks, for the person's and the AI's confirm alike, on a locked receipt whose version the caller has compared: not confirmed yet, not being read, no reason but a difference, and a difference only when exactly this one was accepted (R4).
    /// </summary>
    public static async ValueTask<Result<(SumsResult Sums, byte[] Fingerprint)>> ConfirmableAsync(SqlTx tx, Guid id, LockedReceipt row, CancellationToken ct)
    {
        if (row.State == ReceiptStates.Confirmed) return Error.Conflict("receipt.already_confirmed", "The receipt is confirmed already.");
        if (row.State is ReceiptStates.Reading or ReceiptStates.Failed) return Error.Conflict("receipt.not_ready", "The receipt cannot be confirmed yet.");
        var (sums, print) = Weigh(row, await LinesAsync(tx, id, row.Owner, ct));
        if (sums.Reasons.Any(r => r != Reason.SumDiffers)) return Error.Conflict("receipt.not_ready", "The receipt cannot be confirmed yet.");
        if (sums.Reasons.Contains(Reason.SumDiffers) && !Accepted(row, sums, print)) return Error.Conflict("receipt.difference_open", "The difference is not accepted.");
        return (sums, print);
    }

    /// <summary>
    /// Accepts the difference of a locked receipt as it stands: the difference and the fingerprint of the money are stored together (R4). <paramref name="shown"/>, when given, must be that difference (a caller names what it saw). Returns the new version.
    /// </summary>
    public static async ValueTask<Result<int>> AcceptAsync(SqlTx tx, Guid id, LockedReceipt row, decimal? shown, string by, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (row.State != ReceiptStates.ToCheck) return Error.Conflict("receipt.not_to_check", "A difference is accepted only on a receipt that is to be checked.");
        var (sums, print) = Weigh(row, await LinesAsync(tx, id, row.Owner, ct));
        if (!sums.Reasons.Contains(Reason.SumDiffers) || sums.Difference is not { } difference) return Error.Conflict("receipt.no_difference", "There is no difference to accept.");
        if (shown is { } named && named != difference) return Error.Conflict("receipt.difference_changed", "The difference is not the amount named; read the receipt again.");
        var version = row.Version + 1;
        await tx.ExecAsync("update receipts set accepted_difference = $3, fingerprint = $4, version = $5, updated_at = $6, updated_by = $7, updated_user = $8 where id = $1 and user_id = $2", ct, id, row.Owner, difference, print, version, now, by, actor);
        return version;
    }

    /// <summary>
    /// Reads a locked receipt again from its originals: it goes back to "reading" with nothing confirmed or accepted, and the job is queued. Returns the new version. A receipt that is being read, or has no original, is refused.
    /// </summary>
    public static async ValueTask<Result<int>> RereadAsync(SqlTx tx, Jobs jobs, Guid id, LockedReceipt row, string by, Guid actor, DateTimeOffset now, CancellationToken ct)
    {
        if (row.State == ReceiptStates.Reading) return Error.Conflict("receipt.still_being_read", "The receipt is still being read.");
        if ((await tx.QueryAsync("select 1 from receipt_sources where receipt_id = $1 and user_id = $2 limit 1", static r => r.GetInt32(0), ct, id, row.Owner)).Count == 0)
            return Error.Conflict("receipt.no_original", "The receipt has no photo or file to read.");
        var version = row.Version + 1;
        await tx.ExecAsync("""
            update receipts set state = 'reading', read_due = true, version = $3, updated_at = $4, reasons = '{}', accepted_difference = null, fingerprint = null, confirmed_at = null, confirmed_by = null, updated_by = $5, updated_user = $6
            where id = $1 and user_id = $2
            """, ct, id, row.Owner, version, now, by, actor);
        await ReadReceiptHandler.QueueAsync(jobs, tx, id, version, ct);
        return version;
    }

    /// <summary>
    /// The one way a receipt is confirmed, by the person (<c>ConfirmReceipt</c>), by the AI (<c>ai</c>) or by the reading (<c>auto</c>): the receipt is "confirmed" with the fingerprint of the money and the reasons the sums still show, and a person's confirm teaches the reader (<see cref="LearningStore"/>). The caller has locked the row and checked the sums. Returns the new version.
    /// </summary>
    public static async ValueTask<int> ConfirmAsync(SqlTx tx, Guid id, LockedReceipt row, SumsResult sums, byte[] fingerprint, string by, Guid? actor, DateTimeOffset now, CancellationToken ct)
    {
        var version = row.Version + 1;
        await tx.ExecAsync("""
            update receipts set state = 'confirmed', confirmed_by = $7, confirmed_at = $3, fingerprint = $4, reasons = $5, version = $6, updated_at = $3, updated_by = $8, updated_user = $9
            where id = $1 and user_id = $2
            """, ct, id, row.Owner, now, fingerprint, sums.Reasons.ToArray(), version, by, by == "auto" ? "reading" : by, actor);
        if (by == "person") await LearningStore.LearnAsync(tx, id, row.Owner, now, ct);      // "auto" teaches nothing (R11)
        return version;
    }
}
