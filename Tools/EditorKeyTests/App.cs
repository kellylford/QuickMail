using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace EditorKeyTests;

/// <summary>What the message editor holds: its text, and where the caret or selection is in it.</summary>
internal sealed record EditorState(string Text, int SelectionStart, int SelectionLength)
{
    public string Selected => Text.Substring(SelectionStart, SelectionLength);
}

/// <summary>
/// The app the cases are run against. The editor is one component in more than one app, and the
/// same cases have to hold in each: QuickMail, and Editor Test (Tools/EditorTest), the small app
/// that hosts the editor on its own.
/// </summary>
/// <param name="Key">What <c>--target</c> and a case file's <c>targets:</c> line call it.</param>
/// <param name="AppName">Its name in messages.</param>
/// <param name="TitleEnd">How its main window's title ends.</param>
/// <param name="EditorName">The editor's accessible name in this app.</param>
/// <param name="EditorInOwnWindow">True when the editor is in a window opened from the main one (Ctrl+N), false when it is in the main window.</param>
/// <param name="Modes">The formats the app has.</param>
internal sealed record Target(string Key, string AppName, string TitleEnd, string EditorName, bool EditorInOwnWindow, string[] Modes)
{
    public static readonly Target QuickMail = new("quickmail", "QuickMail", "- QuickMail", "Message body", true, new[] { "plain", "markdown", "html" });
    public static readonly Target EditorTest = new("editortest", "Editor Test", "- Editor Test", "Document body", false, new[] { "plain", "markdown", "html" });
    public static readonly Target[] All = { QuickMail, EditorTest };
}

/// <summary>
/// The running app: starts it on a profile, opens a new message where the app has one, and reads
/// the editor through UI Automation, which is how a screen reader reads it too.
/// </summary>
internal sealed class App : IDisposable
{
    private readonly Process _process;
    private AutomationElement? _compose;
    private AutomationElement? _main;

    /// <summary>For running the cases against a build made before the editors had automation ids.</summary>
    public static bool AllowEditorByName { get; set; }

    /// <summary>The app under test. QuickMail unless <c>--target</c> says otherwise.</summary>
    public static Target Target { get; set; } = Target.QuickMail;

    private App(Process process) => _process = process;

