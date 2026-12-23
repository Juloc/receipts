using System.Globalization;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>
/// Belege A: the receipts by day. A search, the month stepper and the state chips make the address (so a reload shows the same); the receipts of the person (their own and the shared ones) stand in cards by day, each day with its sum, newest
/// day first. One service call, one trip (the day sums come with the rows, the counts of the chips in the same batch). With a search text all months are looked through and the stepper is not shown. The month scrolls on without an end key: the earlier days come through <see cref="ReceiptsMorePart"/>, without script by a link. A row opens the receipt; a waiting one says why in its second line. "Von Hand" starts an empty one, "Papierkorb" leads to the bin.
/// </summary>
[Page("/", "receipts.read")]
public sealed class ReceiptsPage(ReadReceipts read, Zones zones, TimeProvider clock) : Page
{
    private ReceiptDays _days = null!;
    private bool _canWrite;

    public override async ValueTask Load(PageContext c)
    {
        _canWrite = c.Allows("receipts.write");
        _days = new ReceiptDays(c, zones, clock);
        await _days.ReadAsync(c, read);
    }

    public override void Define(PageBody page)
    {
        page.Title("receipts.title");
        var (month, state, query) = (_days.Month, _days.State, _days.Query);
        List<(string, string)> keep = [("kind", "month"), ("day", month.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))];
        if (state != "all") keep.Add(("s", state));
        var stepKeep = new List<(string, string)>();
        if (state != "all") stepKeep.Add(("s", state));
        // on a phone the search stands in the page; a search looks through all months, so then there is no month to step through
        page.SearchInPage();
        var search = new Toolbar("receipts.search", "/") { SearchValue = query, SearchPlaceholderKey = "receipts.search_hint", Keep = keep };
        page.Add(query.Length > 0 ? new El(Tag.Div, search).Class("cluster")
            : new El(Tag.Div, search, new PeriodStepper("/", month) { Kinds = ReceiptDays.MonthOnly, Keep = stepKeep, LabelKey = "receipts.month" }).Class("cluster"));
        var counts = _days.Counts;
        page.Add(new Chips("receipts.filter",
            new Chip(_days.Address("/", "all"), "receipts.filter_all", On: state == "all", Count: counts.All),
            new Chip(_days.Address("/", ReceiptStates.ToCheck), "receipts.filter_to_check", On: state == ReceiptStates.ToCheck, Count: counts.ToCheck),
            new Chip(_days.Address("/", ReceiptStates.Reading), "receipts.filter_reading", On: state == ReceiptStates.Reading, Count: counts.Reading),
            new Chip(_days.Address("/", ReceiptStates.Failed), "receipts.filter_failed", On: state == ReceiptStates.Failed, Count: counts.Failed)));

        page.Add(_days.List(fragment: false, state != "all" || query.Length > 0
            ? new EmptyState(Ic.Search, "receipts.none_title", "receipts.none_text", "/", "receipts.reset", Ic.X)
            : Empty()));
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

/// <summary>What the list and the part with its earlier days share: the month, the state and the search of the address, the rows, and how a day is written.</summary>
internal sealed class ReceiptDays
{
    public static readonly PeriodKind[] MonthOnly = [PeriodKind.Month];

    private readonly DateOnly _today;
    private ReceiptList _list = new(new Page<ReceiptListRow>([], null), new ReceiptCounts(0, 0, 0, 0));

    public ReceiptCounts Counts => _list.Counts;
    public Period Month { get; }
    public string State { get; }
    public string Query { get; }

