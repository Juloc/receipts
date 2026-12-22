using Base.Ui;

namespace Receipts.Receipts;

/// <summary>"löschen" of the strip: the original goes off the receipt and its file to the bin. Only the owner; it takes no get.</summary>
[Page("/capture/{id:guid}/remove", "receipts.write", PostOnly = true, MaxBody = 4096)]
public sealed class CaptureRemovePage(RemoveSource remove) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        if (!Guid.TryParse(form.Get("s"), out var source)) return PageResult.From(Base.Core.Error.NotFound());
        var result = await c.Run(remove, new SourceAt(id, source));
        return result.Ok ? PageResult.Redirect("/capture/" + id.ToString("D")) : PageResult.From(result.Error!);
    }
}

/// <summary>"nach vorn" of the strip: the original swaps with the one before it. Only the owner; it takes no get.</summary>
[Page("/capture/{id:guid}/up", "receipts.write", PostOnly = true, MaxBody = 4096)]
public sealed class CaptureUpPage(MoveSourceUp up) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        if (!Guid.TryParse(form.Get("s"), out var source)) return PageResult.From(Base.Core.Error.NotFound());
        var result = await c.Run(up, new SourceAt(id, source));
        return result.Ok ? PageResult.Redirect("/capture/" + id.ToString("D")) : PageResult.From(result.Error!);
    }
}

/// <summary>
/// "Fertig": the originals are judged by their bytes (<see cref="FinishCapture"/>). Some left: the receipt's page (a refused one is named in the notice); none left: back to the capture page with the reason. The receipt stays "reading" while the
/// job "receipt.read" works on it (<see cref="FinishCapture"/> queues it).
/// </summary>
[Page("/capture/{id:guid}/done", "receipts.write", PostOnly = true, MaxBody = 4096)]
public sealed class CaptureDonePage(FinishCapture finish) : Page
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override void Define(PageBody page) { }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = c.RouteGuid("id") ?? Guid.Empty;
        var result = await c.Run(finish, id);
        if (!result.Ok) return PageResult.From(result.Error!);
        var done = result.Value;
        if (done.Kept > 0) return PageResult.Redirect("/r/" + id.ToString("D"), done.Refused ?? "hint.captured");
        return PageResult.Redirect("/capture/" + id.ToString("D"), done.Refused ?? "receipts.no_source");
    }
}
