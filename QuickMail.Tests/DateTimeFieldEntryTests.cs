using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using QuickMail.Controls;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Typing into the appointment editor's date and time fields (issue #570, and the appointment that
/// consequently saved on the wrong day in #519).
///
/// The fields open holding a fully formatted value — "Thursday, July 16, 2026" — so what the caret
/// and selection do when the user arrives decides whether the first keystroke replaces that value
/// or is appended to it. Appending produced "Thursday, July 16, 20268/3", which parses as nothing,
/// so <c>Commit</c> silently restored the old value: the field looked like it ignored typing, and
/// an appointment saved from it carried a date the user never entered.
///
/// The failure is invisible to inspection — the field still shows a perfectly good date afterwards
/// — which is why it is pinned here at the window level, driving the real control the editor uses.
/// </summary>
// Loads a real Window, so it joins the collection that serializes window-loading tests (#590).
[Collection("WpfTests")]
public class DateTimeFieldEntryTests
{
    private static readonly DateTime Start = new(2026, 7, 16, 9, 3, 0);

    /// <summary>What "8/3" means: a date typed with no year is in the current one, whatever year the field holds.</summary>
    private static DateTime AugustThird => new(DateTime.Today.Year, 8, 3);

    /// <summary>
    /// An open editor window that closes when the test ends, pass or fail, with the culture pinned
    /// for as long as it is open.
    ///
    /// <para>
    /// The control formats and parses with <see cref="CultureInfo.CurrentCulture"/>, so every
    /// literal below — "Thursday, July 16, 2026", and "8/3" meaning the third of August — is only
    /// true on an en-US machine. Measured under de-DE without this: the field reads
    /// "Donnerstag, 16. Juli 2026" and "8/3" commits the 8th of March. That is the ambient culture
    /// deciding the result, not the change under test, which is the same reason
    /// <see cref="DateTimeFieldParserTests"/> pins a culture on every case.
    /// </para>
    /// </summary>
    private sealed class Editor : IDisposable
    {
        private readonly CultureInfo _culture = Thread.CurrentThread.CurrentCulture;

        public EventEditorViewModel Vm { get; }
        public EventEditorWindow Window { get; }

        public Editor(string culture = "en-US")
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo(culture);
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
            Vm = new EventEditorViewModel(Start);
            Window = new EventEditorWindow(Vm);
            Window.Show();
        }

        public T Field<T>(string name) where T : class
        {
            var field = Window.FindName(name) as T;
            Assert.NotNull(field);
            return field!;
        }

