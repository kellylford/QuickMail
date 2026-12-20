using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// Read-only preview of a compose message rendered as HTML.
/// Opened by pressing F8 in Markdown or HTML compose mode; Escape or Ctrl+W closes it.
/// The WebView2 is focusable so screen readers can browse the rendered content.
/// </summary>
[SuppressMessage("Design", "CA1001", Justification = "_cts is cancelled in OnClosing; WPF never calls Dispose on a Window, so implementing IDisposable would be dead code.")]
public partial class MarkdownPreviewWindow : Window, IParksMessageBodyFocus
{
    private readonly string _html;
    private readonly CommandRegistry _registry = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<MailtoRequest, bool>? _composeTo;

    /// <param name="themeCss">
    /// Optional theme CSS from <see cref="IThemeService.BuildMessageCss"/>. When
    /// present, the preview palette aliases the <c>--qm-*</c> variables (one
    /// variable set app-wide); when null, the legacy light/dark defaults apply
    /// via prefers-color-scheme.
    /// </param>
    /// <param name="composeTo">
    /// Opens a new message with an email link's recipients and subject and returns whether one
    /// opened; null where nothing can, and an email link then reports that it could not be opened.
    /// </param>
    public MarkdownPreviewWindow(string? subject, string htmlFragment, string? themeCss = null,
        Func<MailtoRequest, bool>? composeTo = null)
    {
        _composeTo = composeTo;
        Title = WindowTitle(subject);

        _html = BuildHtml(subject, htmlFragment, themeCss);
        InitializeComponent();
        RegisterCommands();
        Loaded += OnLoaded;
    }

    internal static string WindowTitle(string? subject) => string.IsNullOrWhiteSpace(subject)
        ? Strings.MarkdownPreview_TitleNoSubject
        : StringsHelper.Format(Strings.MarkdownPreview_Title, subject.Trim());

    private void RegisterCommands()
    {
        _registry.Register(new CommandDefinition(
            id: "preview.close", category: Strings.Commands_CategoryView, title: Strings.MarkdownPreview_CmdClose,
            execute: Close,
            defaultKey: Key.W, defaultModifiers: ModifierKeys.Control));

        _registry.Register(new CommandDefinition(
            id: "preview.commandPalette", category: Strings.Commands_CategoryView, title: Strings.CommandPalette_Title,
            execute: OpenCommandPalette));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var dataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "QuickMail", "WebView2Preview");
            var env = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            if (_cts.IsCancellationRequested) return;
            await PreviewBody.EnsureCoreWebView2Async(env);
            if (_cts.IsCancellationRequested) return;

            PreviewBody.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            PreviewBody.CoreWebView2.Settings.AreDevToolsEnabled             = false;
            PreviewBody.CoreWebView2.Settings.IsStatusBarEnabled             = false;

