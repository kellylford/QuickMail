using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Go to date window's text, now from Strings.resx (#1313, phase 2): the English word for word,
/// the pseudo-language reading, and a scan of the window's code for a literal palette title or
/// announcement. Windowless: only the view model, the strings and the source file are used.
/// </summary>
public class GoToDateTextTests
{
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var ui = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        try { return body(); }
        finally { CultureInfo.CurrentUICulture = ui; }
    }

    private static string ChooseADateAnnouncement()
    {
        var vm = new GoToDateViewModel(DateTime.Today) { SelectedDate = null };
        string? said = null;
        vm.AnnouncementRequested += (text, category) =>
        {
            Assert.Equal(AnnouncementCategory.Result, category);
            said = text;
        };
        vm.ConfirmCommand.Execute(null);
        Assert.NotNull(said);
        return said!;
    }

    [Fact]
    public void GoWithNoDateAsksForOne() =>
        Assert.Equal("Choose a date first.", With("en-US", ChooseADateAnnouncement));

    [Fact]
    public void TheWindowKeepsItsEnglish()
    {
        var (title, hint, command) = With("en-US", () => (Strings.GoToDate_Title, Strings.GoToDate_Hint, Strings.GoToDate_CommandGo));
        Assert.Equal("Go to date", title);
        Assert.Equal("Type a date or use the arrow keys to change it, then press Go. Press Escape to cancel.", hint);
        Assert.Equal("Go to Date", command);
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = With(UiLanguage.PseudoLocale, () => new[] { ChooseADateAnnouncement(), Strings.GoToDate_Hint });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "GoToDateWindow.xaml.cs"));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "English typed into GoToDateWindow.xaml.cs: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= 2, "The scan is not seeing the command registrations.");
    }
}
