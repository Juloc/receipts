using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Settings;

namespace Receipts;

/// <summary>
/// The start app's own part of an app on 1.0: its definition (id, name, roles with their permissions, migrations) and the four calls of the base. Everything else (the data sources,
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
        // the file part (decision 407): the photos and files of a receipt come in slice 1b; the bytes and the delete path (R9) are the base's
        Files = new FilesOptions(),
        // the menu: the receipts, and the settings at the foot (and in the person menu)
        Places =
        [
            new("/", "nav.receipts", "inbox", "receipts.read"),
            new("/settings", "settings.title", "sliders", Permissions.Session, Foot: true),
        ],
        Roles =
        [
            new(Roles.Admin, new Localized("Administrator", "Administration")),
            new("member", new Localized("Member", "Mitglied"), ["receipts.read", "receipts.write"]),
            new("viewer", new Localized("Viewer", "Leser"), ["receipts.read"]),
        ],
    };

    /// <summary>The one demo right the start app may grant to a connected app (CONTRACT-03), behind the flag <see cref="ConnectDemoFlag"/>: it shows how an app declares its scopes; nothing in the start app reads what it allows.</summary>
    public static ConnectOptions ConnectDemo => new() { Scopes = [new("demo.read", "connect.scope.demo")] };

    /// <summary>The command-line flag that makes the start app offer connect with <see cref="ConnectDemo"/>. Off by default: without it <c>/connect</c> and <c>/api/connect/…</c> are not there.</summary>
    public const string ConnectDemoFlag = "--connect-demo";

    /// <summary>The flag that gives the start app a desk with three made-up apps (decision 398): the search of the desktop at <c>/desk/search</c>, shown in the catalogue's demo desk. It needs connect, so it turns that on too.</summary>
    public const string DeskDemoFlag = "--desk-demo";

    /// <summary>
    /// Makes the app. The connection string comes from the setting BASE_DB. <paramref name="configure"/> lets a test change the host (for example the test server); <paramref name="options"/> lets it
    /// change the app's definition (a place of the menu that only some roles may open).
    /// </summary>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null, Func<BaseAppOptions, BaseAppOptions>? options = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        configure?.Invoke(builder);
        var definition = options is null ? Options : options(Options);
        if (args.Contains(ConnectDemoFlag) || args.Contains(DeskDemoFlag)) definition = definition with { Connect = ConnectDemo };
        if (args.Contains(DeskDemoFlag))
            definition = definition with { Desk = new Base.Web.Desk.DeskOptions { Apps = _ => [new("todo", "Todo", "/icon.svg", "/", Symbol: "check"), new("calendar", "Calendar", "/icon.svg", "https://calendar.example.com/", "dates", Symbol: "calendar"), new("notes", "Notes", "/icon.svg", "https://notes.example.com/", Symbol: "school")] } };
        builder.AddBase(definition);
        // the originals of a receipt: base's file part stores them; these two make them sources of the receipt and let a person who may see the receipt read them (FILE-03, DATA-03)
        builder.Services.AddSingleton<Base.Web.Files.IFileObserver, global::Receipts.Receipts.ReceiptFiles>();
        builder.Services.AddSingleton<Base.Web.Files.IFileAccess, global::Receipts.Receipts.ReceiptFileAccess>();
        var app = builder.Build();
        app.UseBase();
        app.MapBase();
        return app;
    }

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
        // two helpers for scripts/measure.sh, throwaway data only: a person with a real password hash and known one-time codes, and the code of the moment for a made-up secret
        if (args is ["seed-person", var name, var password, var secret, var recoveryPrefix, var count]) { await ReceiptsTools.SeedPersonAsync(name, password, secret, recoveryPrefix, int.Parse(count)); return; }
        if (args is ["code", var key]) { Console.WriteLine(ReceiptsTools.CodeNow(key)); return; }

        var app = ReceiptsHost.Build(args);
        await ReceiptsHost.StartAsync(app);
        await app.WaitForShutdownAsync();
    }
}

/// <summary>
/// What scripts/measure.sh needs to sign in for real: a person whose password is hashed by the base's own hasher, a made-up authenticator secret, and many one-time recovery
/// codes (a code of the app works once per 30 seconds, so a measurement of twenty sign-ins could not use it). Never a real person: the values come from the script.
/// </summary>
internal static class ReceiptsTools
{
    public static async Task SeedPersonAsync(string name, string password, string secret, string recoveryPrefix, int count)
    {
        var app = ReceiptsHost.Build([]);
        await app.StartBaseAsync();
        var users = app.Services.GetRequiredService<UserStore>();
        var hasher = app.Services.GetRequiredService<PasswordHasher>();
        var codes = Enumerable.Range(1, count).Select(i => RecoveryCodes.Hash($"{recoveryPrefix}-{i:0000}"));
        await users.CreateAsync(name, await hasher.HashAsync(password), secret, confirmed: true, codes, [Roles.Admin], replacePending: false);
    }

    public static string CodeNow(string secret) => Totp.Hotp(Base32.Decode(secret), TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / Totp.StepSeconds);
}