    public ReceiptDays(PageContext c, Zones zones, TimeProvider clock)
    {
        _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zones.For(c.Caller)).DateTime);
        var month = Period.FromQuery(c.Query("kind"), c.Query("day"), _today, PeriodKind.Month, kinds: MonthOnly);
        Month = month.From.Year is < 1990 or > 2100 ? Period.Of(PeriodKind.Month, _today) : month;
        State = c.Query("s") is { } s && ReceiptStates.Filters.Contains(s) ? s : "all";
        var query = (c.Query("q") ?? "").Trim();
        Query = query.Length > 100 ? query[..100] : query;
    }

    public async ValueTask ReadAsync(PageContext c, ReadReceipts read)
    {
        var result = await c.Run(read, new ReceiptsQuery(Month.From.ToString("yyyy-MM", CultureInfo.InvariantCulture), State, Query.Length == 0 ? null : Query, c.Query("after")));
        if (result.Ok) _list = result.Value; else c.Fail(result.Error!);
    }

    /// <summary>The address of this list (or of its part) with its month, state and search kept; <paramref name="after"/> is a cursor.</summary>
    public string Address(string path, string? state, string? after = null)
    {
        var parts = new List<string>(5) { "kind=month", "day=" + Month.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        if (state is not null && state != "all") parts.Add("s=" + state);
        if (Query.Length > 0) parts.Add("q=" + Uri.EscapeDataString(Query));
        if (after is not null) parts.Add("after=" + after);
        return path + "?" + string.Join('&', parts);
    }

    public IComponent List(bool fragment, IComponent? empty) =>
        new DayList<ReceiptListRow>(_list.Rows.Items, static r => r.SortDay, "receipts.list", static (ref Html h, ReceiptListRow r) => { if (r.Shop.Length > 0) h.Text(r.Shop); else h.T("receipts.no_shop"); })
        {
            Today = _today,
            // a capture that is not finished is filled further on its own page (a shared one only its owner can finish)
            Link = static (ref Html h, ReceiptListRow r) => h.SetUrl(Attr.Href, r.Unfinished && !r.Shared ? "/capture/" : "/r/", r.Id),
            Lead = static (ref Html h, ReceiptListRow r) => new Avatar { IconName = r.Unfinished ? Ic.Image : ReceiptWords.RowIcon(r.State), Cat = (r.Shop.Length == 0 ? 9 : r.Shop[0] % 9), Square = false }.Write(ref h),
            Sub = static (ref Html h, ReceiptListRow r) =>
            {
                // a receipt that waits says why, in words, in place of the number of its lines
                var lines = r.Reason is null && r.LineCount > 0;
                if (lines) { h.T(ReceiptWords.Lines(r.LineCount), ("n", r.LineCount)); h.Text(r.Shared ? " · " : " "); }
                if (r.Shared) { h.T("receipts.shared"); h.Text(" "); }
                if (r.Unfinished) Badge.Write(ref h, "state.unfinished", "warn"); else Badge.Write(ref h, ReceiptWords.State(r.State), ReceiptWords.BadgeKind(r.State));
                if (r.Reason is { } reason) { h.Text(" "); h.TryT("reason." + reason); }
            },
            Amount = static (ref Html h, ReceiptListRow r) => { if (r.Total is { } t) Money.Write(ref h, t, r.Currency); else h.Text("–"); },
            DayValue = static (ref Html h, IReadOnlyList<ReceiptListRow> rows, int from, int count) => { if (rows[from].DaySum is { } sum) Money.Write(ref h, sum, rows[from].Currency); },
            Earlier = _list.Rows.Next is { } next ? new DayMore(Address("/", State, next), Address("/receipts/more", State, next)) : null,
            Fragment = fragment,
            Empty = empty,
        };
}

/// <summary>The earlier days of the month, for the list's script while it scrolls: the same guard, the same rows.</summary>
[Part("/receipts/more", "receipts.read")]
public sealed class ReceiptsMorePart(ReadReceipts read, Zones zones, TimeProvider clock) : Part
{
    private ReceiptDays _days = null!;

    public override string? TitleKey => "receipts.title";

    public override async ValueTask Load(PageContext c)
    {
        _days = new ReceiptDays(c, zones, clock);
        await _days.ReadAsync(c, read);
    }

    public override IComponent Define() => _days.List(fragment: true, null);
}
