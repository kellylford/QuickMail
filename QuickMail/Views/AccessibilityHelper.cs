using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;

namespace QuickMail.Views;

/// <summary>
/// Raises UIA Notification events so screen readers hear programmatic announcements
/// in this native WPF app.
///
/// WPF's AutomationProperties.LiveSetting fires UIA LiveRegionChanged, which
/// screen readers support only inside web browsers (HTML aria-live). For desktop
/// apps, RaiseNotificationEvent (UIA 1.1, Windows 10 1703+) is the correct API.
/// </summary>
internal static class AccessibilityHelper
{
    private const string ActivityId = "QuickMailAnnouncement";

    private static bool _masterEnabled         = true;
    private static bool _hintsEnabled          = true;
    private static bool _statusEnabled         = true;
    private static bool _resultsEnabled        = true;
    private static bool _messageActionsEnabled = true;

    /// <summary>
    /// Test-only observer, invoked with every announcement that survives the category filters.
    ///
    /// It exists because the alternative for testing announcements is grepping the source, and a
    /// text grep passes just as happily when the announcement has been DELETED as when it works.
    /// Null in production; the UIA notification is raised either way.
    /// </summary>
    internal static Action<string, AnnouncementCategory>? AnnouncementObserver { get; set; }

    /// <summary>
    /// Test-only observer, invoked on the calling thread after every <see cref="Configure"/> with
    /// whether every switch was left on. The switches are process-wide, so a test that saves one
    /// turned off silences the speech tests running alongside it; the test project's
    /// AnnouncementSwitchGuard uses this to fail the test that did it. Null in production.
    /// </summary>
    internal static Action<bool>? ConfigureObserver { get; set; }

    /// <summary>Called on startup and after every settings save so changes apply immediately.</summary>
    public static void Configure(ConfigModel config)
    {
        _masterEnabled         = config.CustomAnnouncements;
        _hintsEnabled          = config.AnnounceHints;
        _statusEnabled         = config.AnnounceStatus;
        _resultsEnabled        = config.AnnounceResults;
        _messageActionsEnabled = config.AnnounceMessageActions;
        ConfigureObserver?.Invoke(_masterEnabled && _hintsEnabled && _statusEnabled
                                  && _resultsEnabled && _messageActionsEnabled);
    }

    /// <summary>
    /// Announces <paramref name="text"/> to the active screen reader.
    /// </summary>
    /// <param name="element">Any realized UIElement in the window (typically the window itself).</param>
    /// <param name="text">The string for the screen reader to speak.</param>
    /// <param name="interrupt">
    /// <see langword="true"/> to interrupt the current utterance (ImportantMostRecent);
    /// <see langword="false"/> to queue and replace any pending same-ID announcement (MostRecent).
    /// </param>
    /// <param name="category">The announcement category; filtered against user settings.</param>
    /// <param name="force">
    /// When <see langword="true"/>, bypasses all category filters so the announcement is always
    /// heard. Use only for feedback that must reach the user regardless of settings (e.g. the
    /// "Custom announcements on/off" toggle confirmation).
    /// </param>
    public static void Announce(UIElement element, string text, bool interrupt = false,
        AnnouncementCategory category = AnnouncementCategory.Result, bool force = false)
    {
        // Pseudo-language run (#1313): speech that didn't come through Strings is English left
        // in the code. Log it before the settings filter it out, so a run turns up every spoken
        // string still to move, whichever announcements are turned on.
        if (UiLanguage.IsPseudo && !string.IsNullOrEmpty(text) && UiLanguage.HasEnglishOutsideStrings(text))
            UiLanguage.ReportEnglish($"Speech, {category}", text);

        if (!force && !_masterEnabled) return;
        if (!force && !IsCategoryEnabled(category)) return;
        if (string.IsNullOrEmpty(text)) return;

        AnnouncementObserver?.Invoke(text, category);

        var fromElement = UIElementAutomationPeer.FromElement(element);
        var peer        = fromElement ?? UIElementAutomationPeer.CreatePeerForElement(element);

        LogService.Debug($"[UIA] Announce: element={element?.GetType().Name} fromElement={fromElement != null} peer={peer?.GetType().Name ?? "null"} text='{text}'");

        if (peer == null)
        {
            LogService.Debug("[UIA] Announce: peer is null — notification skipped");
            return;
        }

        var processing = interrupt
            ? AutomationNotificationProcessing.ImportantMostRecent
            : AutomationNotificationProcessing.MostRecent;

        try
        {
            peer.RaiseNotificationEvent(
                AutomationNotificationKind.Other,
                processing,
                text,
                ActivityId);
            LogService.Debug("[UIA] Announce: RaiseNotificationEvent completed");
        }
        catch (Exception ex)
        {
            LogService.Log("[UIA] Announce RaiseNotificationEvent", ex);
        }
    }

