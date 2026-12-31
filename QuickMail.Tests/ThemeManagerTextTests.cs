using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Theme Manager's text, now from Strings.resx (#1313, phase 2): the list's names, the
/// announcements, and the theme description, word for word in English, read under the
/// pseudo-language so none of it can go back to being fixed in English, and a scan of the window's
/// code for a literal palette title or announcement. Windowless: only the view model, the describer
/// and the source file are used.
/// </summary>
public sealed class ThemeManagerTextTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"QM-ThemeText-{Guid.NewGuid():N}");
    private readonly StubThemeService _themes = new();
    private readonly StubConfigService _config = new();

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    // Runs code in a UI language with US English formats, then puts both cultures back. They are per
    // thread (async-local), so parallel tests are unaffected.
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private ThemeDefinition Resolved(string id)
    {
        var store = new ThemeStore(new ProfileContext(_dir));
        var theme = store.LoadBuiltIns().First(t => t.Id == id);
        var baseTheme = store.LoadBuiltIns().First(t => t.Id == (theme.Base == "dark" ? "dark" : "parchment"));
        return theme.ResolveAgainst(baseTheme);
    }

    private (List<string> Said, List<string> Errors, ThemeManagerViewModel Vm) Watched()
    {
        var vm = new ThemeManagerViewModel(_themes, _config);
        var said = new List<string>();
        var errors = new List<string>();
        vm.AnnouncementRequested += (text, _) => said.Add(text);
        vm.ErrorRequested += errors.Add;
        return (said, errors, vm);
    }

    [Fact]
    public void EachRowSaysItsKindAndWhetherItIsInUse()
    {
        _themes.SaveUserTheme(new ThemeDefinition { Id = "mine", Name = "Mine", Base = "light" });
        _themes.ApplyTheme("parchment");
        var rows = English(() =>
        {
            var vm = new ThemeManagerViewModel(_themes, _config);
            return vm.Themes.ToDictionary(t => t.Id, t => (t.AccessibleName, t.DetailLabel));
        });
        Assert.Equal(("Parchment, built-in, current theme", "Built-in · current theme"), rows["parchment"]);
        Assert.Equal(("Parchment Dark, built-in", "Built-in"), rows["dark"]);
        Assert.Equal(("Mine, custom", "Custom"), rows["mine"]);

        _themes.ApplyTheme("mine");
        var current = English(() => new ThemeManagerViewModel(_themes, _config).Themes.First(t => t.Id == "mine"));
        Assert.Equal("Mine, custom, current theme", English(() => current.AccessibleName));
        Assert.Equal("Custom · current theme", English(() => current.DetailLabel));
    }

    [Fact]
    public void DuplicateRenameAndDeleteSpeakAndAskInTheirEnglish()
    {
        _themes.SaveUserTheme(new ThemeDefinition { Id = "mine", Name = "Mine", Base = "light" });
        var (said, _, vm) = Watched();
        string? question = null, title = null;
        vm.ConfirmDeleteRequested = (q, t) => { (question, title) = (q, t); return true; };

        English(() =>
        {
            vm.SelectedTheme = vm.Themes.First(t => t.Id == "mine");
            vm.DuplicateCommand.Execute(null);
            Assert.Equal("Mine copy", vm.EditName);
            vm.ConfirmNameCommand.Execute(null);

            vm.SelectedTheme = vm.Themes.First(t => t.Id == "mine");
            vm.RenameCommand.Execute(null);
            vm.EditName = "Ours";
            vm.ConfirmNameCommand.Execute(null);

            vm.SelectedTheme = vm.Themes.First(t => t.Id == "mine");
            vm.DeleteCommand.Execute(null);
            return 0;
        });

        Assert.Equal(["Theme Mine copy created.", "Theme renamed to Ours.", "Theme deleted."], said);
        Assert.Equal("Delete theme Ours? This cannot be undone.", question);
        Assert.Equal("Delete Theme", title);
    }

    [Fact]
    public void TheDescriptionKeepsItsEnglishWordForWord()
    {
        var text = English(() => ThemeDescriber.Describe(Resolved("parchment")));
        var lines = text.Split(Environment.NewLine);
        Assert.Equal("Parchment — a light theme.", lines[0]);
        Assert.Equal("Overall", lines[2]);
        Assert.Matches(@"^An? [a-z -]+ background with [a-z -]+ text and an? [a-z -]+ accent\.$", lines[3]);
        Assert.Contains("Fonts", lines);
        Assert.Contains(lines, l => Regex.IsMatch(l, @"^Interface font: .+, base size [\d.]+ pixels\.$"));
        Assert.Contains(lines, l => Regex.IsMatch(l, @"^Code font: .+\.$"));
        Assert.Contains(lines, l => Regex.IsMatch(l,
            @"^Window background: [a-z -]+ \(#[0-9A-F]{6}, like [A-Za-z ]+\) — the main window and the message reading area\.$"));

        var system = English(() => ThemeDescriber.Describe(Resolved("parchment"), isSystem: true)).Split(Environment.NewLine);
        Assert.Equal("System theme — follows the Windows light and dark setting.", system[0]);
        Assert.Equal("It currently shows the Parchment colors, described below.", system[1]);
        Assert.Equal("Parchment Dark — a dark theme.", English(() => ThemeDescriber.Describe(Resolved("dark"))).Split(Environment.NewLine)[0]);
    }

    [Theory]
    [InlineData("#FFFFFF", "white")]
    [InlineData("#000000", "black")]
    [InlineData("#FAF5EB", "warm off-white")]
    [InlineData("#333333", "very dark gray")]
    [InlineData("#3D5A80", "dark muted blue")]
    public void AColorIsItsWordsInEnglishOrder(string hex, string words) =>
        Assert.StartsWith(words + " (", English(() => ThemeDescriber.DescribeColor(hex)), StringComparison.Ordinal);

    [Fact]
    public void TheArticleFollowsTheColorWord()
    {
        Assert.Equal("an orange", English(() => StringsHelper.Format(Strings.ThemeDescriber_An, "orange")));
        Assert.Equal("A dark blue", English(() => StringsHelper.Format(Strings.ThemeDescriber_ACapital, "dark blue")));
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        _themes.SaveUserTheme(new ThemeDefinition { Id = "1", Name = "1", Base = "light" });
        var texts = With(UiLanguage.PseudoLocale, () =>
        {
            var vm = new ThemeManagerViewModel(_themes, _config);
            var row = vm.Themes.First(t => t.Id == "1");
            var list = new List<string> { row.AccessibleName, row.DetailLabel, Strings.ThemeManager_ListHint };
            // Theme, font and web color names are data inside the wrapped sentences, which the check allows.
            list.AddRange(ThemeDescriber.Describe(Resolved("parchment"))
                .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
            list.AddRange(ThemeDescriber.Describe(Resolved("parchment"), isSystem: true)
                .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Take(2));
            return list;
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements()
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", "ThemeManagerWindow.xaml.cs"));
        var literal = new Regex(@"(?:title:|description:|Announce\(this,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, "English typed into ThemeManagerWindow.xaml.cs: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= 8, "The scan is not seeing the command registrations.");
        Assert.True(Regex.Count(source, @"Announce\(this,\s*Strings\.") >= 1, "The scan is not seeing the announcement.");
    }
}
