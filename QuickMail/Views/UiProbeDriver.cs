using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;

namespace QuickMail.Views;

/// <summary>
/// Drives the app to one or more named UI surfaces, captures each as a PNG, and
/// exits the process (#180 Decision E). Constructed only in --ui-probe mode,
/// after InitialLoadAsync has populated the cache-first UI. Every surface is
/// opened through the SAME command/handler the user's menu would invoke — the
/// probe exercises real paths, never a parallel one.
///
/// Modal surfaces (Settings, View Manager, command palette) are opened with a
/// fire-and-forget dispatcher invoke: their nested message loops keep pumping
/// the dispatcher queue, so this driver's timer-based polling and captures run
/// inside the modal loop, and closing the window unblocks it.
/// </summary>
internal sealed class UiProbeDriver
{
    private static readonly TimeSpan SurfaceTimeout = TimeSpan.FromSeconds(15);

    private readonly MainWindow _window;
    private readonly MainViewModel _vm;
    private readonly ICommandRegistry _registry;
    private readonly UiProbeOptions _options;
    private readonly IScreenshotCaptureService _capture;

    public UiProbeDriver(MainWindow window, MainViewModel vm, ICommandRegistry registry,
        UiProbeOptions options, IScreenshotCaptureService capture)
    {
        _window = window;
        _vm = vm;
        _registry = registry;
        _options = options;
        _capture = capture;
    }

