using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;


namespace Receipts.Receipts;

/// <summary>
/// Beleg A: one receipt as one editor. Wide: the original on the left (a place for the picture until slice 1b), the head, the lines and the sums on the right; a phone shows them as two tabs, "Bon" and "Positionen" (it opens on "Positionen";
/// the tab is the address <c>?tab=</c>, so it works without script). Head and lines are ONE form (PAGE-01): a save writes both, a line is removed by its tick, and blank lines are skipped. With script a spare line appears at a click and a ticked line is struck
/// through. "Bestätigen" and "Differenz akzeptieren" save what is typed first and then take their own step. The sums box shows the saved receipt. A person who may only read sees the receipt without a form. Another person's receipt is 404.
/// </summary>
// P5: a receipt may have up to 300 lines (ReceiptInput.MaxLines) and every line is a row of five fields, so the editor with its spare lines writes up to about 1 MB; budget-seed.sql seeds one receipt with 300 lines (b2) so the test measures it.
[Budget(Kb = 1200)]
[Page("/r/{id:guid}", "receipts.read", MaxBody = 512 * 1024)]
public sealed class ReceiptPage(ReadReceipt read, SaveReceipt save, AcceptDifference accept, ConfirmReceipt confirm, UndoShownAiChange undo) : Page
{
    private const string FormId = "receipt-form";
    private const int Spares = 3;

    private ReceiptView _v = null!;
    private string _tab = "pos";
    private bool _mayWrite;                // the permission AND the receipt's own right (owner, or a share with can_write): P2, P7
    private bool _staleSave;               // the save itself was refused as changed in the meantime: the form keeps the version the typed values are based on (P1)
    private string _postedVersion = "";

    public override async ValueTask Load(PageContext c)
    {
        var result = await c.Run(read, c.RouteGuid("id") ?? Guid.Empty);
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _v = result.Value;
        _tab = c.Query("tab") == "bon" ? "bon" : "pos";
        _mayWrite = _v.CanWrite && c.Allows("receipts.write");
    }

    // ---- the post: save, then (when asked) accept the difference or confirm ----

    private static string Field(FormData form, string name) => form.Get(name);

