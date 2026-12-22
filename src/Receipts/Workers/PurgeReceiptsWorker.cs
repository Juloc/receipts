using Base.Data;
using Npgsql;
using Receipts.Receipts;

namespace Receipts.Workers;

/// <summary>
/// Empties the bin of receipts once an hour: what is older than <see cref="Bin.Keep"/> goes for good, with its files and learned signs, through <see cref="ReceiptRemoval.RemoveAsync"/> (base's own row purge would leave the files).
/// One transaction per receipt. <see cref="RunOnceAsync"/> is public so a test runs one round.
/// </summary>
public sealed class PurgeReceiptsWorker(NpgsqlDataSource db, TimeProvider clock, ILogger<PurgeReceiptsWorker> log) : BackgroundService
{
    private const int Batch = 200;

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.QueryAsync("select id, user_id from receipts where deleted_at is not null and deleted_at <= $1 order by deleted_at limit $2",
            static r => (Id: r.GetGuid(0), Owner: r.GetGuid(1)), ct, now - Bin.Keep, Batch);
        var removed = 0;
        foreach (var (id, owner) in due)
        {
            await using var tx = await SqlTx.BeginAsync(db, ct);
            // read again under the lock: a restore may have come first
            var still = await tx.QueryAsync("select 1 from receipts where id = $1 and user_id = $2 and deleted_at is not null and deleted_at <= $3 for update", static r => r.GetInt32(0), ct, id, owner, now - Bin.Keep);
            if (still.Count == 1) { await ReceiptRemoval.RemoveAsync(tx, id, owner, now, ct); removed++; }
            await tx.CommitAsync(ct);
        }
        return removed;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested) { log.LogWarning("The bin of receipts could not be emptied ({Type}); it is tried again in an hour.", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* the server stops */ }
    }
}
