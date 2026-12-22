using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Base.Data;
using Base.Ocr;
using Base.Ui;
using Base.Web;
using Base.Web.Files;
using Base.Web.Notifications;
using Base.Accounts;
using Microsoft.Extensions.Logging;
using Receipts.Receipts;

namespace Receipts.Reading;

/// <summary>The payload of a reading job: the version of the receipt it was queued for.</summary>
public sealed record ReadPayload(int Version);

/// <summary>
/// The job "receipt.read" on base's durable queue (decision 739; key = the receipt id and the version, payload = <see cref="ReadPayload"/>): every original of the receipt is read in order with base's <see cref="IOcr"/> (60 s cancel per file), the lines are parsed
/// (<see cref="ReceiptParser"/>) and checked (<see cref="SureChecks"/>). The head and the lines are written only while the receipt is still "reading" with the version the job was queued for; if it moved on, only the row of <c>read_runs</c> is kept.
/// A sure receipt is confirmed by <see cref="ReceiptStore.ConfirmAsync"/>, the routine of a manual confirm; any other waits as "to_check" with its reasons. Three tries (base's back-off); a code no retry can mend ends at once; after the last try the receipt is
/// "failed" with the code. A receipt that lands in "to_check" or "failed" is told to its owner once (base's <see cref="Notifier"/>), a confirmed one is not. Nothing of a receipt's content goes to a log (R21): only ids, the rung and codes.
/// </summary>
public sealed class ReadReceiptHandler(DataSources data, FileDisk disk, IOcr ocr, Notifier notifier, QuietHoursReader language, TextCatalog texts, TimeProvider clock, LiveHub live, ILogger<ReadReceiptHandler> log) : IJobHandler
{
    public const string JobKind = "receipt.read";
    public const int FileSeconds = 60, Tries = 3;

    public string Kind => JobKind;

    /// <summary>
    /// Queues the reading of a receipt as it stands with <paramref name="version"/>, in the write that makes it wait. The version is part of the key: base keeps one waiting or running job per key and drops a second one, so with the id alone
    /// a new reading would be lost while the job of an older version still waited, and the receipt would stay "reading" for ever.
    /// </summary>
    internal static ValueTask<bool> QueueAsync(Jobs jobs, SqlTx tx, Guid receipt, int version, CancellationToken ct) =>
        jobs.QueueAsync(tx, JobKind, KeyOf(receipt, version), new ReadPayload(version), ct: ct);

    internal static string KeyOf(Guid receipt, int version) => receipt.ToString("D") + "." + version.ToString(CultureInfo.InvariantCulture);

    /// <summary>One run reads every original of a receipt (at most ten pages each), a minute for each at most.</summary>
    public TimeSpan Lease => TimeSpan.FromMinutes(15);

    public int MaxTries => Tries;

    /// <summary>A transient failure while tries are left: the job throws so that base tries it again. The message is the code only.</summary>
    private sealed class Retry(string code) : Exception(code);

