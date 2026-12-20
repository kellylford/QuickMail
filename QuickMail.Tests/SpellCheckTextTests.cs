using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Spelling window's text, now from Strings.resx (#1313, phase 2). The "Checking …" sentence was
/// built from the source's identifier; it is now a whole sentence picked by the region. Pins the
/// English word for word, the plural choices, the pseudo-language reading, and scans the window's
/// code for a literal palette title or announcement. Windowless: the view model runs on a scripted
/// source.
/// </summary>
public class SpellCheckTextTests
{
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private sealed class Words(string id, params string[] words) : ISpellCheckSource
    {
        private int _index = -1;
        public string DisplayName => id;
        public SpellCheckRegion Region => SpellSourceIds.RegionOf(id);
        public SpellingErrorInfo? MoveToNextError() =>
            ++_index < words.Length ? new SpellingErrorInfo(words[_index], words[_index] == "xqzt" ? [] : ["fixed"]) : null;
        public void ReplaceCurrent(string replacement) { }
        public void SelectCurrent() { }
        public string GetContextLine() => string.Empty;
    }

    // A session that changed <paramref name="changes"/> words and then either finished or stopped.
    private static SpellCheckDialogViewModel Session(int changes, bool finish)
    {
        var vm = new SpellCheckDialogViewModel([new Words("body", Enumerable.Repeat("recieve", changes + 1).ToArray())], null);
        vm.MoveNext();
        for (var i = 0; i < changes; i++) vm.Change();
        if (finish) vm.Ignore();
        return vm;
    }

    [Fact]
    public void TheRegionIsReadFromTheComposeWindowsIdentifiers()
    {
        Assert.Equal(SpellCheckRegion.Body, SpellSourceIds.RegionOf("body"));
        Assert.Equal(SpellCheckRegion.Subject, SpellSourceIds.RegionOf("subject"));
    }

    [Theory]
    [InlineData(SpellCheckRegion.Body, "Checking body.")]
    [InlineData(SpellCheckRegion.Subject, "Checking subject.")]
    public void MovingIntoAPartOfTheMessageSaysWhichInAWholeSentence(SpellCheckRegion region, string expected) =>
        Assert.Equal(expected, English(() => SpellCheckDialogViewModel.CheckingAnnouncement(region)));

    [Fact]
    public void TheMoveIntoTheSubjectRaisesTheSubjectRegion()
    {
        var vm = new SpellCheckDialogViewModel([new Words("body", "recieve"), new Words("subject", "Shiping")], null);
        vm.MoveNext();
        var moves = new List<SpellCheckRegion>();
        vm.CheckingSourceChanged += moves.Add;
        vm.Ignore();
        Assert.Equal([SpellCheckRegion.Subject], moves);
    }

    [Fact]
    public void EachWordIsAnnouncedWithOrWithoutSuggestions()
    {
        Assert.Equal("Not in dictionary: recieve.", English(() =>
        {
            var vm = new SpellCheckDialogViewModel([new Words("body", "recieve")], null);
            vm.MoveNext();
            return vm.BuildErrorAnnouncement();
        }));
        Assert.Equal("Not in dictionary: xqzt. No suggestions.", English(() =>
        {
            var vm = new SpellCheckDialogViewModel([new Words("body", "xqzt")], null);
            vm.MoveNext();
            return vm.BuildErrorAnnouncement();
        }));
    }

    [Theory]
    [InlineData(1, "The spelling check is complete. 1 word changed.", "Spelling check complete. 1 word changed.")]
    [InlineData(2, "The spelling check is complete. 2 words changed.", "Spelling check complete. 2 words changed.")]
    [InlineData(0, "The spelling check is complete. No changes were made.", "Spelling check complete. No changes made.")]
    public void TheCompletionCountsTheWordsChanged(int changes, string text, string announcement)
    {
        var (shown, said) = English(() =>
        {
            var vm = Session(changes, finish: true);
            Assert.True(vm.IsCompleted);
            return (vm.CompletionText, vm.CompletionAnnouncement);
        });
        Assert.Equal(text, shown);
        Assert.Equal(announcement, said);
    }

    [Fact]
    public void ACheckThatFindsNothingSaysSo()
    {
        var (shown, said) = English(() =>
        {
            var vm = new SpellCheckDialogViewModel([new Words("body")], null);
            Assert.False(vm.MoveNext());
            return (vm.CompletionText, vm.CompletionAnnouncement);
        });
        Assert.Equal("The spelling check is complete. No misspellings were found.", shown);
        Assert.Equal("Spelling check complete. No misspellings found.", said);
    }

    [Theory]
    [InlineData(0, "Spelling check canceled.")]
    [InlineData(1, "Spelling check canceled. 1 change kept.")]
    [InlineData(3, "Spelling check canceled. 3 changes kept.")]
    public void CancelingCountsTheChangesKept(int changes, string expected) =>
        Assert.Equal(expected, English(() => Session(changes, finish: false).CancelAnnouncement));

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var one = Session(1, finish: true);
            var two = Session(2, finish: false);
            var open = new SpellCheckDialogViewModel([new Words("body", "recieve")], null);
            open.MoveNext();
            return new[]
            {
                SpellCheckDialogViewModel.CheckingAnnouncement(SpellCheckRegion.Body),
                SpellCheckDialogViewModel.CheckingAnnouncement(SpellCheckRegion.Subject),
                one.CompletionText, one.CompletionAnnouncement, two.CancelAnnouncement,
                // The word itself is the user's; only what surrounds it is checked.
                open.BuildErrorAnnouncement().Replace("recieve", "1", StringComparison.Ordinal),
            };
        });

        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "SpellCheckDialog.xaml.cs"));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "English typed into SpellCheckDialog.xaml.cs: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= 7, "The scan is not seeing the command registrations.");
    }
}
