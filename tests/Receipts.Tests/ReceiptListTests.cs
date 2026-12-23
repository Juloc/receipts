using System.Net;
using System.Text.RegularExpressions;
using Receipts.Workers;
using Microsoft.Extensions.DependencyInjection;

namespace Receipts.Tests;

/// <summary>The list: empty captures, the search through all months, the counts on the chips. (A part of the class of the page tests, which holds the helpers.)</summary>
public partial class ReceiptPagesTests
{
    private const string December = "/?kind=month&day=2026-12-01";

    private static async Task<Guid> Insert(AppKit kit, Person who, string shop, string day, string state = "to_check", bool readDue = false, int ageHours = 0)
    {
        var id = Guid.NewGuid();
        await Exec(kit, "insert into receipts (id, user_id, state, source, shop_text, sort_day, read_due, created_at, updated_at) values ($1, $2, $3, 'photo', nullif($4, ''), $5::date, $6, now() - $7 * interval '1 hour', now())",
            id, who.Id, state, shop, day, readDue, ageHours);
        return id;
    }

    [Fact]
    public async Task An_empty_capture_is_in_no_list_and_only_an_old_one_without_an_original_is_removed()
    {
        var (kit, a, _) = await StartAsync();
        await using var cleanup = kit;
        var fresh = await Insert(kit, a, "", "2026-12-05", "reading");
        var old = await Insert(kit, a, "", "2026-12-05", "reading", ageHours: 25);
        var (unfinished, _) = await ReceiptWithOriginal(kit, a, PdfBytes);
        await Exec(kit, "update receipts set sort_day = '2026-12-05', read_due = false, state = 'reading', created_at = now() - interval '3 days' where id = $1", unfinished);

        var list = await Html(kit, a, December);
        Assert.DoesNotContain(fresh.ToString(), list);
        Assert.DoesNotContain(old.ToString(), list);
        Assert.Contains($"href=\"/capture/{unfinished}\"", list);
        Assert.Contains("Noch nicht fertig", list);
        Assert.DoesNotContain(unfinished.ToString(), await Html(kit, a, December + "&s=reading"));
        Assert.Equal([1, 0, 0, 0], ChipCounts(list));

        var purge = ActivatorUtilities.CreateInstance<PurgeReceiptsWorker>(kit.App.Services);
        Assert.Equal(1, await purge.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from receipts where id = $1", old));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1", fresh));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1", unfinished));
    }

    [GeneratedRegex("<span class=\"chip-count\">(\\d+)</span>")]
    private static partial Regex ChipCount();

    private static int[] ChipCounts(string html) => ChipCount().Matches(html).Select(m => int.Parse(m.Groups[1].Value)).ToArray();

    [Fact]
    public async Task A_search_finds_a_receipt_of_another_month_only_own_and_shared_ones_and_the_chips_count_the_list()
    {
        var (kit, a, b) = await StartAsync();
        await using var cleanup = kit;
        var old = await Insert(kit, a, "Testladen Alt", "2026-03-04");
        var now = await Insert(kit, a, "Testladen Neu", "2026-12-04", "failed");
        await Insert(kit, a, "Anderswo", "2026-12-04", "reading", readDue: true);
        var shared = await Insert(kit, b, "Testladen Geteilt", "2025-11-02", "confirmed");
        var foreign = await Insert(kit, b, "Testladen Fremd", "2026-12-04");
        await Exec(kit, "insert into receipt_shares (receipt_id, person_id, can_write) values ($1, $2, false)", shared, a.Id);

        var month = await Html(kit, a, December);
        Assert.DoesNotContain(old.ToString(), month);
        Assert.Equal([2, 0, 1, 1], ChipCounts(month));

        var found = await Html(kit, a, December + "&q=testladen");
        foreach (var id in new[] { old, now, shared }) Assert.Contains(id.ToString(), found);
        Assert.DoesNotContain(foreign.ToString(), found);
        Assert.DoesNotContain("Anderswo", found);
        Assert.Equal([3, 1, 0, 1], ChipCounts(found));

        // a filter keeps the numbers of all of them
        Assert.Equal([3, 1, 0, 1], ChipCounts(await Html(kit, a, December + "&q=testladen&s=failed")));
    }
}