    public async Task RunAsync()
    {
        var exitCode = 0;
        try
        {
            if (IsSessionLocked())
            {
                // DWM does not composite new windows on the secure desktop; every
                // capture would be a white frame. Exit distinctly so the
                // orchestrator can tell "environment unusable" from "surface broke".
                LogService.Log("ui-probe: desktop session is locked; captures would be blank. Exiting 4.");
                _window.ForceExit(4);
                return;
            }
            Directory.CreateDirectory(_options.CaptureDir);
            var index = 0;
            foreach (var surface in _options.Surfaces)
            {
                index++;
                var ok = await RunSurfaceAsync(surface, index);
                if (!ok)
                {
                    LogService.Log($"ui-probe: surface \"{surface}\" FAILED.");
                    exitCode = 2;
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Log("ui-probe", ex);
            exitCode = 3;
        }
        _window.ForceExit(exitCode);
    }

    private async Task<bool> RunSurfaceAsync(string surface, int index)
    {
        // With multiple surfaces, a bare --capture-tag would make every shot
        // overwrite the last; suffix the index so each keeps a distinct file.
        var tag = _options.CaptureTag is { } custom
            ? _options.Surfaces.Count > 1 ? $"{custom}-{index:D2}" : custom
            : $"{index:D2}-{surface}";
        var path = Path.Combine(_options.CaptureDir, tag + ".png");
        LogService.Debug($"ui-probe: {surface} -> {path}");

        switch (surface)
        {
            case "inbox":
                await IdleAsync();
                await IdleAsync();
                return await CaptureSettledAsync(_window, path);

            case "reading-pane":
                return await CaptureReadingPaneAsync(path, UiProbeFixture.HtmlMessageId);

            // #825: the attachment row shows its file size as visible text instead of a tooltip.
            case "reading-pane-attachment":
                return await CaptureReadingPaneAsync(path, UiProbeFixture.AttachmentMessageId);

            // The same with the first (long-named) attachment selected and focused, to check the
            // size stays readable on a selected row.
            case "reading-pane-attachment-selected":
                return await CaptureReadingPaneAsync(path, UiProbeFixture.AttachmentMessageId,
                    SelectFirstReadingPaneAttachment);

            case "compose-attachment":
                return await CaptureChildWindowAsync(() => ExecuteCommand("mail.new"),
                    w => w is ComposeWindow, path,
                    w =>
                    {
                        if (w.DataContext is not ComposeViewModel vm) return;
                        vm.Attachments.Add(new AttachmentModel { FileName = UiProbeFixture.LongAttachmentName, FileSize = 3_250_586 });
                        vm.Attachments.Add(new AttachmentModel { FileName = "notes.txt", FileSize = 812 });
                    },
                    // Close without the "Save Draft?" prompt the added files would raise: a
                    // modal box left open stops the probe from exiting, and it times out.
                    cleanup: w => { if (w is ComposeWindow compose) compose.ConfirmSaveOnClose = null; });

            case "calendar":
                ExecuteCommand("view.calendar");
                await IdleAsync();
                await IdleAsync();
                return await CaptureSettledAsync(_window, path);

            case "compose":
                return await CaptureChildWindowAsync(() => ExecuteCommand("mail.new"),
                    w => w is ComposeWindow, path);

            // #729: the formatting toolbar (and its Paragraph style box) is shown only in
            // HTML mode, which the fixture's default compose mode does not open in.
            case "compose-html":
                return await CaptureChildWindowAsync(() => ExecuteCommand("mail.new"),
                    w => w is ComposeWindow, path,
                    w => (w.DataContext as ViewModels.ComposeViewModel)?.SetMode(Models.ComposeMode.Html));

            // #1130: lines, an empty line and a quote in the HTML editor, so line spacing shows.
            // Each line typed is a paragraph; this is where a paragraph margin would appear as a
            // gap after every line.
            case "compose-html-lines":
                return await CaptureChildWindowAsync(() => ExecuteCommand("mail.new"),
                    w => w is ComposeWindow, path,
                    w =>
                    {
                        if (w.DataContext is not ViewModels.ComposeViewModel vm) return;
                        // Written as Markdown so it can hold a heading and lists; each "&nbsp;"
                        // paragraph loads as an empty line.
                        vm.SetMode(Models.ComposeMode.Markdown);
                        vm.Body = "Hi Sam,\n\n&nbsp;\n\nThanks for lunch on Friday.\nThe new place was great.\n\n"
                                + "## Next time\n\n- A bulleted line\n\n1. A numbered line\n\n&nbsp;\n\n"
                                + "Kelly\n\n> Are you free for lunch?\n> I found a new place.";
                        vm.SetMode(Models.ComposeMode.Html);
                    },
                    cleanup: w => { if (w is ComposeWindow compose) compose.ConfirmSaveOnClose = null; });

            case "theme-manager":
                return await CaptureChildWindowAsync(() => ExecuteCommand("theme.manager.open"),
                    w => w is ThemeManagerWindow, path);

            case "address-book":
                return await CaptureChildWindowAsync(() => ExecuteCommand("contacts.openAddressBook"),
                    w => w is AddressBookWindow, path);

            // #690. Both are list-plus-editor windows whose row list was one of the eleven carrying an
            // item-container style that replaced the themed one, and neither was reachable from any
            // existing surface — so a list rendering WPF chrome instead of the theme's had nothing
            // that could capture it. The fixture seeds one account and two flags, so each opens on a
            // populated list rather than an empty box.
            //
            // The flag list draws its selected row with the ACTIVE treatment in both, even though
            // FlagManagerWindow puts focus in EditNameBox on open, so the capture is the state the
            // defect shows in. Measured across the fix, dark / parchment: the fill goes from WPF's
            // #264557 / #C3DFEA to Theme.SelectionBackground, and the text from the theme foreground
            // to Theme.SelectionText. The accounts list opens with its row focused but NOT selected
            // (SelectedAccount is null until you pick one), so that capture shows no selection at all
            // — it is here for the rest of the window, not for the row colors.
            case "accounts":
                return await CaptureChildWindowAsync(() => ExecuteCommand("account.manage"),
                    w => w is AccountManagerDialog, path);

            case "flag-manager":
                return await CaptureChildWindowAsync(() => ExecuteCommand("mail.openFlagManager"),
                    w => w is FlagManagerWindow, path);

            case "rules":
                return await CaptureChildWindowAsync(() => ExecuteCommand("mail.rules"),
                    w => w is UnifiedRulesWindow, path);

            // #682. Its own surface because no other capture reaches it: the rule editor opens from the
            // Rules Manager, not from MainWindow, so it is two windows deep and "rules" above captures
            // the list in front of it.
            case "rule-editor":
                return await CaptureRuleEditorAsync(path, expandAdvanced: false);

            // Half the editor's conditions and three of its actions live inside the Advanced expander,
            // which a new rule opens collapsed — so the capture above shows none of them. Same reason
            // settings-saving is separate from settings-appearance.
            case "rule-editor-advanced":
                return await CaptureRuleEditorAsync(path, expandAdvanced: true);

            case "saved-views":
                return await CaptureChildWindowAsync(() => _vm.ManageViewsCommand.Execute(null),
                    w => w is ViewManagerWindow, path);

            case "settings-appearance":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w => SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_Appearance));

            // #516. Its own surface rather than riding on settings-appearance: the Startup tab is
            // the only Settings pane combining a read-only field, a button row, and a radio group,
            // and none of that is visible in a capture of a different tab.
            case "settings-startup":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w => SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_Startup));

