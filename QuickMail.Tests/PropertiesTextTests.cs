using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Properties window's text, now from Strings.resx (#1313, phase 2): the English word for word,
/// the plural choices, the pseudo-language reading of a builder's labels, and a scan of the window's
/// code. Windowless: only the view model's static helpers, a builder, the strings and the source
/// file are used.
/// </summary>
public class PropertiesTextTests
{
    private static GroupModel Team => new() { Name = "Team", MemberContactIds = [1, 2, 3], ResolvedMemberCount = 2 };

    [Fact]
    public void TheWindowKeepsItsEnglish()
    {
        var texts = WindowSourceScan.InUiCulture("en-US", () => new[]
        {
            PropertiesViewModel.RowText(new FlatRow("General", "Subject", "Lunch")),
            PropertiesViewModel.RowText(new FlatRow("General", "General", "", IsHeader: true)),
            PropertiesViewModel.HeadersLoadedText(1, truncated: false),
            PropertiesViewModel.HeadersLoadedText(1234, truncated: false),
            PropertiesViewModel.HeadersLoadedText(2, truncated: true),
            StringsHelper.Count(3, Strings.Properties_RowsCopied_One, Strings.Properties_RowsCopied_Other),
            PropertiesViewModel.FullHeadersSection,
            PropertiesViewModel.LoadingStatus,
            GroupPropertiesBuilder.Build(Team, []).Sections[0].Items.Single(i => i.Label == "Members").Value,
        });
        Assert.Equal(
        [
            "Subject: Lunch",
            "General",
            "Full headers loaded, 1 header",
            "Full headers loaded, 1,234 headers",
            "Full headers loaded, 2 headers, truncated",
            "3 rows copied",
            "Full headers",
            "Loading full headers…",
            "2 of 3",
        ], texts);
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () =>
        {
            var (_, sections) = GroupPropertiesBuilder.Build(Team, []);
            return sections.Select(s => s.Header)
                .Concat(sections[0].Items.Select(i => i.Label))
                .Concat(
                [
                    PropertiesViewModel.HeadersLoadedText(1, truncated: false),
                    PropertiesViewModel.HeadersLoadedText(5, truncated: true),
                    PropertiesViewModel.FullHeadersSection,
                    PropertiesViewModel.LoadingStatus,
                    PropertiesViewModel.RowText(new FlatRow("", Strings.PropertiesVm_Truncated, "1")),
                    StringsHelper.Count(2, Strings.Properties_RowsCopied_One, Strings.Properties_RowsCopied_Other),
                    Strings.Properties_Hint,
                ]).ToList();
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoAnnouncements() =>
        WindowSourceScan.AssertNoTypedEnglish("PropertiesWindow.xaml.cs", minimumCommands: 0, minimumAnnouncements: 3);
}
