using Base.Core;
using Base.Service;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>
/// Belege A: the receipts by day. A search, the month stepper and the state chips make the address (so a reload shows the same); the receipts of the person (their own and the shared ones) stand in cards by day, each day with its sum, newest
/// day first. One service call, one trip (the day sums come with the rows). A row opens the receipt; a waiting one says why in its second line. "Von Hand" starts an empty one, "Papierkorb" leads to the bin.
/// </summary>
[Page("/", "receipts.read")]
public sealed class ReceiptsPage(ReadReceipts read, Zones zones, TimeProvider clock) : Page
{
    private static readonly PeriodKind[] MonthOnly = [PeriodKind.Month];

    private ReceiptList _list = new(new Page<ReceiptListRow>([], null));
    private Period _month;
    private DateOnly _today;
    private string _state = "all", _query = "";
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("receipts.write");
        _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zones.For(c.Caller)).DateTime);
        _month = Period.FromQuery(c.Query("kind"), c.Query("day"), _today, PeriodKind.Month, kinds: MonthOnly);
        if (_month.From.Year is < 1990 or > 2100) _month = Period.Of(PeriodKind.Month, _today);
        _state = c.Query("s") is { } s && ReceiptStates.Filters.Contains(s) ? s : "all";
        _query = (c.Query("q") ?? "").Trim();
        if (_query.Length > 100) _query = _query[..100];
        var result = await c.Run(read, new ReceiptsQuery(_month.From.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), _state, _query.Length == 0 ? null : _query, c.Query("after")));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    /// <summary>The address of this list with its month, state and search kept; <paramref name="after"/> is a cursor.</summary>
    private string Address(string? state, string? after)
    {
        var parts = new List<string>(5) { "kind=month", "day=" + _month.From.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) };
        if (state is not null && state != "all") parts.Add("s=" + state);
        if (_query.Length > 0) parts.Add("q=" + Uri.EscapeDataString(_query));
        if (after is not null) parts.Add("after=" + after);
        return "/?" + string.Join('&', parts);
    }

    public override void Define(PageBody page)
    {
        page.Title("receipts.title");
        List<(string, string)> keep = [("kind", "month"), ("day", _month.From.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))];
        if (_state != "all") keep.Add(("s", _state));
        var stepKeep = new List<(string, string)>();
        if (_state != "all") stepKeep.Add(("s", _state));
        if (_query.Length > 0) stepKeep.Add(("q", _query));
        page.Add(new El(Tag.Div,
            new Toolbar("receipts.search", "/") { SearchValue = _query, SearchPlaceholderKey = "receipts.search_hint", Keep = keep },
            new PeriodStepper("/", _month) { Kinds = MonthOnly, Keep = stepKeep, LabelKey = "receipts.month" }).Class("cluster"));
        page.Add(new Chips("receipts.filter",
            new Chip(Address("all", null), "receipts.filter_all", On: _state == "all"),
            new Chip(Address(ReceiptStates.ToCheck, null), "receipts.filter_to_check", On: _state == ReceiptStates.ToCheck),
            new Chip(Address(ReceiptStates.Reading, null), "receipts.filter_reading", On: _state == ReceiptStates.Reading),
            new Chip(Address(ReceiptStates.Failed, null), "receipts.filter_failed", On: _state == ReceiptStates.Failed)));

        var filtered = _state != "all" || _query.Length > 0;
        IComponent empty = filtered
            ? new EmptyState(Ic.Search, "receipts.none_title", "receipts.none_text", "/", "receipts.reset", Ic.X)
            : Empty();
        page.Add(new DayList<ReceiptListRow>(_list.Rows.Items, static r => r.SortDay, "receipts.list", static (ref Html h, ReceiptListRow r) => { if (r.Shop.Length > 0) h.Text(r.Shop); else h.T("receipts.no_shop"); })
        {
            Today = _today,
            Link = static (ref Html h, ReceiptListRow r) => h.SetUrl(Attr.Href, "/r/", r.Id),
            Lead = static (ref Html h, ReceiptListRow r) => new Avatar { IconName = ReceiptWords.RowIcon(r.State), Cat = (r.Shop.Length == 0 ? 9 : r.Shop[0] % 9), Square = false }.Write(ref h),
            Sub = static (ref Html h, ReceiptListRow r) =>
            {
                // a receipt that waits says why, in words, in place of the number of its lines
                var lines = r.Reason is null && r.LineCount > 0;
                if (lines) { h.T(ReceiptWords.Lines(r.LineCount), ("n", r.LineCount)); h.Text(r.Shared ? " · " : " "); }
                if (r.Shared) { h.T("receipts.shared"); h.Text(" "); }
                Badge.Write(ref h, ReceiptWords.State(r.State), ReceiptWords.BadgeKind(r.State));
                if (r.Reason is { } reason) { h.Text(" "); h.TryT("reason." + reason); }
            },
            Amount = static (ref Html h, ReceiptListRow r) => { if (r.Total is { } t) Money.Write(ref h, t, r.Currency); else h.Text("–"); },
            DayValue = static (ref Html h, IReadOnlyList<ReceiptListRow> rows, int from, int count) => { if (rows[from].DaySum is { } sum) Money.Write(ref h, sum, rows[from].Currency); },
            Earlier = _list.Rows.Next is { } next ? new DayMore(Address(_state, next)) : null,
            Empty = empty,
        });
        // "Foto" is the primary step (P23), then "Datei"; "Von Hand" and "Papierkorb" stand behind the three dots. The frame takes the first primary Button or LinkButton of a bar as the page's main action (an icon beside the title on a phone), so the first two are Buttons
        // that send small forms of their own (a PostButton is no Button for the frame and would stand behind the three dots); they post to /new/upload (an empty receipt that is being read, then its capture page).
        if (_canWrite)
        {
            page.Add(new Form("/new/upload", []) { Id = PhotoForm, Layout = "" });
            page.Add(new Form("/new/upload", []) { Id = FileForm, Layout = "" });
            page.Add(new ActionBar(null, null,
                new Button("receipts.photo", ButtonKind.Primary) { FormId = PhotoForm, Name = "m", Value = "photo", IconName = Ic.Image },
                new Button("receipts.file", ButtonKind.Outline) { FormId = FileForm, Name = "m", Value = "file", IconName = "upload" },
                new LinkButton("/r/new", "receipts.by_hand", ButtonKind.Outline) { IconName = Ic.Plus, InMenu = true },
                new LinkButton("/bin", "bin.title", ButtonKind.Outline) { IconName = Ic.Trash, InMenu = true }));
        }
    }

    private const string PhotoForm = "new-photo", FileForm = "new-file";

    /// <summary>Nothing yet: the first step is "Foto" (primary) and "Von Hand" (PAGES.md), in the empty state itself, so a phone does not need the three dots; a person who may only read has none.</summary>
    private IComponent Empty()
    {
        if (!_canWrite) return new EmptyState(Ic.Inbox, "receipts.empty", "receipts.empty_read_only");
        return new El(Tag.Div,
            new EmptyState(Ic.Inbox, "receipts.empty", "receipts.empty_text"),
            new El(Tag.Div,
                new PostButton("/new/upload", "receipts.photo") { Kind = ButtonKind.Primary, Mini = false, IconName = Ic.Image, Fields = [("m", "photo")] },
                new LinkButton("/r/new", "receipts.by_hand", ButtonKind.Outline) { IconName = Ic.Plus }).Class("cluster"));
    }
}