            // #912. The only Settings pane with a list and its detail controls side by side.
            case "settings-sounds":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w => SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_Sounds));

            // #971. The question for a gallery scheme added before changes were tracked: the longest
            // text and the longest button row of any small dialog, so the one to check at 200%.
            case "sound-scheme-update":
                return await CaptureChildWindowAsync(() =>
                    {
                        var plan = new SoundSchemeUpdatePlan(new System.Collections.Generic.Dictionary<string, string>(),
                            0, 1, 4, SoundSchemeUpdateMode.AddMissingOnly);
                        new SoundSchemeUpdateDialog(SoundSchemeUpdate.Question("Maya Voicing Glass", plan, 0, filesDeletedIfReplaced: 2))
                        { Owner = _window }.ShowDialog();
                    },
                    w => w is SoundSchemeUpdateDialog, path);

            // General settings scrolled to Composing so the send preference is visible.
            case "settings-composing":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w =>
                    {
                        SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_General);
                        w.UpdateLayout();
                        if (w.FindName("ConfirmBeforeSendCheckBox") is FrameworkElement checkbox)
                        {
                            checkbox.Focus();
                            checkbox.BringIntoView();
                        }
                    });

            // #728. Saving Messages sits below the fold of the General tab.
            case "settings-saving":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w =>
                    {
                        SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_General);
                        w.UpdateLayout();
                        (w.FindName("SaveFolderBox") as FrameworkElement)?.BringIntoView();
                    });

            case "command-palette":
                return await CaptureChildWindowAsync(() => _window.OpenCommandPaletteForProbe(),
                    w => w is CommandPaletteWindow, path);

            case "folder-picker":
                return await CaptureChildWindowAsync(() => ExecuteCommand("view.folderPicker"),
                    w => w is FolderPickerWindow, path);

            case "row-fields":
                return await CaptureChildWindowAsync(() => ExecuteCommand("view.rowFields"),
                    w => w is RowFieldsWindow, path);

            case "settings-advanced":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w => SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_Advanced));
            case "settings-keyboard":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w => SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_KeyboardShortcuts));
            case "settings-windowing":
                return await CaptureChildWindowAsync(() => _window.ShowSettingsDialogForProbe(),
                    w => w is SettingsDialog, path,
                    prepare: w => SelectTabByHeader((SettingsDialog)w, QuickMail.Resources.Strings.Settings_Windowing));
            case var cmd when cmd.StartsWith("cmd-", StringComparison.Ordinal):
                return await CaptureChildWindowAsync(() => ExecuteCommand(cmd[4..]),
                    w => !ReferenceEquals(w, _window), path);
            default:
                LogService.Log($"ui-probe: unknown surface \"{surface}\". Known: inbox, reading-pane, reading-pane-attachment, reading-pane-attachment-selected, compose-attachment, calendar, compose, theme-manager, address-book, accounts, flag-manager, rules, rule-editor, rule-editor-advanced, saved-views, settings-appearance, settings-startup, settings-sounds, settings-composing, settings-saving, command-palette, folder-picker, row-fields.");
                return false;
        }
    }

    private void ExecuteCommand(string commandId)
    {
        var command = _registry.FindById(commandId)
            ?? throw new InvalidOperationException($"ui-probe: command \"{commandId}\" is not registered.");
        command.Execute();
    }

    /// <summary>
    /// Opens the given fixture message (the HTML message, or the one with attachments)
    /// and awaits the window's render-complete
    /// signal (WebView2 NavigationCompleted + an idle turn) — the strongest
    /// settle signal available, per spec Decision F.
    /// </summary>
    private async Task<bool> CaptureReadingPaneAsync(string path, string messageId, Action? afterRender = null)
    {
        var rendered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnRendered() => rendered.TrySetResult(true);
        _window.MessageBodyRendered += OnRendered;
        try
        {
            // Through the window's open path (the notification-activation route):
            // the VM command alone loads the detail but never renders the body.
            _ = _window.OpenMessageForProbeAsync(
                UiProbeFixture.AccountId, UiProbeFixture.InboxFolder, messageId);

            var done = await Task.WhenAny(rendered.Task, Task.Delay(SurfaceTimeout)) == rendered.Task;
            if (!done)
            {
                LogService.Log("ui-probe: reading pane never reported render-complete.");
                return false;
            }
            await IdleAsync();
            if (afterRender != null)
            {
                afterRender();
                await IdleAsync();
            }
            return await CaptureSettledAsync(_window, path);
        }
        finally
        {
            _window.MessageBodyRendered -= OnRendered;
        }
    }

    private void SelectFirstReadingPaneAttachment()
    {
        if (_window.FindName("ReadingPaneAttachmentList") is not ListBox list || list.Items.Count == 0)
        {
            LogService.Log("ui-probe: reading-pane attachment list missing or empty.");
            return;
        }
        list.SelectedIndex = 0;
        list.UpdateLayout();
        (list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
    }

    /// <summary>
    /// Opens a surface that lives in its own window (modal or modeless), waits
    /// for the window to appear and settle, captures it, and closes it.
    /// </summary>
    private async Task<bool> CaptureChildWindowAsync(Action open, Func<Window, bool> match,
        string path, Action<Window>? prepare = null, Action<Window>? cleanup = null)
    {
        // Modal ShowDialog would block this method if called directly — fire it
        // through the dispatcher and poll from within whatever loop is pumping.
        _ = _window.Dispatcher.BeginInvoke(open);

        var child = await WaitForWindowAsync(match);
        if (child is null)
        {
            LogService.Log($"ui-probe: expected window for {Path.GetFileNameWithoutExtension(path)} never appeared.");
            return false;
        }

        try
        {
            await IdleAsync();
            if (prepare != null)
            {
                prepare(child);
                await IdleAsync();
            }
            return await CaptureSettledAsync(child, path);
        }
        finally
        {
            // Always close: a leaked modal child would leave its nested message
            // loop running while RunAsync tries to shut the app down.
            try { cleanup?.Invoke(child); } catch (Exception ex) { LogService.Debug($"ui-probe: child cleanup failed: {ex.Message}"); }
            try { child.Close(); } catch (Exception ex) { LogService.Debug($"ui-probe: child close failed: {ex.Message}"); }
            await IdleAsync();
        }
    }

    /// <summary>
    /// Waits for an open window the predicate matches, up to <see cref="SurfaceTimeout"/>; null when none
    /// appears. Polling rather than an event because the window a surface wants may be opened by a command,
    /// by another window, or already be up.
    /// </summary>
    private static async Task<Window?> WaitForWindowAsync(Func<Window, bool> match)
    {
        var deadline = Environment.TickCount64 + (long)SurfaceTimeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            await Task.Delay(100);
            var hit = Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(w => match(w) && w.IsLoaded && w.IsVisible);
            if (hit is not null) return hit;
        }
        return null;
    }

    /// <summary>
    /// Captures the rule editor, which is two windows deep: open the Rules Manager, wait for it, then ask
    /// it for a new rule. The editor is modeless (see CLAUDE.md on dialogs over a live WebView2), so
    /// nothing here runs inside a nested message loop and the capture can proceed while both are open.
    /// <para>
    /// The rule is prefilled, the way Create Rule from Message prefills one, so the capture shows text in
    /// the boxes rather than an empty form — an empty TextBox says nothing about how its content reads.
    /// The Rules Manager behind it is closed on the way out, whether or not the editor was reached.
    /// </para>
    /// </summary>
    private async Task<bool> CaptureRuleEditorAsync(string path, bool expandAdvanced)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        _ = _window.Dispatcher.BeginInvoke(() => ExecuteCommand("mail.rules"));

        if (await WaitForWindowAsync(w => w is UnifiedRulesWindow) is not UnifiedRulesWindow rules)
        {
            LogService.Log($"ui-probe: the Rules Manager never appeared, so {name} could not be reached.");
            return false;
        }

        try
        {
            await IdleAsync();
            _ = rules.Dispatcher.BeginInvoke(() => rules.PrefillFromTemplate(ProbeRuleTemplate()));

            if (await WaitForWindowAsync(w => w is ServerRuleEditorWindow) is not { } editor)
            {
                LogService.Log($"ui-probe: expected window for {name} never appeared.");
                return false;
            }

            try
            {
                await IdleAsync();
                if (expandAdvanced && FindDescendant<Expander>(editor) is { } advanced)
                {
                    advanced.IsExpanded = true;
                    await IdleAsync();

                    // Expanding alone captures an open expander and none of its contents: the section is
                    // taller than the window, so all of it sits below the fold inside the ScrollViewer and
                    // the shot shows a turned chevron over the same fields as the collapsed one. The window
                    // resizes (CanResizeWithGrip), so grow it to what the screen allows and scroll the
                    // section to the top — what a reviewer would do by hand before looking.
                    editor.Height = Math.Min(1180, SystemParameters.WorkArea.Height);
                    await IdleAsync();
                    advanced.BringIntoView();
                    await IdleAsync();
                }
                return await CaptureSettledAsync(editor, path);
            }
            finally
            {
                try { editor.Close(); } catch (Exception ex) { LogService.Debug($"ui-probe: editor close failed: {ex.Message}"); }
                await IdleAsync();
            }
        }
        finally
        {
            try { rules.Close(); } catch (Exception ex) { LogService.Debug($"ui-probe: rules window close failed: {ex.Message}"); }
            await IdleAsync();
        }
    }

    /// <summary>The rule the editor capture is prefilled from. Fixed text, so two runs are comparable.</summary>
    // Built by the command itself, so the capture shows what Create Rule from Message really fills in: the
    // address in From any of these addresses (switched on), the name in Sender contains (switched off), the
    // recipients in Sent to (switched off), and the subject (switched off), all in the main section. No account:
    // the probe message has none, and a template naming an account the Rules Manager doesn't list is refused, so
    // the editor opens on the window's own.
    private static MailRule ProbeRuleTemplate()
    {
        var template = MainViewModel.RuleTemplateFrom(new MailMessageSummary
        {
            MessageId = "probe", FolderName = "INBOX",
            From = "Example Newsletter", FromEmail = "newsletter@example.com", Subject = "Weekly digest",
            To = "Readers <readers@lists.example.com>", Cc = "Team <team@example.com>",
        });
        template.AccountId = null;
        return template;
    }

    /// <summary>Selects the TabItem whose header contains the fragment (e.g. Appearance).</summary>
    private static void SelectTabByHeader(Window window, string headerFragment)
    {
        var tabs = FindDescendant<TabControl>(window);
        if (tabs is null) return;
        for (var i = 0; i < tabs.Items.Count; i++)
        {
            if (tabs.Items[i] is TabItem item &&
                item.Header?.ToString()?.Contains(headerFragment, StringComparison.OrdinalIgnoreCase) == true)
            {
                tabs.SelectedIndex = i;
                return;
            }
        }
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed) return typed;
            if (FindDescendant<T>(child) is { } found) return found;
        }
        return null;
    }

    private async Task IdleAsync() =>
        await _window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    // ── Settled capture ───────────────────────────────────────────────────────
    // Dispatcher idle is not "pixels on screen": a freshly shown WPF window can
    // reach ApplicationIdle before DWM has composited its first frame, and
    // PrintWindow then returns a white client area under a painted title bar
    // (which defeats the single-color fallback). So each capture waits for a
    // CompositionTarget.Rendering frame plus DwmFlush, and retries while the
    // client area still reads as one flat color. A window that is STILL blank
    // after the retries is captured as-is — a genuinely blank surface is
    // exactly what the AI review exists to flag, so the probe must not hide it.

    private async Task<bool> CaptureSettledAsync(Window window, string path)
    {
        await IdleAsync();
        try { File.WriteAllLines(path + ".txt", FitReport(window)); }
        catch (Exception ex) { File.WriteAllText(path + ".txt", "ERROR\t" + ex); }
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await IdleAsync();
            await NextCompositionFrameAsync();
            try { _ = DwmFlush(); } catch (DllNotFoundException) { }
            if (_capture.CaptureToFile(window, path) && !ClientAreaLooksBlank(path))
                return true;
            await Task.Delay(300);
        }
        return File.Exists(path);
    }

    // Temporary: one line per text that does not show whole in its window.
    private static System.Collections.Generic.List<string> FitReport(Window window)
    {
        var lines = new System.Collections.Generic.List<string>();
        var count = 0;
        Walk(window);
        lines.Insert(0, $"SEEN\t{count}\t{window.GetType().Name}\t{window.ActualWidth:F0}x{window.ActualHeight:F0}");
        return lines;

        void Walk(DependencyObject node)
        {
            if (node is UIElement { IsVisible: false }) return;
            if (node is ToolBar { HasOverflowItems: true } bar)
                lines.Add($"OVERFLOW\t{bar.Name}\t{bar.Items.Count}");
            if (node is TextBlock t && !string.IsNullOrWhiteSpace(TextOf(t)))
            {
                count++;
                Check(t);
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }

        static string TextOf(TextBlock t) =>
            new System.Windows.Documents.TextRange(t.ContentStart, t.ContentEnd).Text;

        void Check(TextBlock t)
        {
            var copy = new TextBlock
            {
                Text = VisualTreeHelper.GetParent(t) is AccessText ? TextOf(t).Replace("_", "") : TextOf(t), FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight,
                FontStyle = t.FontStyle, FontStretch = t.FontStretch, TextWrapping = t.TextWrapping,
                LineHeight = t.LineHeight, Padding = t.Padding,
            };
            TextOptions.SetTextFormattingMode(copy, TextOptions.GetTextFormattingMode(t));
            copy.Measure(new Size(t.TextWrapping == TextWrapping.NoWrap ? double.PositiveInfinity : Math.Max(1, t.ActualWidth),
                double.PositiveInfinity));
            var need = copy.DesiredSize;
            if (t.TextTrimming != TextTrimming.None && need.Width > t.ActualWidth + 1)
            {
                Add("TRIMMED", need.Width - t.ActualWidth, 0, t);
                return;
            }
            var full = new Rect(0, 0, need.Width, need.Height);
            Visual v = t;
            while (true)
            {
                var seen = full;
                if (VisualTreeHelper.GetClip(v) is { } clip) seen.Intersect(clip.Bounds);
                if (v is FrameworkElement fe && (fe.ClipToBounds || VisualTreeHelper.GetParent(v) is Window))
                    seen.Intersect(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
                var w = seen.IsEmpty ? full.Width : full.Width - seen.Width;
                var h = seen.IsEmpty ? full.Height : full.Height - seen.Height;
                if (v is ScrollContentPresenter scp)
                {
                    // Below the fold is reachable by scrolling; sideways only when that scrolls too.
                    DependencyObject? d = scp;
                    while (d is not null and not ScrollViewer) d = VisualTreeHelper.GetParent(d);
                    var side = Math.Max(0, full.Right - scp.ActualWidth) + Math.Max(0, -full.Left);
                    if (d is ScrollViewer { HorizontalScrollBarVisibility: ScrollBarVisibility.Disabled or ScrollBarVisibility.Hidden } && side > 1)
                        Add("CUT-SIDE", side, 0, t);
                    return;
                }
                if (w > 1 || h > 2) { Add("CUT", w, h, t); return; }
                if (VisualTreeHelper.GetParent(v) is not Visual parent || parent is Window) return;
                full = v.TransformToAncestor(parent).TransformBounds(full);
                v = parent;
            }
        }

        void Add(string kind, double w, double h, TextBlock t)
        {
            var owner = "";
            for (DependencyObject? d = t; d is not null; d = VisualTreeHelper.GetParent(d))
                if (d is Control c) { owner = $"{c.GetType().Name} {c.Name} {c.ActualWidth:F0}x{c.ActualHeight:F0}"; break; }
            lines.Add($"{kind}\t{w:F0}\t{h:F0}\t{owner}\t{TextOf(t).ReplaceLineEndings(" ")}");
        }
    }

    private static async Task NextCompositionFrameAsync()
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            CompositionTarget.Rendering -= handler;
            tcs.TrySetResult(true);
        };
        CompositionTarget.Rendering += handler;
        // Rendering only fires while WPF has something to draw; don't hang if idle.
        if (await Task.WhenAny(tcs.Task, Task.Delay(1000)) != tcs.Task)
            CompositionTarget.Rendering -= handler;
    }

    /// <summary>True when the image below the title-bar strip is one flat color.</summary>
    private static bool ClientAreaLooksBlank(string path)
    {
        try
        {
            var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.IgnoreImageCache, BitmapCacheOption.OnLoad);
            // Inset past the title bar AND the window border: a 1px dark frame
            // around a white void otherwise defeats the single-color check.
            var top = Math.Min(frame.PixelHeight - 2, Math.Max(40, frame.PixelHeight / 10));
            var margin = Math.Max(8, frame.PixelWidth / 50);
            var width = frame.PixelWidth - 2 * margin;
            var height = frame.PixelHeight - top - margin;
            if (width <= 0 || height <= 0) return false;
            var client = new CroppedBitmap(frame, new Int32Rect(margin, top, width, height));
            return ScreenshotCaptureService.IsSingleColor(client);
        }
        catch (Exception)
        {
            return false; // unreadable file is a different failure; don't loop on it
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();

    /// <summary>True when the interactive desktop is not available (locked/secure desktop).</summary>
    private static bool IsSessionLocked()
    {
        const uint DESKTOP_READOBJECTS = 0x0001;
        var desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        if (desktop == IntPtr.Zero) return true;
        _ = CloseDesktop(desktop);
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint desiredAccess);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);
}