        public void Dispose()
        {
            try { Window.Close(); }
            finally { Thread.CurrentThread.CurrentCulture = _culture; }
        }
    }

    /// <summary>
    /// Types text the way a keyboard user does: the first character replaces whatever is selected,
    /// and each one after it lands at the caret. Assigning <c>SelectedText</c> leaves the inserted
    /// character selected, so the caret is collapsed past it between keystrokes — without that,
    /// every character would overwrite the one before and only the last would survive.
    ///
    /// <para>
    /// This is a fair model of what a keystroke does to the text, but it does not go through the
    /// key pipeline — no <c>PreviewKeyDown</c>, no <c>PreviewTextInput</c>, no window-level
    /// handling. A character stolen before the TextBox ever sees it would not fail these tests.
    /// Driving real keystrokes needs the opt-in input suite (see <c>InputTests</c> in CLAUDE.md).
    /// </para>
    /// </summary>
    private static void Type(TextBox box, string text)
    {
        foreach (var ch in text)
        {
            box.SelectedText = ch.ToString();
            box.Select(box.SelectionStart + box.SelectionLength, 0);
        }
    }

    /// <summary>Moves focus onward, which is what commits a field the user tabs out of.</summary>
    private static void TabAway(Control field) =>
        field.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));

    [StaFact]
    public void EnteringADateField_SelectsTheValue_SoTypingReplacesIt()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartDateField");

        field.Focus();

        Assert.Equal("Thursday, July 16, 2026", field.Text);
        Assert.Equal(field.Text.Length, field.SelectionLength);
    }

    [StaFact]
    public void EnteringATimeField_SelectsTheValue_SoTypingReplacesIt()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartTimeField");

        field.Focus();

        Assert.NotEqual(0, field.Text.Length);
        Assert.Equal(field.Text.Length, field.SelectionLength);
    }

    [StaFact]
    public void TypingADate_ThenLeavingTheField_CommitsWhatWasTyped()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartDateField");

        field.Focus();
        Type(field, "8/3");
        TabAway(field);

        // The date the user typed, not the one the field opened on.
        Assert.Equal(AugustThird, editor.Vm.Start.Date);
        Assert.Equal(AugustThird.ToString("D", CultureInfo.CurrentCulture), field.Text);
    }

    [StaFact]
    public void TypingATime_ThenLeavingTheField_CommitsWhatWasTyped()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartTimeField");

        field.Focus();
        Type(field, "2:45 PM");
        TabAway(field);

        Assert.Equal(new TimeSpan(14, 45, 0), editor.Vm.Start.TimeOfDay);
    }

    /// <summary>
    /// The whole point of #570: an appointment saved straight after typing a date carries that
    /// date. Before the fix the typed text was appended, failed to parse, and the event was built
    /// from the value the editor opened on — so it landed on today and was not where the user
    /// went looking for it in the agenda (#519).
    /// </summary>
    [StaFact]
    public void SavingAfterTypingADate_BuildsTheEventOnTheTypedDate()
    {
        using var editor = new Editor();
        var title = editor.Field<TextBox>("TitleBox");
        var field = editor.Field<DateTimeField>("StartDateField");

        title.Text = "Dentist";
        field.Focus();
        Type(field, "8/3");
        TabAway(field);

        Assert.True(editor.Vm.TryBuildEvent(out var evt, out var error), error);
        var start = new DateTime(evt.StartTimeTicks!.Value, DateTimeKind.Utc).ToLocalTime();
        Assert.Equal(AugustThird, start.Date);
    }

    /// <summary>
    /// Focus coming BACK to a field that is part-way through an entry must not re-select it.
    ///
    /// Typing is uncommitted until Enter or focus loss, and a modal opened over the editor —
    /// Ctrl+Shift+P opens the command palette exactly this way — takes keyboard focus and gives it
    /// back without either happening. Selecting the half-typed text on the way back in would let
    /// the next keystroke wipe it: "August " then "3" becomes "3", read as the third of the month
    /// showing, and the appointment saves on a date nobody typed. That is the same silent failure
    /// as #570 itself, which is why selecting on entry is limited to the field's own formatted
    /// value.
    /// </summary>
    [StaFact]
    public void ReturningToAPartlyTypedField_LeavesWhatWasTypedAlone()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartDateField");

        field.Focus();
        Type(field, "Aug");

        // A modal that opens over the editor and closes again — the command palette's shape.
        var modal = new Window { Owner = editor.Window, Width = 100, Height = 100 };
        modal.Loaded += (_, _) => modal.Close();
        modal.ShowDialog();

        Assert.Equal("Aug", field.Text);
        Assert.Equal(0, field.SelectionLength);
        Assert.Equal(3, field.CaretIndex);

        // So the entry can be finished where it left off.
        Type(field, "ust 3");
        TabAway(field);
        Assert.Equal(AugustThird, editor.Vm.Start.Date);
    }

    /// <summary>
    /// Stepping keeps the reading it was given deliberately: the new value is left unselected with
    /// the caret at the end, so a screen reader speaks the value change and not a selection.
    /// </summary>
    [StaFact]
    public void SteppingWithAnArrow_LeavesTheValueUnselected()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartDateField");

        field.Focus();
        field.RaiseEvent(new KeyEventArgs(
            Keyboard.PrimaryDevice, PresentationSource.FromVisual(editor.Window), 0, Key.Up)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        Assert.Equal("Friday, July 17, 2026", field.Text);
        Assert.Equal(0, field.SelectionLength);
        Assert.Equal(field.Text.Length, field.CaretIndex);
    }

    // ── Text that is refused (#1596) ────────────────────────────────────────

    /// <summary>What was typed is put back as focus leaves, so nothing else would say that it was not used.</summary>
    [StaTheory]
    [InlineData("StartDateField", "flurb", "That date wasn't understood. The date is still Thursday, July 16, 2026.")]
    [InlineData("StartTimeField", "flurb", "That time wasn't understood. The time is still 9:15 AM.")]
    [InlineData("StartDateField", "", "This can't be blank. It is still Thursday, July 16, 2026.")]
    public void ARefusedEntryIsSaid(string name, string typed, string expected)
    {
        using var editor = new Editor();
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var field = editor.Field<DateTimeField>(name);
        InputTestWindow.PumpUntil(() => editor.Window.IsActive);
        field.Focus();
        field.Text = typed;

        TabAway(field);

        Assert.True(InputTestWindow.PumpUntil(() => speech.Heard.Count > 0), "nothing was said");
        // AM and PM can follow a narrow no-break space.
        Assert.Equal("Result: " + expected, Assert.Single(speech.Heard).ToString().Replace('\u202F', ' '));
    }

    [StaFact]
    public void AnEntryThatIsUnderstoodSaysNothing()
    {
        using var editor = new Editor();
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var field = editor.Field<DateTimeField>("StartDateField");
        InputTestWindow.PumpUntil(() => editor.Window.IsActive);
        field.Focus();
        Type(field, "8/3");

        TabAway(field);
        InputTestWindow.PumpUntil(() => speech.Heard.Count > 0, 500);

        Assert.Empty(speech.Heard);
        Assert.Equal(AugustThird.ToString("D", CultureInfo.CurrentCulture), field.Text);
    }

    /// <summary>
    /// These formats write a date or a time that the parser can't read back. A field that was only passed
    /// through is not an entry, so nothing is refused.
    /// </summary>
    [StaTheory]
    [InlineData("ja-JP", "StartDateField")]
    [InlineData("zh-CN", "StartDateField")]
    [InlineData("fr-CA", "StartTimeField")]
    [InlineData("ko-KR", "StartTimeField")]
    public void PassingThroughAFieldSaysNothing(string culture, string name)
    {
        using var editor = new Editor(culture);
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var field = editor.Field<DateTimeField>(name);
        InputTestWindow.PumpUntil(() => editor.Window.IsActive);
        field.Focus();
        var (text, value) = (field.Text, field.Value);

        Assert.False(PressEnter(field), "Enter was refused");
        TabAway(field);
        InputTestWindow.PumpUntil(() => speech.Heard.Count > 0, 500);

        Assert.Empty(speech.Heard);
        Assert.Equal(text, field.Text);
        Assert.Equal(value, field.Value);
    }

    /// <summary>Enter does not save on a refused entry, and says so once. The next Enter is free to save.</summary>
    [StaTheory]
    [InlineData("StartDateField")]
    [InlineData("StartTimeField")]
    public void EnterOnARefusedEntryIsStoppedAndSaidOnce(string name)
    {
        using var editor = new Editor();
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var field = editor.Field<DateTimeField>(name);
        InputTestWindow.PumpUntil(() => editor.Window.IsActive);
        field.Focus();
        field.Text = "flurb";

        Assert.True(PressEnter(field), "Enter was let through to Save");
        Assert.True(InputTestWindow.PumpUntil(() => speech.Heard.Count > 0), "nothing was said");
        // The value is selected, so that a correction replaces it.
        Assert.Equal(field.Text.Length, field.SelectionLength);
        Assert.False(PressEnter(field), "the second Enter was refused");
        TabAway(field);
        InputTestWindow.PumpUntil(() => speech.Heard.Count > 1, 500);

        Assert.Single(speech.Heard);
    }

    /// <summary>Presses Enter in the field alone, and returns whether the field kept it from the window.</summary>
    private static bool PressEnter(DateTimeField field)
    {
        var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(field)!, 0, Key.Enter)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        field.RaiseEvent(press);
        return press.Handled;
    }

    [StaFact]
    public void ACorrectionTypedAfterARefusalIsUsed()
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartDateField");
        field.Focus();
        Type(field, "flurb");
        Assert.True(PressEnter(field));

        Type(field, "8/3");

        Assert.False(PressEnter(field), "the correction was refused");
        Assert.Equal(AugustThird, editor.Vm.Start.Date);
    }

    // ── Saving without leaving the field (#1600) ─────────────────────────────

    /// <summary>Ctrl+Enter, the access key and the palette save with the field never told.</summary>
    [StaTheory]
    [InlineData("8/3", true, true)]
    [InlineData("8/3", true, false)]
    [InlineData("flurb", false, true)]
    [InlineData("flurb", false, false)]
    public void SavingUsesWhatIsStillBeingTyped(string typed, bool saves, bool byCommand)
    {
        using var editor = new Editor();
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        QuickMail.Models.CalendarEvent? saved = null;
        editor.Vm.Saved += evt => saved = evt;
        editor.Field<TextBox>("TitleBox").Text = "Dentist";
        var field = editor.Field<DateTimeField>("StartDateField");
        InputTestWindow.PumpUntil(() => editor.Window.IsActive);
        field.Focus();
        Type(field, typed);

        // Ctrl+Enter and the palette run the command. An access key raises the click, and focus stays in the field.
        if (byCommand) editor.Window.Commands.FindById("editor.save")!.Execute();
        else Click(editor.Field<Button>("SaveButton"));
        InputTestWindow.PumpUntil(() => speech.Heard.Count > 0, 500);

        if (saves)
        {
            var start = new DateTime(saved!.StartTimeTicks!.Value, DateTimeKind.Utc).ToLocalTime();
            Assert.Equal(AugustThird, start.Date);
        }
        else
        {
            Assert.Null(saved);
            Assert.True(editor.Window.IsVisible);
            Assert.Contains("That date wasn't understood.", Assert.Single(speech.Heard).ToString());
        }
    }

    [StaTheory]
    [InlineData("8/3", true, true)]
    [InlineData("8/3", true, false)]
    [InlineData("flurb", false, true)]
    [InlineData("flurb", false, false)]
    public void GoingToADateUsesWhatIsStillBeingTyped(string typed, bool goes, bool byCommand)
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US");
        WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
        var vm = new GoToDateViewModel(Start.Date);
        DateTime? went = null;
        vm.Saved += date => went = date;
        var window = new GoToDateWindow(vm);
        try
        {
            window.Show();
            var field = (DateTimeField)window.FindName("DateField");
            field.Focus();
            Type(field, typed);

            if (byCommand) window.Commands.FindById("gotodate.confirm")!.Execute();
            else Click((Button)window.FindName("GoButton"));

            Assert.Equal(goes ? AugustThird : null, went?.Date);
            Assert.Equal(!goes, window.IsVisible);
        }
        finally
        {
            window.Close();
            Thread.CurrentThread.CurrentCulture = culture;
        }
    }

    [StaTheory]
    [InlineData("8/3", true)]
    [InlineData("flurb", false)]
    public void SearchingUsesWhatIsStillBeingTyped(string typed, bool searches)
    {
        using var search = new Search();
        Type(search.ReceivedFrom, typed);

        Click((Button)search.Window.FindName("SearchButton"));

        Assert.Equal(searches ? 1 : 0, search.Requests);
        Assert.Equal(searches ? AugustThird : null, search.Vm.ReceivedFrom);
    }

    /// <summary>Clear moves focus, and leaving the field must not put the date back that was being typed.</summary>
    [StaTheory]
    [InlineData("8/3")]
    [InlineData("flurb")]
    public void ClearingTheSearchDropsWhatIsStillBeingTyped(string typed)
    {
        using var search = new Search();
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        Type(search.ReceivedFrom, typed);

        search.Window.Commands.FindById("advancedSearch.clear")!.Execute();
        InputTestWindow.PumpUntil(() => speech.Heard.Count > 0, 500);

        Assert.Equal("", search.ReceivedFrom.Text);
        Assert.Null(search.Vm.ReceivedFrom);
        Assert.Empty(speech.Heard);
    }

    /// <summary>The press is stopped while focus is still in the field, and so is the second of a double-click.</summary>
    [StaTheory]
    [InlineData("8/3", false)]
    [InlineData("flurb", true)]
    public void PressingSaveWithTheMouseStopsAtARefusedEntry(string typed, bool stopped)
    {
        using var editor = new Editor();
        var field = editor.Field<DateTimeField>("StartDateField");
        field.Focus();
        Type(field, typed);
        var press = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };

        editor.Field<Button>("SaveButton").RaiseEvent(press);

        Assert.Equal(stopped, press.Handled);
        Assert.True(field.IsFocused);
    }

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>An open Advanced Search window with focus in Received from.</summary>
    private sealed class Search : IDisposable
    {
        private readonly CultureInfo _culture = Thread.CurrentThread.CurrentCulture;

        public AdvancedSearchViewModel Vm { get; }
        public AdvancedSearchWindow Window { get; }
        public DateTimeField ReceivedFrom { get; }
        public int Requests { get; private set; }

        public Search()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US");
            WpfTestHost.EnsureStyles("AccessibleStyles", "ThemedControls");
            Vm = new AdvancedSearchViewModel([(Guid.NewGuid(), "Work")], "Inbox", null);
            Vm.SearchRequested += _ => Requests++;
            Window = new AdvancedSearchWindow(Vm);
            Window.Show();
            InputTestWindow.PumpUntil(() => Window.IsActive);
            ReceivedFrom = (DateTimeField)Window.FindName("FromDateField");
            ReceivedFrom.Focus();
        }

        public void Dispose()
        {
            try { Window.Close(); }
            finally { Thread.CurrentThread.CurrentCulture = _culture; }
        }
    }

    /// <summary>With Cancel, the window has gone by then.</summary>
    [StaFact]
    public void NothingIsSaidOfAWindowThatHasClosed()
    {
        using var editor = new Editor();
        using var speech = new SpeechRecorder(System.Windows.Threading.Dispatcher.CurrentDispatcher);
        var field = editor.Field<DateTimeField>("StartDateField");
        field.Focus();
        field.Text = "flurb";

        TabAway(field);
        editor.Window.Close();
        InputTestWindow.PumpUntil(() => speech.Heard.Count > 0, 500);

        Assert.Empty(speech.Heard);
    }
}
