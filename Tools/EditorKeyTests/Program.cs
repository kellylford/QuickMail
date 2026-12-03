using System.Diagnostics;
using System.Text;

namespace EditorKeyTests;

/// <summary>
/// Runs the message editor's keyboard cases against a published QuickMail.
///
///   EditorKeyTests --exe path\QuickMail.exe --profile path\fixture-profile
///                  [--cases dir-or-file] [--report out.md] [--label "no screen reader"]
///                  [--filter text] [--modes plain,html] [--delay 60]
///
/// Exit code 0 when every case passed, 1 when any failed, 2 when the run could not start.
/// </summary>
internal static class Program
{
    private sealed record Result(Case Case, string Mode, List<string> Failures, double Seconds);

    private static string _exe = string.Empty;
    private static string _profileTemplate = string.Empty;
    private static App? _app;
    // Whether UI Automation's text for each editor ends with the mark that ends the document,
    // learned from that editor when its body is empty. Once known it is required: an editor
    // that reports "x" where it should report "x" and the mark is not passed over.
    private static readonly Dictionary<string, bool> _finalMark = new();
    private static readonly List<string> _warnings = new();

    // Off (--no-restart) only when hunting a fault: the app's log then covers the whole run.
    private static bool _restartAfterFailure = true;

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        string casesPath = Path.Combine(AppContext.BaseDirectory, "cases");
        string? reportPath = null, filter = null;
        string label = "no screen reader";
        string[]? onlyModes = null;
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
            switch (args[i])
            {
                case "--exe": _exe = Path.GetFullPath(Next()); break;
                case "--profile": _profileTemplate = Path.GetFullPath(Next()); break;
                case "--target":
                {
                    string key = Next();
                    var target = Target.All.FirstOrDefault(t => t.Key == key);
                    if (target == null) { Console.Error.WriteLine($"Unknown target {key}: {string.Join(", ", Target.All.Select(t => t.Key))}"); return 2; }
                    App.Target = target;
                    break;
                }
                case "--cases": casesPath = Path.GetFullPath(Next()); break;
                case "--report": reportPath = Path.GetFullPath(Next()); break;
                case "--label": label = Next(); break;
                case "--filter": filter = Next(); break;
                case "--modes": onlyModes = Next().Split(',', StringSplitOptions.RemoveEmptyEntries); break;
                case "--hold": Keyboard.HoldMs = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                case "--old-build": App.AllowEditorByName = true; break;
                case "--no-restart": _restartAfterFailure = false; break;
                case "--delay": Keyboard.KeyDelayMs = int.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
                default: Console.Error.WriteLine($"Unknown argument {args[i]}"); return 2;
            }
        }
        // Only QuickMail needs a profile: the setting that turns the editor on is in it.
        bool profileOk = App.Target == Target.QuickMail ? Directory.Exists(_profileTemplate) : _profileTemplate.Length == 0 || Directory.Exists(_profileTemplate);
        if (!File.Exists(_exe) || !profileOk)
        {
            Console.Error.WriteLine("Usage: EditorKeyTests --exe <QuickMail.exe> --profile <fixture profile folder> [--target quickmail|editortest] [--cases <dir>] [--report <file.md>] [--label <text>] [--filter <text>] [--modes plain,markdown,html] [--delay <ms>]");
            return 2;
        }

        List<Case> cases;
        try
        {
            cases = CaseFile.Load(casesPath);
        }
        catch (Exception ex) when (ex is FormatException or IOException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
        int all = cases.Count;
        cases = cases.Where(c => c.Targets.Contains(App.Target.Key)).ToList();
        Console.WriteLine($"Target: {App.Target.AppName}; {cases.Count} of {all} cases are for it.");
        if (cases.Count == 0)
        {
            Console.Error.WriteLine($"No case in {casesPath} is for {App.Target.AppName}.");
            return 2;
        }
        if (filter != null)
            cases = cases.Where(c => c.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                                     || c.File.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        Console.WriteLine($"{cases.Count} cases from {casesPath}; label: {label}");
        if (cases.Count == 0)
        {
            Console.Error.WriteLine("No case matches; nothing was run.");
            return 2;
        }

        // A case runs in each of its formats that the app has (and that --modes asked for).
        bool Runs(string mode) => App.Target.Modes.Contains(mode) && (onlyModes == null || onlyModes.Contains(mode));
        var results = new List<Result>();
        int restarts = 0;
        try
        {
            StartApp();
            foreach (var testCase in cases)
            {
                foreach (var mode in testCase.Modes)
                {
                    if (!Runs(mode)) continue;
                    var watch = Stopwatch.StartNew();
                    var failures = new List<string>();
                    try
                    {
                        if (testCase.Fresh) StartApp();
                        RunCase(testCase, mode, failures);
                    }
#pragma warning disable CA1031 // a case that throws is a failed case, whatever it threw; the run goes on
                    catch (Exception ex)
#pragma warning restore CA1031
                    {
                        failures.Add($"stopped: {ex.GetType().Name}: {ex.Message}");
                    }
                    results.Add(new Result(testCase, mode, failures, watch.Elapsed.TotalSeconds));
                    Console.WriteLine($"{(failures.Count == 0 ? "PASS" : "FAIL")}  [{mode}] {testCase.Name}");
                    foreach (var failure in failures) Console.WriteLine($"        {failure}");

                    // After a failure the window may be in any state (a dialog open, focus
                    // gone). The next case starts from a fresh QuickMail, so one fault cannot
                    // pass for many, or hide them.
                    bool last = ReferenceEquals(testCase, cases[^1]) && mode == testCase.Modes.Last(Runs);
                    if (failures.Count > 0 && !last && _restartAfterFailure)
                    {
                        restarts++;
                        StartApp();
                    }
                }
            }
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            Console.Error.WriteLine($"The run could not go on: {ex.Message}");
            WriteReport(reportPath, label, results, restarts, aborted: ex.Message);
            return 2;
        }
        finally
        {
            _app?.Dispose();
        }

        WriteReport(reportPath, label, results, restarts, aborted: null);
        int failed = results.Count(r => r.Failures.Count > 0);
        Console.WriteLine($"{results.Count - failed} passed, {failed} failed, of {results.Count}.");
        return failed == 0 ? 0 : 1;
    }

    private static void StartApp()
    {
        _app?.Dispose();
        // A fresh copy of the profile each time: nothing a case did carries over.
        string profile = Path.Combine(Path.GetTempPath(), "qm-keytests-profile");
        _logFile = Path.Combine(profile, "quickmail.log");
        _logMark = 0;
        if (Directory.Exists(profile)) Directory.Delete(profile, recursive: true);
        if (_profileTemplate.Length > 0) CopyDirectory(_profileTemplate, profile);
        else Directory.CreateDirectory(profile);
        _app = App.Start(_exe, profile);
        _app.OpenNewMessage();

        // What was learned about each editor's final mark is kept across restarts: it is a fact
        // about the control, and a case that starts in a new window may read the HTML editor
        // for the first time with text already in it.
        Read(); // learns the plain editor's final mark from its empty body
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(from)) CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    // ── Reading the editor ───────────────────────────────────────────────────

    private static EditorState Read()
    {
        var state = _app!.Read();
        string editor = _app.VisibleEditorId;
        if (!_finalMark.TryGetValue(editor, out bool mark))
        {
            // Only an empty body can say: its text is nothing, or the mark alone.
            if (state.Text.Length == 0) _finalMark[editor] = false;
            else if (state.Text == "\n") _finalMark[editor] = mark = true;
            else if (_finalMark.Count > 0)
            {
                // Read for the first time with text in it (a case that switches format with
                // text in the body, run before any case that starts in this editor). Both
                // editors are the same control, so what the other one taught is used; the
                // requirement below still applies from here on.
                _finalMark[editor] = mark = _finalMark.Values.First();
            }
            else throw new InvalidOperationException(
                $"The {editor} editor was first read with text in it ({CaseFile.Show(state.Text)}); it has to be read empty once, to learn how its text ends.");
        }
        if (!mark) return state;
        if (!state.Text.EndsWith('\n'))
            throw new InvalidOperationException($"The {editor} editor's text has lost the mark that ends it: {CaseFile.Show(state.Text)}.");
        string text = state.Text[..^1];
        int start = Math.Min(state.SelectionStart, text.Length);
        return new EditorState(text, start, Math.Min(state.SelectionLength, text.Length - start));
    }

    private static string CurrentMode()
    {
        string title = _app!.ComposeTitle;
        return title.Contains("- HTML -", StringComparison.Ordinal) ? "html"
            : title.Contains("- Markdown -", StringComparison.Ordinal) ? "markdown"
            : title.Contains("- Plain Text -", StringComparison.Ordinal) ? "plain"
            : $"unknown ({title})";
    }

    // ── Setting up ───────────────────────────────────────────────────────────

    /// <summary>
    /// Empties the body with Ctrl+A and Delete, and checks that it is empty. Those are keys under
    /// test too, so a failure here is a failure of the case, never something to retry past.
    /// </summary>
    private static void ClearBody()
    {
        if (Read().Text.Length == 0) return;
        Keyboard.Send("^a{DELETE}");
        Thread.Sleep(150);
        var after = Read();
        if (after.Text.Length != 0)
            throw new InvalidOperationException($"Ctrl+A, Delete did not empty the body; it holds {CaseFile.Show(after.Text)}.");
    }

    private static void SwitchTo(string mode)
    {
        if (CurrentMode() == mode) return;
        // An empty body switches without the "formatting will be lost" question.
        ClearBody();
        Keyboard.Send(mode switch { "plain" => "^+1", "markdown" => "^+2", _ => "^+3" });
        for (int i = 0; i < 20 && CurrentMode() != mode; i++) Thread.Sleep(250);
        if (CurrentMode() != mode) throw new InvalidOperationException($"Could not switch to {mode}; the window says {CurrentMode()}.");
        Thread.Sleep(600);
    }

    /// <summary>
    /// Puts text in the body by typing it, a key at a time, and checks it arrived exactly.
    /// Typing is the one thing every case depends on anyway; pasting would lean on Ctrl+V and
    /// the clipboard, which are under test and can be held by other programs.
    /// </summary>
    private static void TypeBody(string text)
    {
        if (text.Length == 0) return;
        Keyboard.Type(text);
        Thread.Sleep(200);
        string now = Read().Text;
        if (now != text)
            throw new InvalidOperationException($"Typing the case's text gave {CaseFile.Show(now)}, not {CaseFile.Show(text)}.");
    }

    // ── Running a case ───────────────────────────────────────────────────────

    private static void RunCase(Case testCase, string mode, List<string> failures)
    {
        if (_app!.HasExited) throw new InvalidOperationException($"{App.Target.AppName} is not running.");
        // A case that read a second window and passed must have gone back to the main one.
        // If it did not, the cases after it would read a window that may be gone.
        if (!_app.AttendsMain)
            throw new InvalidOperationException("The case before this one ended while reading a second window ('attend'); it must end with 'attend: main'.");
        SwitchTo(mode);
        ClearBody();

        foreach (var step in testCase.Steps)
        {
            string where = $"line {step.Line}, {step.Verb}";
            // "Since the last key" starts at every step that sends input or moves the caret, not
            // only keys: and type:, so an announcement check never reads back past one of them.
            if (step.Verb is "text" or "markdown" or "caret" or "keys" or "type" or "window" or "typing-works")
                _logMark = LogLength();
            switch (step.Verb)
            {
                case "text":
                    ClearBody();
                    TypeBody(CaseFile.Unescape(step.Argument));
                    break;

                case "markdown":
                    // A formatted body: written as Markdown, carried into HTML mode.
                    if (mode != "html") throw new FormatException($"{where}: 'markdown' sets up an HTML body; the case must be 'modes: html'.");
                    SwitchTo("markdown");
                    TypeBody(CaseFile.Unescape(step.Argument));
                    Keyboard.Send("^+3");
                    for (int i = 0; i < 20 && CurrentMode() != "html"; i++) Thread.Sleep(250);
                    Thread.Sleep(1200);
                    break;

                case "caret":
                {
                    var (start, length) = CaseFile.Place(step.Argument, Read().Text);
                    _app.Select(start, length);
                    var now = Read();
                    if (now.SelectionStart != start || now.SelectionLength != length)
                        throw new InvalidOperationException($"{where}: could not put the caret at {step.Argument} (it is at {now.SelectionStart}, length {now.SelectionLength}).");
                    break;
                }

                case "keys":
                    Keyboard.Send(step.Argument);
                    Thread.Sleep(120);
                    break;

                case "type":
                    Keyboard.Type(CaseFile.Unescape(step.Argument));
                    Thread.Sleep(120);
                    break;

                case "window":
                    // "main" or "message": switch windows, as with Alt+Tab or the taskbar.
                    _app.SwitchToWindow(message: step.Argument == "message");
                    break;

                case "attend":
                    // Editor Test only: read another window of the app from here on, or
                    // "main" again. Nothing is brought to the front.
                    _app.Attend(step.Argument);
                    break;

                case "wait":
                    Thread.Sleep((int)(double.Parse(step.Argument, System.Globalization.CultureInfo.InvariantCulture) * 1000));
                    break;

                case "caret-is":
                {
                    var state = Read();
                    var (start, _) = CaseFile.Place(step.Argument, state.Text);
                    if (state.SelectionLength != 0 || state.SelectionStart != start)
                        failures.Add($"{where}: caret should be {step.Argument} (offset {start}); it is {Describe(state)}.");
                    break;
                }

                case "selection-is":
                {
                    var state = Read();
                    string expected = CaseFile.Unescape(step.Argument.Trim().Trim('"'));
                    if (state.Selected != expected)
                        failures.Add($"{where}: selection should be {CaseFile.Show(expected)}; it is {Describe(state)}.");
                    break;
                }

                case "text-is":
                {
                    var state = Read();
                    string expected = CaseFile.Unescape(step.Argument);
                    if (state.Text != expected)
                        failures.Add($"{where}: text should be {CaseFile.Show(expected)}; it is {CaseFile.Show(state.Text)}.");
                    break;
                }

                case "mode-is":
                    if (CurrentMode() != step.Argument)
                        failures.Add($"{where}: the format should be {step.Argument}; the window says {CurrentMode()}.");
                    break;

                case "front-is":
                {
                    // Waited for: a window's title can follow the key by a moment.
                    string title = Until(App.ForegroundTitle, t => t.Contains(step.Argument, StringComparison.OrdinalIgnoreCase));
                    if (!title.Contains(step.Argument, StringComparison.OrdinalIgnoreCase))
                        failures.Add($"{where}: the window in front should be '{step.Argument}'; it is '{title}'.");
                    break;
                }

                case "focus-is":
                {
                    var (name, className, id) = App.Focused();
                    if (step.Argument.StartsWith('#'))
                    {
                        // By automation id, exactly: a name can be shared, or be part of another.
                        if (id != step.Argument[1..])
                            failures.Add($"{where}: focus should be on {step.Argument}; it is on '{name}' ({className}{(id.Length > 0 ? " #" + id : string.Empty)}).");
                    }
                    else if (step.Argument == App.Target.EditorName)
                    {
                        // The two editors share this name: it must be the one that is showing.
                        if (!OnTheEditor(name, id))
                            failures.Add($"{where}: focus should be on the message body ({_app.VisibleEditorId}); it is on '{name}' ({className}{(id.Length > 0 ? " #" + id : string.Empty)}).");
                    }
                    else if (!name.Contains(step.Argument, StringComparison.OrdinalIgnoreCase))
                    {
                        failures.Add($"{where}: focus should be on '{step.Argument}'; it is on '{name}' ({className}).");
                    }
                    break;
                }

                case "typing-works":
                {
                    // Two things, both required. First, before any key is pressed: focus is
                    // reported on the editor that is showing. QuickMail mends focus on the first
                    // key, so typing alone can succeed from a state in which a screen reader
                    // user was left on a nameless pane. Second: a typed letter arrives. A focus
                    // report alone has been wrong before.
                    var (name, className, id) = App.Focused();
                    if (!OnTheEditor(name, id))
                        failures.Add($"{where}: before typing, focus should be on the message body ({_app.VisibleEditorId}); it is on '{name}' ({className}{(id.Length > 0 ? " #" + id : string.Empty)}); in front: '{App.ForegroundTitle()}'.");

                    var before = Read();
                    Keyboard.Type("q");
                    Thread.Sleep(200);
                    var after = Read();
                    string expected = before.Text[..before.SelectionStart] + "q" + before.Text[(before.SelectionStart + before.SelectionLength)..];
                    if (after.Text != expected)
                        failures.Add($"{where}: a typed letter did not arrive. Text was {CaseFile.Show(before.Text)}, is {CaseFile.Show(after.Text)}. " +
                                     $"Focus is reported on '{name}' ({className}); in front: '{App.ForegroundTitle()}'.");
                    else
                        Keyboard.Send("{BACKSPACE}");
                    break;
                }

                case "style-is":
                {
                    // "bold yes", "bullet no", "align left": the formatting of the selection, or
                    // of the text at the caret, read through UI Automation. The text alone cannot
                    // show that a word is bold or a line is centered.
                    var parts = step.Argument.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2) throw new FormatException($"{where}: write 'style-is: bold yes' (bold, bullet or align, then the value).");
                    string actual = _app.StyleOf(parts[0]);
                    if (actual != parts[1])
                        failures.Add($"{where}: {parts[0]} should be {parts[1]}; it is {actual}.");
                    break;
                }

                case "announced":
                case "announced-as":
                {
                    // QuickMail only. What QuickMail gave to its announcement call since the last
                    // step that sent input, read from its debug log, where every announcement that
                    // passed the user's settings is written with how it was made. It is what a
                    // screen reader is handed, not what one says.
                    //   announced: Bold on
                    //   announced-as: Result interrupt Bold on      (category, then interrupt or at-once)
                    // Either way the text must have been announced exactly once.
                    if (!File.Exists(_logFile)) { failures.Add($"{where}: QuickMail's debug log was not found at {_logFile}."); break; }
                    string expected = step.Argument;
                    string? category = null;
                    bool? interrupt = null;
                    if (step.Verb == "announced-as")
                    {
                        var parts = step.Argument.Split(' ', 3);
                        if (parts.Length < 3 || parts[1] is not ("interrupt" or "at-once"))
                            throw new FormatException($"{where}: write 'announced-as: Result interrupt Bold on' (the category, then interrupt or at-once, then the text).");
                        category = parts[0];
                        interrupt = parts[1] == "interrupt";
                        expected = parts[2];
                    }
                    var said = Until(AnnouncedSinceMark, list => list.Any(a => a.Text == expected));
                    var matches = said.Where(a => a.Text == expected).ToList();
                    string all = said.Count == 0 ? "nothing" : string.Join(", ", said.Select(a => $"'{a.Text}'"));
                    if (matches.Count == 0)
                        failures.Add($"{where}: QuickMail should have announced '{expected}'; since the last key it announced {all}.");
                    else if (matches.Count > 1)
                        failures.Add($"{where}: QuickMail announced '{expected}' {matches.Count} times; once was expected. Since the last key it announced {all}.");
                    else if (category != null && (matches[0].Category != category || matches[0].Interrupt != interrupt))
                        failures.Add($"{where}: '{expected}' should have been announced as {category}, {(interrupt == true ? "interrupt" : "at-once")}; it was {matches[0].Category}, {(matches[0].Interrupt ? "interrupt" : "at-once")}.");
                    break;
                }

                case "not-announced":
                {
                    // Given two seconds to arrive (a result can wait for the app to be idle), and
                    // it must not have. With text: no announcement containing it.
                    if (!File.Exists(_logFile)) { failures.Add($"{where}: QuickMail's debug log was not found at {_logFile}."); break; }
                    Thread.Sleep(2000);
                    var said = AnnouncedSinceMark();
                    bool heard = step.Argument.Length == 0
                        ? said.Count > 0
                        : said.Any(a => a.Text.Contains(step.Argument, StringComparison.Ordinal));
                    if (heard)
                        failures.Add($"{where}: QuickMail should not have announced {(step.Argument.Length == 0 ? "anything" : $"'{step.Argument}'")}; since the last key it announced {string.Join(", ", said.Select(a => $"'{a.Text}'"))}.");
                    break;
                }

                case "checked-is":
                {
                    // "#ViewMarkdown yes": the control with that automation id reports itself
                    // checked (yes) or not (no), through its toggle state, which is what a
                    // screen reader is given. A menu item can be found only while its menu is open.
                    var parts = step.Argument.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length != 2) { failures.Add($"{where}: checked-is needs an id and yes or no."); break; }
                    string id = parts[0].TrimStart('#'), expected = parts[1];
                    string? actual = Until(() => _app.CheckedOf(id), v => v == expected);
                    if (actual != expected)
                        failures.Add($"{where}: #{id} should report checked '{expected}'; it reports '{actual ?? "no checked state, or was not found"}'.");
                    break;
                }

                case "said-is":
                {
                    // "Result Command", "Result Key", "Location Caret", "Hint Command": the kind
                    // and the source of the editor's last message, which Editor Test puts in its
                    // status box's item status. The words alone cannot tell a result from a hint.
                    string expected = step.Argument.Trim();
                    string? actual = Until(() => _app.ItemStatusOf("StatusBox"), v => v == expected);
                    if (actual != expected)
                        failures.Add($"{where}: the last message should be '{expected}'; it is '{actual ?? "(nothing)"}'.");
                    break;
                }

                case "value-is":
                {
                    // "#TitleBox some text": the text a field holds. With 'type', this is how
                    // focus on a field other than the editor is proven: the typed text is in it.
                    int space = step.Argument.IndexOf(' ');
                    string field = (space < 0 ? step.Argument : step.Argument[..space]).TrimStart('#');
                    string expected = space < 0 ? string.Empty : CaseFile.Unescape(step.Argument[(space + 1)..].Trim().Trim('"'));
                    // Waited for: the editor reports some things a moment after the key (where
                    // the caret now is), and a fixed pause before reading would pass or fail
                    // with the speed of the machine.
                    string? actual = Until(() => _app.ValueOf(field), v => v == expected);
                    if (actual != expected)
                        failures.Add($"{where}: #{field} should hold {CaseFile.Show(expected)}; it {(actual == null ? "was not found or has no value" : "holds " + CaseFile.Show(actual))}.");
                    break;
                }

                case "markdown-is":
                {
                    if (CurrentMode() != "html") throw new FormatException($"{where}: 'markdown-is' reads an HTML body back as Markdown; the message is in {CurrentMode()}.");
                    Keyboard.Send("^+2");
                    for (int i = 0; i < 20 && CurrentMode() != "markdown"; i++) Thread.Sleep(250);
                    Thread.Sleep(600);
                    string expected = CaseFile.Unescape(step.Argument);
                    string actual = Read().Text;
                    if (actual != expected)
                        failures.Add($"{where}: as Markdown it should be {CaseFile.Show(expected)}; it is {CaseFile.Show(actual)}.");
                    Keyboard.Send("^+3");
                    for (int i = 0; i < 20 && CurrentMode() != "html"; i++) Thread.Sleep(250);
                    Thread.Sleep(1000);
                    break;
                }

                default:
                    throw new FormatException($"{where}: not a step.");
            }
        }
    }

    private static string _logFile = string.Empty;
    private static long _logMark;

    private static long LogLength()
    {
        try { return File.Exists(_logFile) ? new FileInfo(_logFile).Length : 0; }
        catch (IOException) { return _logMark; }
    }

    /// <summary>
    /// What QuickMail has announced since the last key, in order: the text of each "[UIA]
    /// Announce" line its debug log has gained. The app has the log open, so it is read shared.
    /// </summary>
    private sealed record Announcement(string Text, string Category, bool Interrupt);

    private static List<Announcement> AnnouncedSinceMark()
    {
        var found = new List<Announcement>();
        if (!File.Exists(_logFile)) return found;
        try
        {
            using var stream = new FileStream(_logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.Seek(Math.Min(_logMark, stream.Length), SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            const string marker = "[UIA] Announce: element=";
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!line.Contains(marker, StringComparison.Ordinal)) continue;
                int start = line.IndexOf("text='", StringComparison.Ordinal);
                int end = line.LastIndexOf('\'');
                if (start < 0 || end < start + 5) continue;
                string text = end > start + 6 ? line.Substring(start + 6, end - start - 6) : string.Empty;
                found.Add(new Announcement(text, Field(line, "category=", start), Field(line, "interrupt=", start) == "True"));
            }
        }
        catch (IOException)
        {
            // Being written this instant: the caller reads again.
        }
        return found;
    }

    /// <summary>The word after <paramref name="name"/> in a log line, looked for before the text begins.</summary>
    private static string Field(string line, string name, int before)
    {
        int at = line.LastIndexOf(name, before, StringComparison.Ordinal);
        if (at < 0) return string.Empty;
        int from = at + name.Length;
        int to = line.IndexOf(' ', from);
        return to < 0 ? line[from..] : line[from..to];
    }

    /// <summary>
    /// Reads until the value is the one wanted, for up to three seconds, and returns the last
    /// value read. A check made this way passes as soon as it can and fails only when the value
    /// never arrives.
    /// </summary>
    private static T Until<T>(Func<T> read, Func<T, bool> wanted)
    {
        var deadline = DateTime.UtcNow.AddSeconds(3);
        T value = read();
        while (!wanted(value) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(100);
            value = read();
        }
        return value;
    }

    /// <summary>
    /// True when the focused element is the editor that is showing: by its id, or, for a build
    /// from before the editors had ids (--old-build), by the name the two editors share.
    /// </summary>
    private static bool OnTheEditor(string name, string id) =>
        App.AllowEditorByName ? name == App.Target.EditorName : id == _app!.VisibleEditorId;

    private static string Describe(EditorState state)
    {
        string before = state.Text[..state.SelectionStart];
        string after = state.Text[(state.SelectionStart + state.SelectionLength)..];
        return state.SelectionLength == 0
            ? $"at offset {state.SelectionStart}: {CaseFile.Show(before + "|" + after)}"
            : $"a selection of {CaseFile.Show(state.Selected)} at offset {state.SelectionStart} in {CaseFile.Show(state.Text)}";
    }

    // ── The report ───────────────────────────────────────────────────────────

    private static void WriteReport(string? path, string label, List<Result> results, int restarts, string? aborted)
    {
        if (path == null) return;
        var sb = new StringBuilder();
        int failed = results.Count(r => r.Failures.Count > 0);
        sb.AppendLine($"# Editor keyboard tests: {App.Target.AppName}");
        sb.AppendLine();
        sb.AppendLine($"- Run: {DateTime.Now:yyyy-MM-dd HH:mm}, {label}");
        sb.AppendLine($"- {App.Target.AppName}: `{_exe}` ({FileVersionInfo.GetVersionInfo(_exe).ProductVersion})");
        sb.AppendLine($"- Result: **{results.Count - failed} passed, {failed} failed, of {results.Count}**" +
                      (restarts > 0 ? $" ({App.Target.AppName} restarted {restarts} times, once after each failure)" : string.Empty));
        if (aborted != null) sb.AppendLine($"- **The run stopped early:** {aborted}");
        sb.AppendLine();

        if (failed > 0)
        {
            sb.AppendLine("## Failures");
            sb.AppendLine();
            foreach (var r in results.Where(r => r.Failures.Count > 0))
            {
                sb.AppendLine($"- **[{r.Mode}] {r.Case.Name}** ({r.Case.File})");
                foreach (var failure in r.Failures) sb.AppendLine($"  - {failure}");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## Every case");
        sb.AppendLine();
        sb.AppendLine("| Case | Plain Text | Markdown | HTML |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var group in results.GroupBy(r => r.Case))
        {
            string Cell(string mode)
            {
                var r = group.FirstOrDefault(x => x.Mode == mode);
                return r == null ? "not run" : r.Failures.Count == 0 ? "pass" : "FAIL";
            }
            sb.AppendLine($"| {group.Key.Name} | {Cell("plain")} | {Cell("markdown")} | {Cell("html")} |");
        }

        if (_warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Notes from the run");
            sb.AppendLine();
            foreach (var group in _warnings.GroupBy(w => w)) sb.AppendLine($"- {group.Key} ({group.Count()} times)");
        }

        var judgments = results.Select(r => r.Case).Distinct().Where(c => c.Judgment != null).ToList();
        if (judgments.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## Expected results that are judgment calls");
            sb.AppendLine();
            foreach (var c in judgments) sb.AppendLine($"- **{c.Name}**: {c.Judgment}");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine($"Report: {path}");
    }
}
