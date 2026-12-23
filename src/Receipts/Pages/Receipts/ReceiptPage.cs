using System.Globalization;
using System.Net;
using System.Text;
using Base.Core;
using Base.Service;
using Base.Ui;


namespace Receipts.Receipts;

/// <summary>
/// Beleg A: one receipt as one page. Wide: the original on the left (base's <c>DocView</c> over the page pictures), the head, the lines in base's <c>LineEditor</c> and the sums on the right; a phone shows them as two tabs, "Bon" and
/// "Positionen" (it opens on "Positionen"; the tab is the address <c>?tab=</c>, so it works without script; with script the panes swap in place). Head and lines are ONE form (PAGE-01): a save writes both, a ticked line is removed, blank lines are skipped, and the line editor gives the row
/// of every line, so a moved line keeps what was printed on it. "Bestätigen" and "Differenz akzeptieren" save what is typed first and then take their own step; "Nochmal lesen" and "Löschen" take theirs without saving. Amounts are written with the
/// page language's decimal mark. While a receipt is being read there is no form, no sums and no "Bestätigen", only "Löschen". A person who may only read sees the receipt without a form. Another person's receipt is 404.
/// </summary>
// P5: a receipt may have up to 300 lines (ReceiptInput.MaxLines) and every line is a row of five fields, so the editor writes up to about 1 MB; budget-seed.sql seeds one receipt with 300 lines (b2) so the test measures it.
// Calls and trips: the receipt is one call and one trip; at the first look at originals without page pictures a second call makes them (its own connections, one insert per original).
[Budget(Calls = 2, Trips = 8, Kb = 1200)]
[Page("/r/{id:guid}", "receipts.read", MaxBody = 512 * 1024)]
public sealed class ReceiptPage(ReadReceipt read, EnsurePagePictures pictures, SaveReceipt save, AcceptDifference accept, ConfirmReceipt confirm, UndoShownAiChange undo, RereadOwnReceipt reread, DeleteReceipt delete) : Page
{
    private const string FormId = ReceiptForm.Id;

    private ReceiptView _v = null!;
    private string _tab = "pos";
    private bool _mayWrite;                // the permission AND the receipt's own right (owner, or a share with can_write): P2, P7
    private bool _stale;                   // a step was refused because the receipt changed in the meantime: the page offers to load it anew
    private int? _formVersion;             // after a post: the version what is typed is based on; a form shown again always keeps it, so it can never be saved over a newer receipt (P1)

    public override async ValueTask Load(PageContext c)
    {
        if (await Pictures.Read(c, read, pictures, c.RouteGuid("id") ?? Guid.Empty) is not { } view) return;
        _v = view;
        _tab = c.Query("tab") == "bon" ? "bon" : "pos";
        _mayWrite = _v.CanWrite && c.Allows("receipts.write");
    }

    // ---- the post: a step of its own (delete, read again, take back), or save and then (when asked) accept the difference or confirm ----