    public async Task RunAsync(JobContext job, CancellationToken ct)
    {
        if (!Guid.TryParse(job.Key.Split('.')[0], out var receipt) || job.PayloadAs<ReadPayload>() is not { } payload) return;
        ReadTarget? target;
        await using (var look = await SqlTx.BeginAsync(data.Write, ct)) target = await ReadStore.LoadAsync(look, receipt, ct);
        if (target is null || target.State != ReceiptStates.Reading || target.Version != payload.Version)
        {
            log.LogInformation("Receipt {Receipt} is not waiting for this reading any more; job {Job} does nothing", receipt, job.Id);
            return;
        }
        var last = job.Tries >= MaxTries;
        try { await ReadAsync(job, receipt, payload.Version, target, last, ct); }
        catch (Retry) { throw; }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested))
        {
            log.LogWarning("Reading receipt {Receipt} went wrong in job {Job} (run {Tries}): {Error}", receipt, job.Id, job.Tries, e.GetType().Name);
            if (last) await FailAsync(receipt, target, payload.Version, ReadFail.Failed, ct);
            throw;
        }
    }

    private async Task ReadAsync(JobContext job, Guid receipt, int version, ReadTarget target, bool last, CancellationToken ct)
    {
        // the pictures the page shows are made first, so they are there when the reading is (a picture that fails never stops the reading)
        try { await PagePictures.EnsureAsync(data.Write, disk, receipt, target.Owner, ct); }
        catch (Exception e) when (!(e is OperationCanceledException && ct.IsCancellationRequested)) { log.LogWarning("The page pictures of receipt {Receipt} could not be made: {Error}", receipt, e.GetType().Name); }
        var watch = Stopwatch.StartNew();
        var results = new List<OcrResult>();
        string? code = target.Sources.Count == 0 ? ReadFail.NoSource : null;
        foreach (var (file, type) in target.Sources)
        {
            if (code is not null) break;
            var path = disk.PathOf(file);
            if (!File.Exists(path)) { code = ReadFail.Unreadable; break; }
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(FileSeconds));
            try
            {
                var read = await ocr.ReadAsync(path, type, limit.Token);
                if (read.Ok) results.Add(read.Value);
                else code = read.Error!.Code is ReadFail.Unreadable or ReadFail.TooLarge or ReadFail.TooManyPages or ReadFail.Timeout ? read.Error.Code : ReadFail.Failed;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { code = ReadFail.Timeout; }
        }
        if (code is not null)
        {
            log.LogInformation("Reading receipt {Receipt} in job {Job} ended with {Code} (run {Tries})", receipt, job.Id, code, job.Tries);
            if (!ReadFail.Final(code) && !last) throw new Retry(code);
            await FailAsync(receipt, target, version, code, ct);
            return;
        }

        var (lines, rung) = ReadMap.Join(results);
        var engine = results.Any(r => r.Engine == "ocr") ? "ocr" : "pdf_text";
        string outcome;
        IReadOnlyList<string> reasons;
        await using (var tx = await SqlTx.BeginAsync(data.Write, ct))
        {
            var learned = await LearningStore.ForParserAsync(tx, target.Owner, ct);
            var parsed = ReceiptParser.Parse(lines, learned);
            var duplicate = await ReadStore.DuplicateAsync(tx, receipt, target.Owner, parsed, ct);
            var context = new CheckContext(rung, learned.Profiles.Any(p => p.ShopId == parsed.ShopId), target.UploadDay, duplicate);
            var checks = SureChecks.Reasons(parsed, context);
            var now = clock.GetUtcNow();
            reasons = checks;
            if (!await ReadStore.WriteReadAsync(tx, receipt, target.Owner, version, rung, parsed, checks, now, ct))
            {
                if (await ReadStore.BinnedAsync(tx, receipt, target.Owner, ct)) return;
                outcome = "stale";
            }
            else
            {
                var row = await ReceiptStore.LockAsync(tx, receipt, target.Owner, ct) ?? throw new InvalidOperationException("The receipt is gone.");
                var (sums, print) = ReceiptStore.Weigh(row, await ReceiptStore.LinesAsync(tx, receipt, target.Owner, ct));
                if (SureChecks.MayAutoConfirm(checks, context) && sums.Reasons.Count == 0)
                {
                    await ReceiptStore.ConfirmAsync(tx, receipt, row, sums, print, "auto", null, now, ct);
                    outcome = ReceiptStates.Confirmed;
                }
                else
                {
                    reasons = [.. checks, .. sums.Reasons.Where(r => !checks.Contains(r))];
                    if (reasons.Count != checks.Count) await ReadStore.SetReasonsAsync(tx, receipt, target.Owner, reasons, ct);
                    outcome = ReceiptStates.ToCheck;
                }
            }
            if (outcome != "stale") await AiUndoStore.ReadingWroteAsync(tx, receipt, target.Owner, version, ct);
            var result = JsonSerializer.Serialize(new { outcome, reasons });
            await ReadStore.WriteRunAsync(tx, receipt, target.Owner, rung, engine, parsed.MinPriceConfidence, (int)watch.ElapsedMilliseconds, ReadMap.LinesJson(lines), result, now, ct);
            await tx.CommitAsync(ct);
        }
        log.LogInformation("Receipt {Receipt} read in job {Job}: {Outcome}, rung {Rung}, {Reasons} reason(s)", receipt, job.Id, outcome, rung, reasons.Count);
        Done(receipt, target.Owner);
        if (outcome == ReceiptStates.ToCheck) await TellAsync(receipt, target.Owner, "receipt.to_check", "notify.check", "warn", ct);
    }

    /// <summary>The receipt is "failed" with the code, if it still waits for this reading; the run is kept either way. The owner is told once.</summary>
    private async Task FailAsync(Guid receipt, ReadTarget target, int version, string code, CancellationToken ct)
    {
        bool written;
        await using (var tx = await SqlTx.BeginAsync(data.Write, ct))
        {
            var now = clock.GetUtcNow();
            written = await ReadStore.WriteFailedAsync(tx, receipt, target.Owner, version, code, now, ct);
            if (!written && await ReadStore.BinnedAsync(tx, receipt, target.Owner, ct)) return;
            if (written) await AiUndoStore.ReadingWroteAsync(tx, receipt, target.Owner, version, ct);
            await ReadStore.WriteRunAsync(tx, receipt, target.Owner, "none", "none", null, 0, null, JsonSerializer.Serialize(new { outcome = written ? ReceiptStates.Failed : "stale", code }), now, ct);
            await tx.CommitAsync(ct);
        }
        if (written) Done(receipt, target.Owner);
        if (written) await TellAsync(receipt, target.Owner, "receipt.failed", "notify.failed", "danger", ct);
    }

    /// <summary>Tells the owner's open page of this receipt that the reading is done (after the commit).</summary>
    private void Done(Guid receipt, Guid owner) => live.Publish(ReceiptsHost.ReceiptTopic(owner), "read", receipt.ToString("D"));

    /// <summary>One notification to the owner (after the commit, never inside the write). A failure to tell is logged and never makes the reading run again. No amount, shop or line goes into it.</summary>
    private async Task TellAsync(Guid receipt, Guid owner, string kind, string textKey, string level, CancellationToken ct)
    {
        try
        {
            string? lang = null;
            try { lang = (await language.ForAsync(owner, ct)).Language; }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("The language of the owner of receipt {Receipt} could not be read: {Error}", receipt, e.GetType().Name); }
            var title = WebUtility.HtmlDecode(Encoding.UTF8.GetString(texts.For(lang).Get(textKey)));
            await notifier.SendAsync(owner, new NotificationDraft(kind, title, "", "/r/" + receipt.ToString("D"), level, "receipt:" + receipt.ToString("N")), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("The owner of receipt {Receipt} could not be told: {Error}", receipt, e.GetType().Name);
        }
    }
}
