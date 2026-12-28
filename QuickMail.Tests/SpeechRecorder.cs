using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Models;
using QuickMail.Views;

namespace QuickMail.Tests;

/// <summary>One thing QuickMail said of its own. No category when it was said in the message's page, which isn't told one.</summary>
internal sealed record Speech(string Text, AnnouncementCategory? Category)
{
    public override string ToString() => $"{Category?.ToString() ?? "Page"}: {Text}";
}

/// <summary>
/// Records everything QuickMail says of its own (#1555): announcements raised on a window, and the words written to the
/// live region in the message's page, which <see cref="AccessibilityHelper.AnnouncementObserver"/> doesn't see (#1416).
/// It hears what would be spoken after the user's settings, not what a screen reader says.
///
/// <para>
/// The page reports through a DevTools binding, not <c>postMessage</c>, which the windows' own handlers listen to. The
/// binding and the script outlive the page, so messages opened later are heard too.
/// </para>
///
/// <para>The observer is one for the process, so a test that uses this belongs in the WpfTests collection.</para>
/// </summary>
internal sealed class SpeechRecorder : IDisposable
{
    private const string Binding = "qmTestHeard";

    private const string WatchScript =
        "(function(){var watch=function(){var s=window.__qmSpoken;if(!s||s.__qmWatched)return;s.__qmWatched=1;" +
        "new MutationObserver(function(){if(s.textContent)window." + Binding + "(s.textContent);})" +
        ".observe(s,{childList:true,characterData:true,subtree:true});};" +
        // The region is made on DOMContentLoaded too, by a script added before this one.
        "if(document.readyState==='loading')document.addEventListener('DOMContentLoaded',watch);else watch();})();";

    private readonly Dispatcher _dispatcher;
    private readonly Lock _gate = new();
    private readonly List<Speech> _heard = [];

    /// <param name="dispatcher">The thread of the windows to listen to. What other tests' windows say is left out.</param>
    public SpeechRecorder(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        AccessibilityHelper.AnnouncementObserver = (text, category) =>
        {
            if (_dispatcher.CheckAccess()) Add(new Speech(text, category));
        };
    }

    /// <summary>Listens to a message's page as well. Call it on the browser's thread, and wait for it.</summary>
    public async Task WatchPageAsync(CoreWebView2 core)
    {
        core.GetDevToolsProtocolEventReceiver("Runtime.bindingCalled").DevToolsProtocolEventReceived += (_, e) =>
        {
            using var call = JsonDocument.Parse(e.ParameterObjectAsJson);
            if (call.RootElement.GetProperty("name").GetString() == Binding)
                Add(new Speech(call.RootElement.GetProperty("payload").GetString()!, null));
        };
        await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
        await core.CallDevToolsProtocolMethodAsync("Runtime.addBinding", $$"""{"name":"{{Binding}}"}""");
        await core.AddScriptToExecuteOnDocumentCreatedAsync(WatchScript);
        await core.ExecuteScriptAsync(WatchScript);
    }

    /// <summary>What has been said so far, in order.</summary>
    public IReadOnlyList<Speech> Heard
    {
        get { lock (_gate) return [.. _heard]; }
    }

    /// <summary>
    /// What has been said since the last call, once nothing more has been said for a while. Status text waits half a
    /// second before it is announced, and that something was not said can only be given time. Not on the windows' thread.
    /// </summary>
    public IReadOnlyList<Speech> TakeOnceQuiet()
    {
        var quiet = Stopwatch.StartNew();
        for (var count = Heard.Count; quiet.ElapsedMilliseconds < 1000; Thread.Sleep(20))
        {
            if (Heard.Count == count) continue;
            count = Heard.Count;
            quiet.Restart();
        }
        lock (_gate)
        {
            Speech[] taken = [.. _heard];
            _heard.Clear();
            return taken;
        }
    }

    private void Add(Speech speech)
    {
        lock (_gate) _heard.Add(speech);
    }

    public void Dispose() => AccessibilityHelper.AnnouncementObserver = null;
}
