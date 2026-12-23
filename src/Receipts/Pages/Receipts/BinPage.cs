using Base.Core;
using Base.Service;
using Base.Ui;

namespace Receipts.Receipts;

/// <summary>
/// The bin: the person's own deleted receipts, the newest deletion first, each with its shop, day, who deleted it and when, the days left and the total, and "Zurückholen". It scrolls on without an end key (<see cref="BinMorePart"/>). "Papierkorb leeren" (in the bar's menu) asks once. A receipt in the bin has no page
/// of its own, so a row is no link.
/// </summary>
[Page("/bin", "receipts.write")]
public sealed class BinPage(ReadBin read, Zones zones, TimeProvider clock) : Page
{
    private readonly BinRows _rows = new(read, zones, clock);

    public override ValueTask Load(PageContext c) => _rows.ReadAsync(c);

    public override void Define(PageBody page)
    {
        page.Title("bin.title").Back("/");
        if (_rows.Empty) { page.Add(new EmptyState(Ic.Trash, "bin.empty", "bin.empty_text")); return; }
        page.Add(new Card(null, new RowList(_rows.Rows()), _rows.Next()) { Flush = true });       // the next rows go into the list right before the pager
        page.Add(new El(Tag.P, new T("bin.keeps")));
        page.Add(new ActionBar(null, null, new LinkButton("/bin/empty", "bin.empty_now", ButtonKind.QuietDanger) { IconName = Ic.Trash, Dialog = true }) { Pill = true });
    }
}

/// <summary>The next rows of the bin, for its script while it scrolls: the same guard, the same rows.</summary>
[Part("/bin/more", "receipts.write")]
public sealed class BinMorePart(ReadBin read, Zones zones, TimeProvider clock) : Part
{
    private readonly BinRows _rows = new(read, zones, clock);

    public override string? TitleKey => "bin.title";

    public override ValueTask Load(PageContext c) => _rows.ReadAsync(c);

    public override IComponent Define() => new El(Tag.Ul, [.. _rows.Rows(), _rows.Next()]);       // only what is in it is added to the list
}

/// <summary>What the bin and the part with its next rows share: the rows after the cursor of the address, and how one is written.</summary>
internal sealed class BinRows(ReadBin read, Zones zones, TimeProvider clock)
{
    private BinList _list = new(new Page<BinRow>([], null));
    private DateOnly _today;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;

    public bool Empty => _list.Rows.Items.Count == 0;

    public async ValueTask ReadAsync(PageContext c)
    {
        _zone = zones.For(c.Caller);
        _today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), _zone).DateTime);
        var result = await c.Run(read, c.Query("after") ?? "");
        if (result.Ok) _list = result.Value; else c.Fail(result.Error!);
    }

    public IComponent[] Rows() => [.. _list.Rows.Items.Select(Row)];

    public IComponent Next() => _list.Rows.Next is { } next ? new Pager("/bin?after=" + next) { Part = "/bin/more?after=" + next } : new Pager(null);

    /// <summary>The second line: the day, who deleted it and when, and the days left.</summary>
    private sealed class Line(BinRow row, DateOnly today, DateOnly deleted, int left) : IComponent
    {
        public void Write(ref Html h)
        {
            if (row.Day is { } day) { h.ShortDate(day); h.Text(" · "); }
            var who = row.DeletedBy == "person" ? row.Name : row.DeletedBy == "ai" ? System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(h.Texts.Get("who.ai"))) : null;
            if (deleted == today) { if (who is null) h.T("bin.today"); else h.T("bin.today_by", ("who", who)); }
            else
            {
                Span<char> text = stackalloc char[Format.BufferSize];
                var n = Format.ShortDate(text, deleted, today, h.Texts.Format);
                if (who is null) h.T("bin.on", ("date", new string(text[..n]))); else h.T("bin.on_by", ("who", who), ("date", new string(text[..n])));
            }
            h.Text(" · ");
            if (left == 1) h.T("bin.left_one"); else h.T("bin.left_other", ("n", left));
        }
    }

    private IComponent Row(BinRow r)
    {
        var deleted = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(r.DeletedAt, _zone).DateTime);
        var left = Math.Max(1, (int)Math.Ceiling((r.DeletedAt + Base.Data.Bin.Keep - clock.GetUtcNow()).TotalDays));
        IComponent shop = r.Shop.Length > 0 ? new Text(r.Shop) : new T("receipt.untitled");
        IComponent total = r.Total is { } t ? new Amount(t, r.Currency) : new Text("–");
        return new ListRow(new Lead("inbox"), shop, new Line(r, _today, deleted, left), total,
            // a raised key that stands in the row: its icon alone, its words for a screen reader and as its tooltip
            new PostButton($"/r/{r.Id:D}/restore", "bin.restore") { Kind = ButtonKind.Outline, IconName = Ic.Refresh, IconOnly = true, Fields = [("to", "bin")] });
    }

    private sealed class Amount(decimal value, string currency) : IComponent
    {
        public void Write(ref Html h) => Money.Write(ref h, value, currency);
    }
}

/// <summary>"Papierkorb leeren": one short question, then every receipt in the bin goes for good.</summary>
[Page("/bin/empty", "receipts.write", MaxBody = 4096)]
public sealed class EmptyBinPage(EmptyBin empty) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var result = await c.Run(empty, default);
        return result.Ok ? PageResult.Redirect("/bin", "hint.bin_emptied") : PageResult.From(result.Error!);
    }

    public override void Define(PageBody page) =>
        page.Title("bin.title").AddDialog(new Confirm("bin.empty_title", "bin.empty_question", null, null, "bin.empty_confirm", "/bin/empty", "/bin") { IconName = Ic.Trash });
}
