using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web;
using Base.Web.Pages;
using Base.Web.Settings;

namespace Receipts.Settings;

/// <summary>
/// The settings of the app: the base's own cards (the areas of the settings, the person's own switch for the AI). The app has no setting of its own yet. Any signed-in person may change their own settings, whatever the role.
/// </summary>
[Page("/settings", Permissions.Session)]
public sealed class SettingsPage(ReadAiState readAi) : Page
{
    private AiState _ai = new(false, false, 0, 0);
    private Caller _caller = null!;

    public override async ValueTask Load(PageContext c)
    {
        _caller = c.Caller!;
        var ai = await c.Run(readAi, default);
        if (!ai.Ok) { c.Fail(ai.Error!); return; }
        _ai = ai.Value;
    }

    public override void Define(PageBody page)
    {
        page.Title("settings.title").Layout("narrow stack");
        // a phone has no side menu: the areas (the look, the account, the AI, the installation) are a list first (decision 422); the look of the app is the area "Appearance", so it is not repeated here
        page.Add(new SettingsAreas());
        page.Add(new AiCard(Form, _ai, "/settings"));
    }
}