    /// <summary>
    /// Whether an announcement in <paramref name="category"/> would currently be spoken.
    ///
    /// For a surface that has to deliver its own text and still honour the user's preference:
    /// a host-window notification is dropped while focus is inside a WebView2 (issue #329), so
    /// the reading pane writes outcomes into a live region in the document instead. That text is
    /// always written — it is content, like status-bar text — but whether the region is LIVE, and
    /// so spoken without being sought, follows the same setting <see cref="Announce"/> obeys.
    /// </summary>
    public static bool WouldAnnounce(AnnouncementCategory category) =>
        _masterEnabled && IsCategoryEnabled(category);

    private static bool IsCategoryEnabled(AnnouncementCategory c) => c switch
    {
        AnnouncementCategory.Hint          => _hintsEnabled,
        AnnouncementCategory.Status        => _statusEnabled,
        AnnouncementCategory.Result        => _resultsEnabled,
        AnnouncementCategory.MessageAction => _messageActionsEnabled,
        // Never spoken, and deliberately not user-configurable: a Silent status carries nothing
        // the user does not already have from the UI itself. See the enum for the reasoning.
        AnnouncementCategory.Silent        => false,
        _                                  => true
    };

    // ── Debug input trace ────────────────────────────────────────────────────

    /// <summary>
    /// When <see cref="LogService.DebugMode"/> is active, registers window-level event
    /// handlers that write every key press and every keyboard-focus change to the debug
    /// log under [INPUT] tags — an AccEvent-style event stream for the window.
    /// No-op in normal (non-debug) runs; safe to call on any Window at any time.
    /// </summary>
    internal static void RegisterDebugInputTrace(Window window)
    {
        if (!LogService.DebugMode) return;

        // Fires for every key-down anywhere in the window, even if already handled.
        window.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
        {
            var key = e.Key == Key.System       ? e.SystemKey
                    : e.Key == Key.ImeProcessed  ? e.ImeProcessedKey
                    : e.Key;
            if (IsModifierOnlyKey(key)) return;
            LogService.Debug($"[INPUT] key={key}+{e.KeyboardDevice.Modifiers} handled={e.Handled} focused={DescribeElement(Keyboard.FocusedElement)}");
        }), handledEventsToo: true);

        // GotKeyboardFocus bubbles — log once when it arrives at the element that
        // actually received focus (OriginalSource), not again on each ancestor.
        window.AddHandler(UIElement.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            if (!ReferenceEquals(e.OriginalSource, e.NewFocus)) return;
            LogService.Debug($"[INPUT] focus: {DescribeElement(e.OldFocus)} → {DescribeElement(e.NewFocus)}");
        }), handledEventsToo: true);
    }

    private static bool IsModifierOnlyKey(Key key) =>
        key is Key.LeftCtrl  or Key.RightCtrl  or Key.LeftShift or Key.RightShift
             or Key.LeftAlt  or Key.RightAlt   or Key.System
             or Key.LWin     or Key.RWin       or Key.Capital;

    /// <summary>
    /// Returns a compact label for a focused element, preferring AutomationProperties.Name
    /// (what the screen reader reads), then XAML x:Name, then DataContext type, then element type.
    /// </summary>
    private static string DescribeElement(IInputElement? element)
    {
        if (element is null) return "null";
        if (element is FrameworkElement fe)
        {
            var ap = AutomationProperties.GetName(fe);
            if (ap?.Length > 0) return $"{fe.GetType().Name}['{ap}']";
            if (fe.Name?.Length > 0) return $"{fe.GetType().Name}#{fe.Name}";
            if (fe.DataContext is { } dc) return $"{fe.GetType().Name}<{dc.GetType().Name}>";
            return fe.GetType().Name;
        }
        return element.GetType().Name;
    }
}
