using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Receipts.Receipts;

namespace Receipts.Ai;

/// <summary>What the AI's tools share: the rule of the tool door, the person's own receipt under lock, the words of the reasons and the record of a change.</summary>
internal static class AiCommon
{
    /// <summary>Every AI write that changes something forward needs the tool door: a page or the JSON door can never mark a line as AI.</summary>
    public static Error? ToolOnly<T>(Call<T> c) => c.Recording ? null : Error.Forbidden("tool.only", "Only through the tool door.");

    /// <summary>The caller's OWN live receipt, locked; a shared or foreign one is "not found".</summary>
    public static async ValueTask<LockedReceipt?> OwnAsync(SqlTx tx, Guid receipt, Guid user, CancellationToken ct) =>
        await ReceiptStore.LockAsync(tx, receipt, user, ct) is { } row && row.Owner == user ? row : null;

    /// <summary>The same, when the version the caller saw must still be current.</summary>
    public static async ValueTask<Result<LockedReceipt>> OwnAtAsync(SqlTx tx, Guid receipt, int version, Guid user, CancellationToken ct)
    {
        if (await OwnAsync(tx, receipt, user, ct) is not { } row) return Error.NotFound();
        if (row.Version != version) return Error.Conflict("receipt.changed", "The receipt was changed in the meantime; read it again.");
        return row;
    }

    public static Error? Editable(LockedReceipt row) =>
        row.State is ReceiptStates.ToCheck or ReceiptStates.Confirmed ? null : Error.Conflict("receipt.not_ready", "A receipt that is being read, or that could not be read, cannot be changed.");

    /// <summary>A reason code with its words in English, for a model.</summary>
    public static string Words(TextCatalog texts, string reason) => reason + ": " + WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.For("en").Get("reason." + reason)));

    public static string? Money(decimal? v) => v?.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>What a person needs to see of a receipt on "what my AI did".</summary>
    public static async ValueTask<JsonNode?> ShownAsync(SqlTx tx, Guid receipt, Guid owner, CancellationToken ct) =>
        JsonNode.Parse((await tx.QueryAsync("""
            select jsonb_build_object('shop', coalesce(s.name, r.shop_text), 'day', r.day, 'total', r.total::text, 'state', r.state,
                     'lines', (select jsonb_agg(l.name || ' ' || l.amount::text order by l.position) from receipt_lines l where l.receipt_id = r.id and l.user_id = r.user_id))::text
            from receipts r left join shops s on s.id = r.shop_id where r.id = $1 and r.user_id = $2
            """, static r => r.GetString(0), ct, receipt, owner))[0]);

    /// <summary>Records one AI write: the undo state, and base's "what my AI did".</summary>
    public static async ValueTask<ReceiptChanged> RecordAsync<T>(Call<T> c, Guid id, string kind, string tool, string? snapshot, JsonNode? before, int version, DateTimeOffset now)
    {
        var change = await AiUndoStore.AddAsync(c.Tx, id, c.UserId, kind, tool, snapshot, version, now, c.Ct);
        var head = (await c.Tx.QueryAsync("select state, reasons from receipts where id = $1 and user_id = $2", static r => (State: r.GetString(0), Reasons: r.GetFieldValue<string[]>(1)), c.Ct, id, c.UserId))[0];
        c.Changed(before is null ? "create" : "update", "receipt", id.ToString("D"), before, await ShownAsync(c.Tx, id, c.UserId, c.Ct));
        return new ReceiptChanged(change, id, version, head.State, head.Reasons);
    }

    /// <summary>The AI's lines, checked as the lines of a save are.</summary>
    public static (List<CleanLine> Lines, Validator Check) Lines(IReadOnlyList<AiLineInput> lines)
    {
        var v = new Validator();
        if (lines.Count > ReceiptInput.MaxLines) v.Fail("lines", Validator.OutOfRange);
        var clean = ReceiptInput.CleanLines([.. lines.Take(ReceiptInput.MaxLines).Select((l, i) => new LineInput(i, l.Kind ?? "item", l.Name, l.Quantity ?? "", l.UnitPrice ?? "", l.Amount))], v);
        return (clean, v);
    }
}
