using NbrsType.BrowserIntegration;
using NbrsType.Views;

namespace NbrsType.Services;

/// <summary>Show-only boundary; never toggles layouts, restores focus, or sends input.</summary>
internal sealed class BrowserKeyboardService(InputLanguageService language, TextInputService keys, Func<PanelWindow> panel,
    Func<InputTarget?>? capture = null, BrowserSessionHub? sessions = null)
{
    private InputTarget? Capture() => capture is null ? language.ActiveExternalTarget() : capture();
    internal BrowserReply Open(BrowserRequest request, BrowserPeer peer)
    {
        if (sessions?.BlocksNativeInput == true) return BrowserReply.Fail("Busy", request.Id);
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

    internal bool OpenSession(BrowserTypingSession session, BrowserPeer peer)
    {
        var target = Capture();
        if (sessions is null || target is not { Focus: not 0 } || target.Process != peer.BrowserProcessId) return false;
        if (!sessions.TryActivate(session, () => TextInputService.SameDestination(target, Capture(), true))) return false;
        var window = panel();
        window.ShowKeyboardForBrowser();
        if (window.IsVisible && TextInputService.SameDestination(target, Capture(), true)) return true;
        session.End("NoEligibleTarget", false);
        return false;
    }
}
