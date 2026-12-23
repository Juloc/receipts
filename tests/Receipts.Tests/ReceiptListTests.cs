using System.Net;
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

        var purge = ActivatorUtilities.CreateInstance<PurgeReceiptsWorker>(kit.App.Services);
        Assert.Equal(1, await purge.RunOnceAsync(CancellationToken.None));
        Assert.Equal(0, await Scalar<long>(kit, "select count(*) from receipts where id = $1", old));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1", fresh));
        Assert.Equal(1, await Scalar<long>(kit, "select count(*) from receipts where id = $1", unfinished));
    }
}