    private static List<LineInput> ReadLines(FormData form)
    {
        var lines = new List<LineInput>();
        for (var i = 0; i < ReceiptInput.MaxLines + 50; i++)
        {
            var p = "l" + i.ToString(CultureInfo.InvariantCulture) + "_";
            if (form.GetAll(p + "kind").Count == 0) break;
            var name = form.Get(p + "name").Trim();
            var unit = form.Get(p + "unit").Trim();
            var amount = form.Get(p + "amount").Trim();
            if (form.Get("x" + i.ToString(CultureInfo.InvariantCulture)) == "1") continue;                  // the person took this line out
            if (name.Length == 0 && unit.Length == 0 && amount.Length == 0) continue;                       // a spare line nobody filled
            lines.Add(new LineInput(i, form.Get(p + "kind"), name, form.Get(p + "qty"), unit, amount));
        }
        return lines;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        _ = int.TryParse(Field(form, "version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version);
        _postedVersion = version.ToString(CultureInfo.InvariantCulture);
        // taking back the AI's change is not a save: what is typed in the form is not written first
        if (Field(form, "act") == "ai_undo")
        {
            _ = Guid.TryParse(Field(form, "change"), out var change);
            var undone = await c.Run(undo, new ShownAiChange(id, change, version));
            if (!undone.Ok) return Answer(undone.Error!);
            return PageResult.Redirect(undone.Value ? "/" : "/r/" + id.ToString("D"), "hint.ai_undone");
        }
        // a browser posts the whole form: the head and the lines are saved first, and the step (accept, confirm) works on what was saved. A post of the version alone takes the step on the receipt as it is.
        if (form.GetAll("shop").Count > 0)
        {
            var saved = await c.Run(save, new SaveReceiptInput(id, version, Field(form, "shop"), Field(form, "day"), Field(form, "time"), Field(form, "kind"), Field(form, "payment"), Field(form, "currency"), Field(form, "total"), ReadLines(form)));
            if (!saved.Ok) { _staleSave = saved.Error!.Kind == ErrorKind.Conflict && saved.Error.Fields is not { Count: > 0 }; return Answer(saved.Error!); }
            version = saved.Value;
        }
        switch (Field(form, "act"))
        {
            case "accept":
                var accepted = await c.Run(accept, new ReceiptAt(id, version));
                return accepted.Ok ? PageResult.Redirect("/r/" + id.ToString("D"), "hint.difference_accepted") : Answer(accepted.Error!);
            case "confirm":
                var confirmed = await c.Run(confirm, new ReceiptAt(id, version));
                return confirmed.Ok ? PageResult.Redirect("/r/" + id.ToString("D"), "hint.confirmed") : Answer(confirmed.Error!);
            default:
                return PageResult.Redirect("/r/" + id.ToString("D"), "hint.saved");
        }
    }

    /// <summary>A wrong field shows the form again with it named (FORM-02); an error of the whole receipt ("changed in the meantime", "the sums differ") shows the page again with the notice at the top and what was typed kept, never a bare error page.</summary>
    private static PageResult Answer(Error e) => e.Kind == ErrorKind.Conflict && e.Fields is not { Count: > 0 } ? PageResult.Again(e) : PageResult.From(e);   // "not found" stays a 404, never the page again

    // ---- the page ----

    private sealed class SubLine(ReceiptView v) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.P); h.Class("page-sub"u8);
            // one separator between the parts, with and without a time (P13)
            if (v.Day is { } day) { h.ShortDate(day); h.Text(" · "); }
            if (v.Time is { } time) { h.Text(time.ToString("HH:mm", CultureInfo.InvariantCulture)); h.Text(" · "); }
            Badge.Write(ref h, ReceiptWords.State(v.State), ReceiptWords.BadgeKind(v.State));
            h.Close(Tag.P);
        }
    }

    private sealed class MoneyText(decimal value, string currency) : IComponent
    {
        public void Write(ref Html h) => Money.Write(ref h, value, currency);
    }

    private bool HasContent(int i) =>
        Form.Value("l" + i + "_name").Length > 0 || Form.Value("l" + i + "_amount").Length > 0 || Form.Value("l" + i + "_unit").Length > 0;

    private int PostedRows()
    {
        if (!Form.Entered) return 0;
        var n = 0;
        while (n < ReceiptInput.MaxLines + 50 && Form.Value("l" + n + "_kind", "\0") != "\0") n++;
        return n;
    }

    private static Choice[] LineKinds() =>
    [
        new("item", "receipt.line_item"), new("discount", "receipt.line_discount"), new("deposit", "receipt.line_deposit"), new("deposit_return", "receipt.line_deposit_return"),
    ];

    private IComponent LineRow(int i, ReceiptLineRow? line, bool hidden)
    {
        var p = "l" + i.ToString(CultureInfo.InvariantCulture) + "_";
        var row = new El(Tag.Div,
            new FormControl(p + "name", "receipt.line_name", Form, maxLength: ReceiptInput.MaxName, start: line?.Name ?? ""),
            new El(Tag.Div,
                new FormSelect(p + "kind", "receipt.line_kind", Form, LineKinds(), line?.Kind ?? "item"),
                new FormControl(p + "qty", "receipt.line_qty", Form, maxLength: 12, start: line is null ? "1" : ReceiptWords.Small(line.Quantity)).Hint("receipt.line_qty_hint"),
                new FormControl(p + "unit", "receipt.line_unit", Form, maxLength: 14, start: ReceiptWords.Small(line?.UnitPrice)),
                new FormControl(p + "amount", "receipt.line_amount", Form, maxLength: 16, start: line is null ? "" : ReceiptWords.Amount(line.Amount))).Class("rline-grid"),
            new FormCheck("x" + i.ToString(CultureInfo.InvariantCulture), "receipt.line_remove", Form)).Class("rline");
        if (hidden) { row.Class("spare"); row.Flag(Attr.Hidden); }
        return row;
    }

    private IComponent EditForm()
    {
        var v = _v;
        var head = new Card("receipt.head",
            new FormControl("shop", "receipt.shop", Form, maxLength: 200, start: v.Shop).Hints("off"),
            new FieldPair(
                new FormControl("day", "receipt.day", Form, ControlKind.Date, start: v.Day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""),
                new FormControl("time", "receipt.time", Form, ControlKind.Time, start: v.Time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "")),
            new FieldPair(
                new FormSelect("payment", "receipt.payment", Form, [new("", "receipt.payment_none"), new("card", "receipt.payment_card"), new("cash", "receipt.payment_cash"), new("other", "receipt.payment_other")], v.Payment),
                new FormSelect("kind", "receipt.kind", Form, [new("receipt", "receipt.kind_receipt"), new("invoice", "receipt.kind_invoice"), new("order", "receipt.kind_order")], v.Kind)),
            new FieldPair(
                new FormControl("total", "receipt.total", Form, maxLength: 16, start: ReceiptWords.Amount(v.Total)).Hint("receipt.total_hint"),
                new FormControl("currency", "receipt.currency", Form, maxLength: 3, start: v.Currency)));

        // the lines: the saved ones, then one spare line in view and two that script shows (without script the next save brings the next spare)
        var rows = new List<IComponent>();
        var spareCap = Math.Min(Spares, ReceiptInput.MaxLines - v.Lines.Count);
        var total = Math.Max(v.Lines.Count + Math.Max(spareCap, 0), PostedRows());
        for (var i = 0; i < total; i++)
        {
            var line = i < v.Lines.Count ? v.Lines[i] : null;
            var hidden = line is null && i > v.Lines.Count && !HasContent(i);
            rows.Add(LineRow(i, line, hidden));
        }
        var lineCard = new Card("receipt.lines",
            new El(Tag.Div, rows.ToArray()).Class("rlines"),
            new AddLineButton());

        return new Form("/r/" + v.Id.ToString("D"), new HiddenField("version", _staleSave ? _postedVersion : v.Version.ToString(CultureInfo.InvariantCulture)),
            // the first button of the form is what Enter sends: a save, never the step of the sums box
            new El(Tag.Div, new Button("common.save") { Name = "act", Value = "save" }).Flag(Attr.Hidden),
            new HiddenField("change", v.AiChange?.Id.ToString("D") ?? ""), head, lineCard) { Id = FormId };
    }

    private IComponent ReadOnly()
    {
        var v = _v;
        var facts = new Facts(("receipt.shop", new Text(v.Shop)), ("receipt.total", v.Total is { } t ? new MoneyText(t, v.Currency) : new Text("–")));
        var lines = v.Lines.Select(l => new ValueLine(new Text(l.Name), new MoneyText(l.Amount, v.Currency))).ToArray();
        return new El(Tag.Div, new Card("receipt.head", facts), new Card("receipt.lines", new ValuesBox(lines))).Class("stack");
    }

    private IComponent Sums()
    {
        var v = _v;
        var parts = new List<IComponent>();
        // the reasons the reading stored (the checks of "Sure") come after the ones the sums give; the sums' own words stand for a difference
        var stored = (v.Waiting ?? []).Where(r => !v.Sums.Reasons.Contains(r) && (r != Reading.Check.SumMismatch || !v.Sums.Reasons.Contains(Reason.SumDiffers)) && (Reading.Check.All.Contains(r) || Reading.ReadFail.All.Contains(r))).ToList();
        if (v.Sums.Reasons.Count + stored.Count > 0)
        {
            var notes = v.Sums.Reasons.Concat(stored).Select(r => (IComponent)new El(Tag.P, new T("reason." + r))).ToList();
            if (v.DuplicateOf is { } other && stored.Contains(Reading.Check.MaybeDuplicate)) notes.Add(new LinkButton("/r/" + other.ToString("D"), "reason.duplicate_of", ButtonKind.Outline));
            parts.Add(new Notice("warn", [.. notes]));
        }
        else if (v.State == ReceiptStates.Confirmed) parts.Add(new Notice("ok", new T(v.ConfirmedBy == "ai" ? "receipt.is_confirmed_ai" : "receipt.is_confirmed")));
        else parts.Add(new Notice("ok", new T(_mayWrite ? "receipt.ready" : "receipt.adds_up")));
        if (v.AiChange is { } change)
        {
            parts.Add(new Notice("", new El(Tag.P, new AiSentence("receipt.ai_" + (change.Kind == "lines" ? "lines_changed" : change.Kind), change.At))));
            if (_mayWrite) parts.Add(new El(Tag.Div, new Button("receipt.ai_undo", ButtonKind.Outline) { FormId = FormId, Name = "act", Value = "ai_undo" }));
        }
        else if (!v.Shared && v.Lines.Count(l => l.Origin == "ai") is var byAi and > 0) parts.Add(new El(Tag.P, new AiLineCount(byAi)).Class("muted"));
        var lines = new List<ValueLine>
        {
            new(new T("receipt.sum_total"), v.Total is { } t ? new MoneyText(t, v.Currency) : new Text("–")),
            new(new T("receipt.sum_lines"), new MoneyText(v.Sums.LineTotal, v.Currency)),
        };
        if (v.Sums.Difference is { } d) lines.Add(new ValueLine(new T("receipt.sum_difference"), new El(Tag.B, new MoneyText(d, v.Currency))));
        parts.Add(new ValuesBox([.. lines]));
        if (v.Sums.Reasons.Contains(Reason.SumDiffers))
        {
            if (v.DifferenceAccepted) parts.Add(new Notice("ok", new T("receipt.difference_accepted")));
            else if (_mayWrite) parts.Add(new El(Tag.Div, new Button("receipt.accept", ButtonKind.Outline) { FormId = FormId, Name = "act", Value = "accept" }));
        }
        if (_mayWrite) parts.Add(new El(Tag.P, new T("receipt.sums_saved")).Class("muted"));
        return new Card("receipt.sums", [.. parts]);
    }

    /// <summary>A sentence about what the AI did, with the day of it.</summary>
    private sealed class AiSentence(string key, DateTimeOffset at) : IComponent
    {
        public void Write(ref Html h)
        {
            Span<char> day = stackalloc char[Format.BufferSize];
            var n = Format.ShortDate(day, at, h.Context.Now, h.Context.Zone, h.Texts.Format);
            h.T(key, "when", new string(day[..n]));
        }
    }

    private sealed class AiLineCount(int count) : IComponent
    {
        public void Write(ref Html h)
        {
            if (count == 1) h.T("receipt.ai_line");
            else h.T("receipt.ai_lines", ("count", count));
        }
    }

    /// <summary>The originals in order: a picture is drawn from base's download door (<c>/files/id?inline=1</c>, the same rule of who may read), a PDF is a link to it. "Noch kein Bild" only without any source.</summary>
    private IComponent Originals(ReceiptView v)
    {
        if (v.Sources.Count == 0)
            return _mayWrite && !v.Shared && v.State == ReceiptStates.Reading
                ? new EmptyState(Ic.Image, "receipt.no_image", "receipt.no_image_text", $"/capture/{v.Id:D}", "receipt.add_original")
                : new EmptyState(Ic.Image, "receipt.no_image", "receipt.no_image_text");
        var parts = new List<IComponent>(v.Sources.Count);
        foreach (var s in v.Sources)
        {
            var href = $"/files/{s.FileId:D}?inline=1";
            parts.Add(s.MediaType == "application/pdf"
                ? new El(Tag.P, new El(Tag.A, new Text(s.Name)).Set(Attr.Href, href).Set(Attr.Target, "_blank").Set(Attr.Rel, "noopener noreferrer"))
                : new El(Tag.A, new El(Tag.Img).Set(Attr.Src, href).Set(Attr.Alt, s.Name).Set(Attr.Of("loading"), "lazy").Class("original")).Set(Attr.Href, href).Set(Attr.Target, "_blank").Set(Attr.Rel, "noopener noreferrer"));
        }
        return new El(Tag.Div, [.. parts]).Class("originals");
    }

    public override void Define(PageBody page)
    {
        var v = _v;
        if (v.Shop.Length > 0) page.TitleOf(v.Shop); else page.Title("receipt.untitled");
        page.Back("/").Add(new SubLine(v));
        if (_staleSave) page.Add(new El(Tag.P, new LinkButton("/r/" + v.Id.ToString("D"), "receipt.reload", ButtonKind.Outline) { IconName = Ic.Refresh }));
        page.Add(new El(Tag.Div, new Capsule("receipt.view", new NavLink("?tab=bon", "receipt.tab_bon", _tab == "bon"), new NavLink("?tab=pos", "receipt.tab_pos", _tab == "pos"))).Class("receipt-tabs"));

        var bon = new El(Tag.Div, new Card("receipt.bon", Originals(v))).Class("receipt-pane").Class("stack");
        var main = new El(Tag.Div, _mayWrite ? EditForm() : ReadOnly(), Sums()).Class("receipt-pane").Class("stack");
        if (_tab == "bon") main.Class("off"); else bon.Class("off");
        page.Add(new El(Tag.Div, bon, main).Class("receipt-cols"));

        if (!_mayWrite) return;
        // Löschen is the owner's alone (a person the receipt is shared with, even with "darf ändern", cannot delete)
        var bar = new List<IComponent>();
        if (!v.Shared)
        {
            bar.Add(new LinkButton($"/r/{v.Id}/delete", "common.delete", ButtonKind.QuietDanger) { IconName = Ic.Trash, IconOnly = true, Dialog = true });
        }
        bar.Add(new Button("common.save", ButtonKind.Outline) { FormId = FormId, Name = "act", Value = "save", IconName = Ic.Check });
        if (v.State != ReceiptStates.Confirmed) bar.Add(new Button("receipt.confirm", ButtonKind.Primary) { FormId = FormId, Name = "act", Value = "confirm", IconName = Ic.CheckCircle });
        page.Add(new ActionBar(null, null, [.. bar]) { Pill = true });
    }

    /// <summary>The button that shows the next spare line; it is hidden and only script shows it (without script a save brings the next spare line).</summary>
    private sealed class AddLineButton : IComponent
    {
        private static readonly Attr DataAdd = Attr.Data("add-line");

        public void Write(ref Html h)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("wide"u8); h.Set(Attr.Type, "button"); h.Flag(DataAdd); h.Flag(Attr.Hidden);
            Icon.Write(ref h, Ic.Plus);
            h.T("receipt.add_line");
            h.Close(Tag.Button);
        }
    }
}