    public static App Start(string exe, string profileDir)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        info.ArgumentList.Add("--profileDir");
        info.ArgumentList.Add(profileDir);
        info.ArgumentList.Add("/debug");
        var process = Process.Start(info) ?? throw new InvalidOperationException($"Could not start {exe}.");
        var app = new App(process);
        AutomationElement main;
        try
        {
            // Three minutes: the first start of an exe a PC has never run took over a minute in a
            // clean test VM, and a run that gives up at 60 seconds tests nothing.
            main = app.WaitForWindow(w => w.Current.Name.EndsWith(Target.TitleEnd, StringComparison.Ordinal)
                                          && !w.Current.Name.Contains("Message", StringComparison.Ordinal), 180,
                $"{Target.AppName}'s main window");
        }
        catch (TimeoutException)
        {
            // Do not leave it running: it inherited this tool's output, and a runner that waits
            // for that output to close then waits for as long as QuickMail stays open.
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            process.Dispose();
            throw;
        }
        app._main = main;
        BringToFront(main, $"{Target.AppName}'s main window");
        Thread.Sleep(1500);
        return app;
    }

    /// <summary>
    /// Opens a new message (Ctrl+N in the main window) and puts focus in its body (Alt+Y). In an
    /// app whose editor is in its main window, presses nothing: where focus is when the window
    /// opens is something a case checks, and a key pressed here would hide it.
    /// </summary>
    public void OpenNewMessage()
    {
        if (!Target.EditorInOwnWindow)
        {
            _compose = _main;
            return;
        }
        Keyboard.Send("^n");
        _compose = WaitForWindow(w => w.Current.Name.StartsWith("New Message", StringComparison.Ordinal), 30, "a New Message window");
        Thread.Sleep(1500);
        Keyboard.Send("%y");
        Thread.Sleep(800);
    }

    /// <summary>
    /// Brings a window to the front, once, at the start of a run. Windows refuses this to a
    /// process that is not itself in front unless a key has just been pressed. Never used
    /// between the keys of a case.
    /// </summary>
    private static void BringToFront(AutomationElement window, string what)
    {
        var hwnd = new IntPtr(window.Current.NativeWindowHandle);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            if (GetForegroundWindow() == hwnd) return;
            // UI Automation first: asked to focus a window, it activates it from inside the
            // window's own process, which is always allowed to. A screen reader's window (JAWS
            // runs with higher privileges) will not give the foreground up to SetForegroundWindow
            // called from here.
            try { window.SetFocus(); }
            catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or COMException) { }
            Thread.Sleep(400);
            if (GetForegroundWindow() == hwnd) return;

            // Then the plain way. A key press unlocks SetForegroundWindow for this process; not
            // Alt, the usual choice, which opens the menu bar of the window in front. An
            // unassigned key code does the unlocking and means nothing to any window.
            keybd_event(0xE8, 0, 0, UIntPtr.Zero);
            keybd_event(0xE8, 0, 2, UIntPtr.Zero);
            SetForegroundWindow(hwnd);
            Thread.Sleep(400);
        }
        if (GetForegroundWindow() != hwnd)
            throw new InvalidOperationException($"Could not bring {what} to the front; '{ForegroundTitle()}' is in front.");
    }

    /// <summary>
    /// Switches to QuickMail's main window, or back to the message, as a person does with
    /// Alt+Tab or the taskbar. This is a step a case asks for, because coming back to a window
    /// is something the editor has to survive; it is never done between keys behind a case's back.
    /// </summary>
    public void SwitchToWindow(bool message)
    {
        var window = message ? _compose : _main;
        if (window == null) throw new InvalidOperationException("That window is not open.");
        BringToFront(window, message ? "the message window" : "QuickMail's main window");
    }

    /// <summary>
    /// From here on the steps read another window of the app: the one whose title has this text
    /// in it, waited for up to ten seconds; or, for "main", the app's main window again. The
    /// window is not brought to the front and nothing is focused: where the keyboard is in a
    /// window that has just opened is what such a case is checking. Only for an app whose
    /// editor is in its main window (Editor Test, which can open a second document window).
    /// </summary>
    public void Attend(string title)
    {
        if (Target.EditorInOwnWindow) throw new InvalidOperationException($"'attend' is not for {Target.AppName}.");
        _compose = title == "main"
            ? _main
            : WaitForWindow(w => w.Current.Name.Contains(title, StringComparison.Ordinal), 10, $"a window with '{title}' in its title");
    }

    /// <summary>True when the steps are reading the window they started with.</summary>
    public bool AttendsMain => ReferenceEquals(_compose, _main) || Target.EditorInOwnWindow;

    public string ComposeTitle => _compose?.Current.Name ?? string.Empty;

    /// <summary>The window in front, by title: a dialog's when one is open.</summary>
    public static string ForegroundTitle()
    {
        var title = new char[300];
        int length = GetWindowText(GetForegroundWindow(), title, title.Length);
        return new string(title, 0, Math.Max(0, length));
    }

    /// <summary>The element UI Automation reports as focused: its name, its class and its automation id.</summary>
    public static (string Name, string Class, string Id) Focused()
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            return (element.Current.Name, element.Current.ClassName, element.Current.AutomationId);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException)
        {
            return ($"(unavailable: {ex.Message})", string.Empty, string.Empty);
        }
    }

    /// <summary>
    /// The automation id of the editor that is showing. The two editors have one name, so a
    /// focus check by name cannot tell the hidden one from the visible one; the id can.
    /// </summary>
    public string VisibleEditorId =>
        ComposeTitle.Contains("- HTML -", StringComparison.Ordinal) ? "HtmlMessageBody" : "PlainMessageBody";

    /// <summary>The message body's editor in the compose window. Throws if it is not the new editor.</summary>
    private AutomationElement Editor()
    {
        if (_compose == null) throw new InvalidOperationException("No compose window is open.");
        // There are two body editors in the window, one for HTML and one for the other two
        // formats, with the same name; only one is showing. The window's title says which.
        string id = VisibleEditorId;
        var element = _compose.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        if (element != null) return element;
        var found = _compose.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, Target.EditorName));
        // A build from before the editors had ids (build 4 and earlier): the one on screen.
        // Only good for comparing an old build against these cases; it cannot tell the two
        // editors apart for certain.
        if (AllowEditorByName)
        {
            foreach (AutomationElement candidate in found)
            {
                if (candidate.Current.ClassName == "RichEditBox" && !candidate.Current.IsOffscreen) return candidate;
            }
        }
        var classes = string.Join(", ", found.Cast<AutomationElement>().Select(e => e.Current.ClassName + "#" + e.Current.AutomationId));
        throw new InvalidOperationException(
            $"The new editor ({id}) was not found (found: {(classes.Length == 0 ? "nothing" : classes)}). " +
            "These tests are for the new editor: is the setting on?");
    }

    /// <summary>The editor's text (paragraph ends as \n) and selection, as UI Automation gives them.</summary>
    public EditorState Read()
    {
        var pattern = (TextPattern)Editor().GetCurrentPattern(TextPattern.Pattern);
        var document = pattern.DocumentRange;
        string text = Normalize(document.GetText(-1));
        var selection = pattern.GetSelection();
        if (selection.Length == 0) return new EditorState(text, 0, 0);

        // Offsets: the text from the document's start up to each end of the selection.
        var before = document.Clone();
        before.MoveEndpointByRange(TextPatternRangeEndpoint.End, selection[0], TextPatternRangeEndpoint.Start);
        int start = Normalize(before.GetText(-1)).Length;
        int length = Normalize(selection[0].GetText(-1)).Length;
        start = Math.Min(start, text.Length);
        length = Math.Min(length, text.Length - start);
        return new EditorState(text, start, length);
    }

    /// <summary>
    /// The editor's text ends with a paragraph mark the user did not type; UI Automation may or
    /// may not include it. Paragraph ends come as \r, \n or both, and are given as \n; a line break
    /// inside a paragraph (\v) is left as it is, so the two can be told apart.
    /// </summary>
    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>Puts the caret, or a selection, at an offset in the editor's text.</summary>
    public void Select(int start, int length)
    {
        var pattern = (TextPattern)Editor().GetCurrentPattern(TextPattern.Pattern);
        var range = pattern.DocumentRange.Clone();
        range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
        if (start > 0) range.Move(TextUnit.Character, start);
        if (length > 0) range.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, length);
        range.Select();
        Thread.Sleep(150);
    }

    private AutomationElement WaitForWindow(Func<AutomationElement, bool> match, int seconds, string what)
    {
        var condition = new PropertyCondition(AutomationElement.ProcessIdProperty, _process.Id);
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (_process.HasExited) throw new InvalidOperationException($"{Target.AppName} exited (code {_process.ExitCode}) while waiting for {what}.");
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, condition))
            {
                try { if (match(window)) return window; }
                catch (ElementNotAvailableException) { }
            }
            Thread.Sleep(500);
        }
        throw new TimeoutException($"Timed out after {seconds} s waiting for {what}.");
    }

    /// <summary>
    /// One thing about the formatting of the selected text, or of the text at the caret, as UI
    /// Automation reports it: <c>bold</c> (yes, no), <c>bullet</c> (yes, no: any kind of list
    /// item) or <c>align</c> (left, centered, right, justified). "mixed" when the selection is
    /// not all one way, "unsupported" when the editor does not report it.
    /// </summary>
    public string StyleOf(string what)
    {
        var pattern = (TextPattern)Editor().GetCurrentPattern(TextPattern.Pattern);
        var selection = pattern.GetSelection();
        if (selection.Length == 0) return "no selection";
        var attribute = what switch
        {
            "bold" => TextPattern.FontWeightAttribute,
            "bullet" => TextPattern.BulletStyleAttribute,
            "align" => TextPattern.HorizontalTextAlignmentAttribute,
            _ => throw new FormatException($"'{what}' is not a style this tool reads (bold, bullet, align)."),
        };
        object value = selection[0].GetAttributeValue(attribute);
        if (ReferenceEquals(value, TextPattern.MixedAttributeValue)) return "mixed";
        if (ReferenceEquals(value, AutomationElement.NotSupported)) return "unsupported";
        int number = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
        return what switch
        {
            "bold" => number >= 600 ? "yes" : "no",
            "bullet" => number != 0 ? "yes" : "no",
            _ => number switch { 0 => "left", 1 => "centered", 2 => "right", 3 => "justified", _ => $"({number})" },
        };
    }

    /// <summary>
    /// The text of a control in the editor's window, found by automation id: a text box's value.
    /// Null when there is no such control or it has no value to read.
    /// </summary>
    public string? ValueOf(string automationId)
    {
        var element = _compose?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        if (element == null) return null;
        return element.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern) ? ((ValuePattern)pattern).Current.Value : null;
    }

    /// <summary>
    /// The item status of a control in the editor's window, found by automation id. Editor Test
    /// puts the kind and source of the editor's last message there ("Result Command").
    /// </summary>
    public string? ItemStatusOf(string automationId)
    {
        var element = _compose?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        return element?.Current.ItemStatus;
    }

    /// <summary>
    /// Whether a control found by automation id reports itself checked: "yes", "no", or null
    /// when there is no such control or it does not report a checked state at all (it has no
    /// toggle pattern). A menu item is in the tree only while its menu is open.
    /// </summary>
    public string? CheckedOf(string automationId)
    {
        var element = _compose?.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
        if (element == null) return null;
        return element.TryGetCurrentPattern(TogglePattern.Pattern, out object pattern)
            ? ((TogglePattern)pattern).Current.ToggleState == ToggleState.On ? "yes" : "no"
            : null;
    }

    public bool HasExited => _process.HasExited;

    public void Dispose()
    {
        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        _process.Dispose();
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, [Out] char[] text, int max);
}