    private static string Field(FormData form, string name) => form.Get(name);

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var here = "/r/" + id.ToString("D");
        _ = int.TryParse(Field(form, "version"), NumberStyles.None, CultureInfo.InvariantCulture, out var version);
        _formVersion = version;
        var act = Field(form, "act");
        // these three are steps of their own: what is typed in the form is not written first
        if (act == "ai_undo")
        {
            _ = Guid.TryParse(Field(form, "change"), out var change);
            var undone = await c.Run(undo, new ShownAiChange(id, change, version));
            if (!undone.Ok) return Answer(undone.Error!);
            return PageResult.Redirect(undone.Value ? "/" : here, "hint.ai_undone");
        }
        if (act == "delete")
        {
            var gone = await c.Run(delete, id);
            if (!gone.Ok) return Answer(gone.Error!);
            return PageResult.Redirect("/", "hint.binned", action: new HintAction(here + "/restore", "common.undo", Post: true), item: new HintItem("receipt", id));
        }
        if (act == "reread")
        {
            var again = await c.Run(reread, new ReceiptAt(id, version));
            return again.Ok ? PageResult.Redirect(here) : Answer(again.Error!);
        }
        // a browser posts the whole form: the head and the lines are saved first, and the step (accept, confirm) works on what was saved. A post of the version alone takes the step on the receipt as it is.
        if (form.GetAll("shop").Count > 0)
        {
            var saved = await c.Run(save, ReceiptForm.Read(id, version, form));
            if (!saved.Ok) return Answer(saved.Error!);
            _formVersion = version = saved.Value;
        }
        switch (act)
        {
            case "accept":
                var accepted = await c.Run(accept, new ReceiptAt(id, version));
                return accepted.Ok ? PageResult.Redirect(here, "hint.difference_accepted") : Answer(accepted.Error!);
            case "confirm":
                var confirmed = await c.Run(confirm, new ReceiptAt(id, version));
                return confirmed.Ok ? PageResult.Redirect(here, "hint.confirmed") : Answer(confirmed.Error!);
            default:
                return PageResult.Redirect(here, "hint.saved");
        }
    }

    /// <summary>A wrong field shows the form again with it named (FORM-02); an error of the whole receipt ("changed in the meantime", "the sums differ") shows the page again with the notice at the top and what was typed kept, never a bare error page.</summary>
    private PageResult Answer(Error e)
    {
        _stale = e.Code == "receipt.changed";
        return e.Kind == ErrorKind.Conflict && e.Fields is not { Count: > 0 } ? PageResult.Again(e) : PageResult.From(e);   // "not found" stays a 404, never the page again
    }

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

    private static string Words(TextSet texts, string key) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.Get(key)));

    private IComponent EditForm()
    {
        var v = _v;
        return new Form("/r/" + v.Id.ToString("D"), new HiddenField("version", (_formVersion ?? v.Version).ToString(CultureInfo.InvariantCulture)),
            // the first button of the form is what Enter sends: a save, never a step of its own
            new El(Tag.Div, new Button("common.save") { Name = "act", Value = "save" }).Flag(Attr.Hidden),
            new HiddenField("change", v.AiChange?.Id.ToString("D") ?? ""), ReceiptForm.Fields(Form, v)) { Id = ReceiptForm.Id };
    }

    private sealed class DayText(DateOnly day) : IComponent
    {
        public void Write(ref Html h) => h.ShortDate(day);
    }

    private IComponent ReadOnly()
    {
        var v = _v;
        var head = new Facts(("receipt.shop", new Text(v.Shop)), ("receipt.day", v.Day is { } day ? new DayText(day) : new Text("–")),
            ("receipt.time", new Text(v.Time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "–")), ("receipt.total", v.Total is { } t ? new MoneyText(t, v.Currency) : new Text("–")));
        var more = new Facts(("receipt.payment", new T(v.Payment.Length == 0 ? "receipt.payment_none" : "receipt.payment_" + v.Payment)), ("receipt.kind", new T("receipt.kind_" + v.Kind)),
            ("receipt.currency", new Text(v.Currency)), ("receipt.created", new ReceiptForm.Who(v.Created)), ("receipt.changed_last", new ReceiptForm.Who(v.Changed)));
        var lines = v.Lines.Select(l => new ValueLine(new Text(l.Name), new MoneyText(l.Amount, v.Currency))).ToArray();
        return new El(Tag.Div, new Card("receipt.head", head), new FoldCard("receipt.more", more), new Card("receipt.lines", new ValuesBox(lines))).Class("stack");
    }

    /// <summary>A receipt that is being read says so; the script refreshes the page once when the reading is done. A capture that is not finished leads back to it.</summary>
    private IComponent? ReadingNotice()
    {
        var v = _v;
        if (v.State != ReceiptStates.Reading) return null;
        if (v.ReadDue) return new El(Tag.Div, new Notice("", new T("receipt.reading_now"))).Set(Attr.Data("reading"), v.Id.ToString("D"));
        return _mayWrite && !v.Shared ? new Notice("", new El(Tag.P, new T("receipt.capture_open")), new LinkButton($"/capture/{v.Id:D}", "receipts.photo", ButtonKind.Outline) { IconName = Ic.Image }) : null;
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
        else if (!v.Shared && v.Lines.Count(l => l.Origin == "ai") is var byAi and > 0) parts.Add(new El(Tag.P, new AiLineCount(byAi)));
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
        if (_mayWrite) parts.Add(new El(Tag.P, new T("receipt.sums_saved")));
        return new Card("receipt.sums", new El(Tag.Div, [.. parts]).Class("stack"));       // a card gives its parts no gap of their own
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

    /// <summary>
    /// The originals: the page pictures in base's document view (a tap opens the full view), without any original the empty state with "Foto" as long as it can still be added. Several originals, and ones that cannot be drawn, are also offered as files.
    /// </summary>
    private IComponent Original()
    {
        var v = _v;
        if (v.Sources.Count == 0)
            return new Card("receipt.bon", _mayWrite && !v.Shared && v.State == ReceiptStates.Reading
                ? new EmptyState(Ic.Image, "receipt.no_image", "receipt.no_image_text", $"/capture/{v.Id:D}", "receipt.add_original")
                : new EmptyState(Ic.Image, "receipt.no_image", "receipt.no_image_text"));
        var files = new Card("receipt.files", new RowList(v.Sources.Select(s => (IComponent)new ListRow(new Lead("file"), new Text(s.Name), null) { Href = $"/files/{s.FileId:D}" }).ToArray()));
        if (Pictures.Of(v) is not { Length: > 0 } pages) return files;
        var view = new Localised((_, texts) => new DocView("bon", v.Shop.Length > 0 ? v.Shop : Words(texts, "receipt.untitled"), pages) { FullHref = $"/r/{v.Id:D}/original" });
        // one drawn original is downloaded from the full view; with several, or one that cannot be drawn, the files stand under the view, so each can be opened
        return v.Sources.Count == 1 ? view : new El(Tag.Div, view, files).Class("stack");
    }

    public override void Define(PageBody page)
    {
        var v = _v;
        if (v.Shop.Length > 0) page.TitleOf(v.Shop); else page.Title("receipt.untitled");
        page.FitBarTitle().Back("/").Add(new SubLine(v));
        if (_stale) page.Add(new El(Tag.P, new LinkButton("/r/" + v.Id.ToString("D"), "receipt.reload", ButtonKind.Outline) { IconName = Ic.Refresh }));
        page.Add(new El(Tag.Div, new Capsule("receipt.view", new NavLink("?tab=bon", "receipt.tab_bon", _tab == "bon"), new NavLink("?tab=pos", "receipt.tab_pos", _tab == "pos"))).Class("receipt-tabs"));

        // while it is being read there is nothing to type or to confirm: the notice, the original and what is stored already
        var beingRead = v.State == ReceiptStates.Reading && v.ReadDue;
        var bon = new El(Tag.Div, Original()).Class("receipt-pane").Class("stack").Set(Attr.Data("pane"), "bon");
        var right = new List<IComponent>(3);
        if (ReadingNotice() is { } reading) right.Add(reading);
        right.Add(_mayWrite && !beingRead ? EditForm() : ReadOnly());
        if (!beingRead) right.Add(Sums());
        var main = new El(Tag.Div, [.. right]).Class("receipt-pane").Class("stack").Set(Attr.Data("pane"), "pos");
        if (_tab == "bon") main.Class("off"); else bon.Class("off");
        page.Add(new El(Tag.Div, bon, main).Class("receipt-cols"));

        if (!_mayWrite) return;
        if (beingRead)
        {
            if (v.Shared) return;
            page.Add(new Form("/r/" + v.Id.ToString("D"), new HiddenField("version", v.Version.ToString(CultureInfo.InvariantCulture))) { Id = FormId });
            page.Add(new ActionBar(null, null, new Button("common.delete", ButtonKind.QuietDanger) { FormId = FormId, Name = "act", Value = "delete", IconName = Ic.Trash, InMenu = true }) { Pill = true });
            return;
        }
        var bar = new List<IComponent>();
        if (v.State != ReceiptStates.Confirmed) bar.Add(new Button("receipt.confirm", ButtonKind.Primary) { FormId = FormId, Name = "act", Value = "confirm", IconName = Ic.CheckCircle });
        bar.Add(new Button("common.save", ButtonKind.Outline) { FormId = FormId, Name = "act", Value = "save", IconName = Ic.Check });
        // reading again and deleting are the owner's alone (a person the receipt is shared with, even with "darf ändern", can do neither)
        if (!v.Shared)
        {
            if (v.Sources.Count > 0 && v.State != ReceiptStates.Reading)
                bar.Add(new Button(v.HandChanged ? "receipt.reread_changed" : "receipt.reread", ButtonKind.Outline) { FormId = FormId, Name = "act", Value = "reread", IconName = Ic.Refresh, InMenu = true });
            bar.Add(new Button("common.delete", ButtonKind.QuietDanger) { FormId = FormId, Name = "act", Value = "delete", IconName = Ic.Trash, InMenu = true });
        }
        page.Add(new ActionBar(null, null, [.. bar]) { Pill = true });
    }
}
