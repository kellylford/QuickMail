using QuickMail.Helpers;
using QuickMail.Resources;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Assign Shortcut window's text, now from Strings.resx (#1313, phase 2): the English word for
/// word, the conflict sentence with either kind of holder, the pseudo-language reading, and a scan of
/// the window's code. Windowless: only static helpers, the strings and the source file are used.
/// </summary>
public class KeyCaptureTextTests
{
    [Fact]
    public void TheConflictSentenceFitsACommandAndAView()
    {
        var (command, view) = WindowSourceScan.InUiCulture("en-US", () =>
            (KeyCaptureDialog.ConflictMessage("Reply"), KeyCaptureDialog.ConflictMessage("view \"Today\"")));
        Assert.Equal("⚠ Already assigned to: Reply. Select OK to reassign, Change to pick another, or Cancel to keep the existing binding.", command);
        Assert.Equal("⚠ Already assigned to: view \"Today\". Select OK to reassign, Change to pick another, or Cancel to keep the existing binding.", view);
    }

    [Fact]
    public void TheWindowKeepsItsEnglish()
    {
        var texts = WindowSourceScan.InUiCulture("en-US", () => new[]
        {
            Strings.KeyCapture_Title, Strings.KeyCapture_Cancel, Strings.KeyCapture_Ok, Strings.KeyCapture_Change,
            StringsHelper.Format(Strings.KeyCapture_GestureAndConflict, "Ctrl+K", "taken"),
        });
        Assert.Equal(["Assign Shortcut", "_Cancel", "_OK", "C_hange", "Ctrl+K. taken"], texts);
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () => new[]
        {
            KeyCaptureDialog.ConflictMessage("1"), Strings.KeyCapture_Title, Strings.KeyCapture_ListeningAgain,
            Strings.KeyCapture_ListeningHint, Strings.KeyCapture_Waiting,
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoAnnouncements() =>
        WindowSourceScan.AssertNoTypedEnglish("KeyCaptureDialog.xaml.cs", minimumCommands: 0, minimumAnnouncements: 2);
}