            // Relay F6, Shift+F6, Escape, Ctrl+W back to WPF from inside the WebView. Shift+Tab moves to the
            // previous link, as in a message, and closes the preview only from the first one (#1245).
            await PreviewBody.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "window.addEventListener('keydown',function(e){" +
                "if(e.key==='Escape'){window.chrome.webview.postMessage('escape');e.preventDefault();}" +
                MessageBodyFocus.ShiftTabRelay +
                "else if(e.key==='F6'&&!e.shiftKey){window.chrome.webview.postMessage('f6');e.preventDefault();}" +
                "else if(e.key==='F6'&&e.shiftKey){window.chrome.webview.postMessage('shift-f6');e.preventDefault();}" +
                "else if(e.ctrlKey&&e.key==='w'){window.chrome.webview.postMessage('ctrl-w');e.preventDefault();}" +
                "else if(e.ctrlKey&&e.shiftKey&&e.key==='P'){window.chrome.webview.postMessage('palette');e.preventDefault();}" +
                "});");

            PreviewBody.CoreWebView2.WebMessageReceived += (_, args) =>
            {
                switch (args.TryGetWebMessageAsString())
                {
                    case "escape":
                    case "ctrl-w":   Dispatcher.InvokeAsync(Close,               DispatcherPriority.Input); break;
                    case "shift-tab": Dispatcher.InvokeAsync(Close,              DispatcherPriority.Input); break;
                    case "f6":
                    case "shift-f6": Dispatcher.InvokeAsync(FocusBody,           DispatcherPriority.Input); break;
                    case "palette":  RelayCommandPalette(); break;
                }
            };

            // Cancel link navigation: http/https open in the default browser, email links open
            // QuickMail's own new message (#1225), everything else is refused. See PreviewLinkRouter.
            // about: and data: are the WebView's own document navigations: NavigateToString
            // loads its content via a data:text/html URI in current WebView2 runtimes, so
            // blocking data: here cancels the preview's own content and leaves it blank
            // (issue 301). The content is CSP-locked in BuildHtml, so allowing it is safe.
            PreviewBody.CoreWebView2.NavigationStarting += (_, args) =>
            {
                var link = PreviewLinkRouter.Route(args.Uri);
                if (link.Kind == PreviewLinkKind.Own) return;
                args.Cancel = true;
                OpenLink(link, args.Uri);
            };

            // target="_blank" and Ctrl/Shift/middle-click raise NewWindowRequested instead of
            // NavigationStarting. Unhandled, WebView2 opens its own popup window rather than
            // the default browser. Issue #483.
            PreviewBody.CoreWebView2.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                var link = PreviewLinkRouter.Route(args.Uri);
                // A new window for the preview's own about:/data: content is not a link the user chose.
                if (link.Kind == PreviewLinkKind.Own) return;
                OpenLink(link, args.Uri);
            };

            // Captured so the unsubscribe below still works if the window closes during the wait.
            var core = PreviewBody.CoreWebView2;
            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnLoadedPage(object? s, CoreWebView2NavigationCompletedEventArgs a) => loaded.TrySetResult(true);
            core.NavigationCompleted += OnLoadedPage;
            try
            {
                core.NavigateToString(_html);
                // The first navigation to complete is the preview's own document: no link can be activated
                // before it has loaded. Waits at most OpenLoadWait, and stops when the window closes.
                await Task.WhenAny(loaded.Task, Task.Delay(OpenLoadWait, _cts.Token));
            }
            finally
            {
                try { core.NavigationCompleted -= OnLoadedPage; }
                catch (Exception ex) { LogService.Debug($"MarkdownPreviewWindow: unsubscribe after close: {ex.Message}"); }
            }
            _cts.Token.ThrowIfCancellationRequested();

            await FocusOnOpenAsync();
        }
        catch (OperationCanceledException) { /* window closed during init — normal */ }
        catch (Exception ex)
        {
            LogService.Log("MarkdownPreviewWindow WebView2 init failed", ex);
        }
    }

    /// <summary>
    /// Opens an activated link, or says it could not be opened, so activating a link is never silent.
    /// Deferred to its own dispatcher turn: this runs inside a WebView2 callback, and opening a window
    /// or a message box while that inbound COM call is still on the stack re-enters the STA (the hang
    /// described at MainWindow.OpenComposeWindow).
    /// </summary>
    private void OpenLink(PreviewLink link, string? uri)
    {
        Dispatcher.InvokeAsync(() =>
        {
            // Not once the window has closed, and not under a box an earlier link opened: a modal's
            // message loop runs queued work, so a second link would stack a second box or compose.
            if (!BodyKeyRelay.CanRun(this)) return;
            if (PreviewLinkRouter.Open(link, uri, _composeTo, ExternalUriPolicy.TryOpenExternal)) return;

            LogService.Log($"MarkdownPreviewWindow: link not opened ({link.Kind})");
            // SafeModal parks focus out of the preview's WebView2 for the box (see
            // MoveFocusOutOfMessageBody) and puts it back the way Tab enters the body afterwards.
            SafeModal.MessageBox(this, Strings.MarkdownPreview_CouldNotOpenLink, "QuickMail",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// For <see cref="SafeModal"/>: a modal loop over a focused WebView2 is the freeze of #676, so focus
    /// moves to the window itself (the preview has no other control) for the box.
    /// </summary>
    Action? IParksMessageBodyFocus.MoveFocusOutOfMessageBody()
    {
        var focused = Keyboard.FocusedElement;
        var inBody = PreviewBody.IsKeyboardFocusWithin || focused is null || ReferenceEquals(focused, this);
        if (!inBody) return null;
        Keyboard.Focus(this);
        return FocusPageAtItsFocusedElement;
    }

    /// <summary>
    /// A programmatic focus of the host, which the browser answers by focusing the page's own focused
    /// element: after the box, the link that was activated. Not the
    /// Tab-entry route (<see cref="FocusBody"/>): that moves WebView2 to its first focusable element, the
    /// first link, so the next Tab would revisit links already passed. GotKeyboardFocus's FocusScript
    /// keeps the focused element too.
    /// </summary>
    private void FocusPageAtItsFocusedElement()
    {
        PreviewBody.Focus();
        Keyboard.Focus(PreviewBody);
    }

    /// <summary>How long the open waits for the preview's document to load before focusing it anyway.</summary>
    private static readonly TimeSpan OpenLoadWait = TimeSpan.FromSeconds(3);

    /// <summary>Set while <see cref="FocusOnOpenAsync"/> runs its own focus steps.</summary>
    private bool _focusingOnOpen;

    /// <summary>
    /// Puts focus in the preview when it opens, so reading starts at the top, with the reading pane's
    /// sequence (MessageOpenFocusPolicy.RunAsync and FocusMessageBodyAsync): the host's focus step, the
    /// focus script, the host's step again. As in the reading pane the body is focusable (tabindex 0), so
    /// focus ends on the body rather than on one line, which may limit a screen reader's select-all (#786),
    /// and the first Tab goes to the first link. Without the body's tabindex the last step went to the
    /// first link (measured on CI). The preview used to run only the script, which cannot give
    /// the browser system focus, so focus stayed on the window itself and the first Tab was the page's
    /// first arrival: screen readers announced the page around the link (NVDA "Preview - Web content
    /// region, one link, Preview, one link"; JAWS the page summary and no link). Not if the user has
    /// already left the preview while it loaded.
    /// </summary>
    private async Task FocusOnOpenAsync()
    {
        if (!IsActive || PreviewBody.CoreWebView2 == null) return;
        _focusingOnOpen = true;
        try
        {
            FocusBody();
            await FocusBodyAsync();
            if (!IsActive) return;
            FocusBody();
        }
        finally
        {
            _focusingOnOpen = false;
        }
    }

    private void PreviewBody_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // The open runs the focus script itself, after the host's step.
        if (_focusingOnOpen) return;
        _ = FocusBodyAsync();
    }

    private async Task FocusBodyAsync()
    {
        if (PreviewBody.CoreWebView2 == null) return;
        try
        {
            // Focus goes to the preview's first text so reading starts on open; see MessageBodyFocus.
            await PreviewBody.CoreWebView2.ExecuteScriptAsync(MessageBodyFocus.FocusScript);
        }
        catch { /* navigation may not be complete yet */ }
    }

    private void FocusBody()
    {
        PreviewBody.Focus();
        Keyboard.Focus(PreviewBody);
        try
        {
            ((System.Windows.Interop.IKeyboardInputSink)PreviewBody).TabInto(
                new TraversalRequest(FocusNavigationDirection.First));
        }
        catch { /* ignore */ }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mod = Keyboard.Modifiers;

        if (key == Key.Escape || (key == Key.W && mod == ModifierKeys.Control))
        {
            Close();
            e.Handled = true;
            return;
        }

        if (key == Key.F6)
        {
            FocusBody();
            e.Handled = true;
            return;
        }

        if (key == Key.P && mod == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            // From the preview, after WebView2's key callback has returned: see BodyKeyRelay.
            if (ReferenceEquals(e.OriginalSource, PreviewBody)) RelayCommandPalette();
            else OpenCommandPalette();
            e.Handled = true;
            return;
        }

        var cmd = _registry.FindByGesture(key, mod);
        if (cmd != null && (cmd.IsAvailable?.Invoke() ?? true))
        {
            cmd.Execute();
            e.Handled = true;
        }
    }

    /// <summary>Opens the command palette from the preview on a later dispatcher turn, reporting a failure.</summary>
    private void RelayCommandPalette() =>
        Dispatcher.InvokeAsync(() =>
        {
            if (!BodyKeyRelay.CanRun(this)) return;
            WindowOpenGuard.Run(FailureReport.LogName(ReportedWindow.CommandPalette), OpenCommandPalette,
                (ex, _) => FailureReport.Show(FailureReport.WindowFailed(ReportedWindow.CommandPalette), ex, this));
        }, DispatcherPriority.Input);

    private void OpenCommandPalette()
    {
        var prev = Keyboard.FocusedElement as IInputElement;
        // Inside the WebView2 WPF reports nothing focused, or this window (#672).
        var fromPreview = PreviewBody.IsKeyboardFocusWithin || prev is null || ReferenceEquals(prev, this);
        var palette = new CommandPaletteWindow(_registry) { Owner = this };

        if (!fromPreview)
        {
            SafeModal.ShowDialog(palette);
            prev?.Focus();
            return;
        }

        // From inside the preview the palette is modeless, as the message windows' are: a modal loop over
        // a focused WebView2 with a screen reader running is the crash #676 fixed there (#1123). Focus goes
        // back into the preview the way it enters on open, unless a chosen command put it somewhere else.
        palette.Closed += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive) return;
            if (palette.CommandChosen)
            {
                var focused = Keyboard.FocusedElement;
                var untouched = focused is null || ReferenceEquals(focused, this) || PreviewBody.IsKeyboardFocusWithin;
                if (!untouched) return;
            }
            FocusBody();
        }, DispatcherPriority.Input);
        palette.ShowModeless();
    }

    private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _cts.Cancel();
        // Hand activation to the compose window before this one goes. Once a box or another window has
        // been active since the preview opened, Windows otherwise activates whatever is next in z-order,
        // which is the main window, and typing after Escape never reaches the compose window.
        if (Owner is { IsVisible: true } owner) owner.Activate();
    }

    // ── HTML builder ─────────────────────────────────────────────────────────

    /// <summary>The line shown in place of an empty message, <paramref name="text"/> encoded once.</summary>
    internal static string EmptyBodyHtml(string text) =>
        "<p style=\"color:var(--text-muted);font-style:italic;\">" + System.Net.WebUtility.HtmlEncode(text) + "</p>";

    internal static string BuildHtml(string? subject, string fragment, string? themeCss)
    {
        var isEmpty = string.IsNullOrWhiteSpace(fragment);
        var body = isEmpty
            ? EmptyBodyHtml(Strings.MarkdownPreview_NoContent)
            : fragment;

        var titleText = string.IsNullOrWhiteSpace(subject)
            ? Strings.MarkdownPreview_DocumentTitleNoSubject
            : StringsHelper.Format(Strings.MarkdownPreview_DocumentTitle, subject.Trim());
        var encodedTitle = System.Net.WebUtility.HtmlEncode(titleText);

        // With theme CSS the palette aliases the shared --qm-* variables; without
        // it (no theme service, e.g. tests) the legacy light/dark defaults apply.
        var paletteCss = themeCss is null
            ? LegacyPaletteCss
            : themeCss + "\n" + ThemeAliasCss;

        return
            "<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n" +
            "<meta charset=\"utf-8\">\n" +
            "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">\n" +
            "<meta http-equiv=\"Content-Security-Policy\" " +
            "content=\"default-src 'none'; style-src 'unsafe-inline'; font-src 'unsafe-inline'; img-src data:;\">\n" +
            $"<title>{encodedTitle}</title>\n" +
            "<style>\n" + paletteCss + PreviewCss + "\n</style>\n" +
            // Focusable as the reading pane's body is (MessageBodyHtmlBuilder): the open ends with focus
            // on the body, so reading starts at the top and the first Tab goes to the first link.
            "</head>\n<body tabindex=\"0\">\n" +
            body +
            "\n</body>\n</html>";
    }

    /// <summary>Maps the preview's local variables onto the app-wide --qm-* theme variables.</summary>
    private const string ThemeAliasCss =
        ":root {\n" +
        "  --font: var(--qm-font, 'Segoe UI', system-ui, sans-serif);\n" +
        "  --font-mono: 'Cascadia Code', 'Consolas', 'Courier New', monospace;\n" +
        "  --text: var(--qm-text, CanvasText); --text-muted: var(--qm-text-muted, GrayText);\n" +
        "  --bg: var(--qm-bg, Canvas); --surface: var(--qm-surface, Canvas);\n" +
        "  --border: var(--qm-border, GrayText);\n" +
        "  --accent: var(--qm-link, LinkText); --quote-bg: var(--qm-surface, Canvas);\n" +
        "}\n";

    /// <summary>Pre-theming palette, used only when no theme CSS is supplied.</summary>
    private const string LegacyPaletteCss =
        ":root {\n" +
        "  --font: 'Segoe UI', system-ui, -apple-system, sans-serif;\n" +
        "  --font-mono: 'Cascadia Code', 'Consolas', 'Courier New', monospace;\n" +
        "  --text: #1a1a1a; --text-muted: #6b6b6b; --bg: #ffffff;\n" +
        "  --surface: #f4f4f5; --border: #d8d8d8;\n" +
        "  --accent: #0563bb; --quote-bg: #f8f8f8;\n" +
        "}\n" +
        "@media (prefers-color-scheme: dark) {\n" +
        "  :root {\n" +
        "    --text: #e4e4e4; --text-muted: #999; --bg: #1e1e1e;\n" +
        "    --surface: #2a2a2a; --border: #404040;\n" +
        "    --accent: #4da6ff; --quote-bg: #252525;\n" +
        "  }\n" +
        "}\n";

    private const string PreviewCss =
        "*, *::before, *::after { box-sizing: border-box; }\n" +
        "html { scroll-behavior: smooth; }\n" +
        "body {\n" +
        "  font-family: var(--font); font-size: 15px; line-height: 1.7;\n" +
        "  color: var(--text); background: var(--bg);\n" +
        "  max-width: 800px; margin: 0 auto; padding: 36px 48px;\n" +
        "}\n" +
        "h1,h2,h3,h4,h5,h6 {\n" +
        "  font-weight: 600; line-height: 1.3;\n" +
        "  margin: 1.6em 0 0.5em; color: var(--text);\n" +
        "}\n" +
        "h1 { font-size: 2em; border-bottom: 2px solid var(--border); padding-bottom: 0.3em; margin-top: 0; }\n" +
        "h2 { font-size: 1.5em; border-bottom: 1px solid var(--border); padding-bottom: 0.2em; }\n" +
        "h3 { font-size: 1.25em; }\n" +
        "h4,h5,h6 { font-size: 1em; }\n" +
        "p { margin: 0 0 1em; }\n" +
        "a { color: var(--accent); text-decoration: underline; }\n" +
        "strong { font-weight: 600; }\n" +
        "em { font-style: italic; }\n" +
        "del { text-decoration: line-through; color: var(--text-muted); }\n" +
        "ul,ol { margin: 0 0 1em 1.5em; padding: 0; }\n" +
        "li { margin-bottom: 0.3em; }\n" +
        "li:last-child { margin-bottom: 0; }\n" +
        "blockquote {\n" +
        "  border-left: 4px solid var(--border); margin: 1em 0;\n" +
        "  padding: 0.6em 1em; background: var(--quote-bg);\n" +
        "  color: var(--text-muted); border-radius: 0 4px 4px 0;\n" +
        "}\n" +
        "blockquote p:last-child { margin: 0; }\n" +
        "code {\n" +
        "  font-family: var(--font-mono); font-size: 0.875em;\n" +
        "  background: var(--surface); padding: 0.15em 0.45em; border-radius: 4px;\n" +
        "}\n" +
        "pre {\n" +
        "  background: var(--surface); border: 1px solid var(--border);\n" +
        "  border-radius: 6px; padding: 16px; overflow-x: auto; margin: 1em 0;\n" +
        "}\n" +
        "pre code { background: none; padding: 0; font-size: 0.875em; border-radius: 0; }\n" +
        "table { border-collapse: collapse; width: 100%; margin: 1em 0; font-size: 0.95em; }\n" +
        "th,td { border: 1px solid var(--border); padding: 0.6em 0.9em; text-align: left; }\n" +
        "th { background: var(--surface); font-weight: 600; }\n" +
        "tr:nth-child(even) td { background: var(--surface); }\n" +
        "hr { border: none; border-top: 2px solid var(--border); margin: 1.5em 0; }\n" +
        "img { max-width: 100%; height: auto; }\n" +
        "body:focus { outline: none; }\n";
}
