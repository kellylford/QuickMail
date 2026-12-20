using System;
using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Message List Fields window's text, now from Strings.resx (#1313, phase 2): the English word
/// for word, the field names looked up by their stored ids, the pseudo-language reading, and a scan
/// of the window's code. Windowless: only the view model's static helpers, the catalog, the strings
/// and the source file are used.
/// </summary>
public class RowFieldsTextTests
{
    [Fact]
    public void TheWindowKeepsItsEnglish()
    {
        var texts = WindowSourceScan.InUiCulture("en-US", () => new[]
        {
            RowFieldsViewModel.MovedAnnouncement(up: true, position: 2, count: 9, spoken: true),
            RowFieldsViewModel.MovedAnnouncement(up: false, position: 3, count: 9, spoken: false),
            RowFieldsViewModel.ResetAnnouncement(RowKind.Message),
            RowFieldsViewModel.ResetAnnouncement(RowKind.Conversation),
            RowFieldsViewModel.ResetAnnouncement(RowKind.SenderGroup),
            Strings.RowFieldsVm_Silent,
        });
        Assert.Equal(
        [
            "Moved up. Position 2 of 9.",
            "Moved down. Position 3 of 9. Not spoken.",
            "Messages fields reset to defaults.",
            "Conversation groups fields reset to defaults.",
            "Sender and recipient groups fields reset to defaults.",
            "No fields turned on — this row would be silent.",
        ], texts);
    }

    [Fact]
    public void EveryFieldIsNamedByItsIdAsTheCatalogNamesItInEnglish()
    {
        foreach (var kind in Enum.GetValues<RowKind>())
            foreach (var def in RowFieldCatalog.For(kind))
                Assert.Equal(def.DisplayName, WindowSourceScan.InUiCulture("en-US", () => RowFieldRow.FieldName(def)));
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () =>
            Enum.GetValues<RowKind>().SelectMany(RowFieldCatalog.For).Select(RowFieldRow.FieldName)
                .Concat(Enum.GetValues<RowKind>().Select(RowFieldsViewModel.ResetAnnouncement))
                .Concat(
                [
                    RowFieldsViewModel.MovedAnnouncement(up: true, position: 1, count: 1, spoken: true),
                    RowFieldsViewModel.MovedAnnouncement(up: false, position: 4, count: 5, spoken: false),
                    RowFieldsViewModel.LabelWordHint,
                    Strings.RowFieldsVm_Silent,
                    Strings.RowFields_Title,
                ]).ToList());
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesOrAnnouncements() =>
        WindowSourceScan.AssertNoTypedEnglish("RowFieldsWindow.xaml.cs", minimumCommands: 10, minimumAnnouncements: 2);
}
