using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Ocr;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Files;
using Base.Web.Settings;

namespace Receipts;

/// <summary>
/// The app's own part: its definition (id, name, roles with their permissions, migrations) and the four calls of the base. Everything else (the data sources,
/// the accounts, the door, the guard, the headers, the texts and files) is the base's.
/// </summary>
public static class ReceiptsHost
{
    public const string AppIdValue = "receipts";

    public static MigrationSet Migrations => MigrationSet.FromAssembly(typeof(ReceiptsHost).Assembly, "receipts");

    /// <summary>The app's definition. The roles and their permissions are the one table of SEC-03; the role "admin" holds every permission and names none.</summary>
    public static BaseAppOptions Options => new(AppIdValue, "Belege", typeof(ReceiptsHost).Assembly)
    {
        Migrations = [Migrations],
        Description = new Localized("Your receipts in one place: read, checked, and sorted by day.", "Deine Belege an einem Ort: gelesen, geprüft und nach Tagen sortiert."),
        Icon = "inbox",
        AccentHue = 299,       // equal to --accent-hue in Assets/app.css (COLOR-01)
        // the file part (decision 407): the photos and files of a receipt come in slice 1b; the bytes and the delete path (R9) are the base's
        Files = new FilesOptions(),
        // the page pictures of an original (table receipt_pages) are answered by the app's own guarded door: own and shared receipts only
        RawDoors = [new RawDoor("GET", "/r/{id}/page/{source}/{page}", DoorProof.Session)],
        // the person switches it on under Settings, AI tools ("The AI may use my tools"); until then every tool is refused (ARCHITECTURE 6a)
        AiToolsOffByDefault = true,
        // the reading of a receipt is a job of base's durable queue (decision 739): kind receipt.read, queued in the write that finishes a capture
        UsesJobs = true,
        // the menu: the receipts, and the settings at the foot (and in the person menu)
        Places =
        [
            new("/", "nav.receipts", "inbox", "receipts.read"),
            new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true),
        ],
        Roles =
        [
            // only the administrator holds receipts.learned.reset (the profile of a chain is shared by all persons)
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied"), ["receipts.read", "receipts.write"]),
            new("viewer", new Localized("Viewer", "Leser"), ["receipts.read"]),
        ],
    };

    /// <summary>
    /// Makes the app. The connection string comes from the setting BASE_DB. <paramref name="configure"/> lets a test change the host (for example the test server); <paramref name="options"/> lets it
    /// change the app's definition (a place of the menu that only some roles may open).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Func<BaseAppOptions, BaseAppOptions>? options = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        var definition = options is null ? Options : options(Options);
        builder.AddBase(definition);
        // the originals of a receipt: base's file part stores them; these two make them sources of the receipt and let a person who may see the receipt read them (FILE-03, DATA-03)
        builder.Services.AddSingleton<Base.Web.Files.IFileObserver, global::Receipts.Receipts.ReceiptFiles>();
        builder.Services.AddSingleton<Base.Web.Files.IFileAccess, global::Receipts.Receipts.ReceiptFileAccess>();
        // the reading: base's OCR (OCR-01) and the handler of the job kind receipt.read (ARCHITECTURE section 3)
        builder.Services.AddBaseOcr();
        builder.Services.AddSingleton<Base.Web.IJobHandler, global::Receipts.Reading.ReadReceiptHandler>();
        // the bin of receipts is emptied by the app itself: files and signs go with a receipt (decision 28)
        builder.Services.AddSingleton<global::Receipts.Workers.PurgeReceiptsWorker>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<global::Receipts.Workers.PurgeReceiptsWorker>());
        // the notice after a delete names the shop (decision 571)
        builder.Services.AddScoped<IHintNames, global::Receipts.Receipts.ReceiptHintNames>();
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        // a receipt that is being read tells its page when the reading is done (the person's own topic)
        app.MapLiveStream("/api/live/receipts", "receipts.read", caller => ReceiptTopic(caller.UserId));
        app.MapGet("/r/{id:guid}/page/{source:guid}/{page:int}", (HttpContext ctx, Guid id, Guid source, int page) => FileAnswer.GuardedAsync(ctx, "receipts.read", async (scope, caller) =>
        {
            var found = await scope.Run(ctx.RequestServices.GetRequiredService<global::Receipts.Receipts.ReadPagePicture>(), new global::Receipts.Receipts.PageAt(id, source, page), ctx.RequestAborted);
            return found.Ok ? FileAnswer.Bytes(found.Value, "image/webp") : found.Error!;
        }));
        return app;
    }

    /// <summary>The topic of a person's receipts on the live stream.</summary>
    internal static string ReceiptTopic(Guid person) => "receipts:" + person.ToString("N");

    /// <summary>Brings the schema up to date, writes the setup code to the log while there is no account, then starts.</summary>
    public static async Task StartAsync(WebApplication app)
    {
        await app.StartBaseAsync();
        await app.StartAsync();
    }
}

public static class ReceiptsProgram
{
    public static async Task Main(string[] args)
    {
        var app = ReceiptsHost.Build(args);
        await ReceiptsHost.StartAsync(app);
        await app.WaitForShutdownAsync();
    }
}
