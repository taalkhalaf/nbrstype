using NbrsType.BrowserIntegration;
using NbrsType.Views;

namespace NbrsType.Services;

/// <summary>Show-only boundary; never toggles layouts, restores focus, or sends input.</summary>
internal sealed class BrowserKeyboardService(InputLanguageService language, TextInputService keys, Func<PanelWindow> panel,
    Func<InputTarget?>? capture = null)
{
    private InputTarget? Capture() => capture is null ? language.ActiveExternalTarget() : capture();
    internal BrowserReply Open(BrowserRequest request, BrowserPeer peer)
    {
        var target = Capture();
        if (target is not { Focus: not 0 } || target.Process != peer.BrowserProcessId)
            return BrowserReply.Fail("NoEligibleTarget", request.Id);
        var window = panel();
        var visible = window.IsVisible;
        keys.BindBrowserTarget(target);
        window.ShowKeyboardForBrowser();
        if (!window.IsVisible || !TextInputService.SameDestination(target, Capture(), true))
        {
            window.HideKeyboard();
            return BrowserReply.Fail("NoEligibleTarget", request.Id);
        }
        return BrowserReply.Opened(request.Id, visible);
    }
}
