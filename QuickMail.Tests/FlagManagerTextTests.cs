using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Flag Manager and Select Flag windows' text, now from Strings.resx (#1313, phase 2): the
/// English word for word, the built-in flag's name shown in the UI language but stored by its fixed
/// identifier, the pseudo-language reading, and a scan of both windows' code. Windowless: the view
/// model runs against the real flag service in a temporary profile.
/// </summary>
public class FlagManagerTextTests
{
    private static async Task<T> InUiCultureAsync<T>(string uiCulture, Func<string, Task<T>> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "FlagManagerTextTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var ui = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        try { return await body(dir); }
        finally
        {
            CultureInfo.CurrentUICulture = ui;
            Directory.Delete(dir, true);
        }
    }

    private static FlagService Service(string dir) =>
        new(new ProfileContext(dir), new StubConfigService(), new StubLocalStoreService(), new StubImapMailService());

    /// <summary>Adds a flag, then tries to give it a name one character too long.</summary>
    private static async Task<(string NewName, string Error)> AddAndOverflow(string dir)
    {
        var vm = new FlagManagerViewModel(Service(dir));
        await vm.LoadAsync();
        await vm.AddFlagCommand.ExecuteAsync(null);
        var newName = vm.Flags.Last().Name;
        vm.SelectedFlag = vm.Flags.Last();
        vm.BeginRenameCommand.Execute(null);
        vm.EditName = new string('A', 33);
        await vm.SaveRenameCommand.ExecuteAsync(null);
        return (newName, vm.RenameError);
    }

    [Fact]
    public async Task TheWindowKeepsItsEnglish()
    {
        var (newName, error) = await InUiCultureAsync("en-US", AddAndOverflow);
        Assert.Equal("New Flag", newName);
        Assert.Equal("Name must be 32 characters or fewer.", error);
        Assert.Equal("Flagged", WindowSourceScan.InUiCulture("en-US", () => FlagDefinition.CreateBuiltIn().Name));
        Assert.Equal("_Clear Flag", WindowSourceScan.InUiCulture("en-US", () => Strings.FlagPicker_ClearFlag));
    }

    [Fact]
    public async Task TheTextIsReadInTheUiLanguage()
    {
        var (newName, error) = await InUiCultureAsync(UiLanguage.PseudoLocale, AddAndOverflow);
        var texts = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () => new[]
        {
            newName, error, FlagDefinition.CreateBuiltIn().Name, Strings.FlagManager_Title, Strings.FlagPicker_Title,
            StringsHelper.Format(Strings.FlagManagerVm_NewFlagNameNumbered, 2),
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public async Task TheBuiltInFlagIsStoredByItsIdentifierNotItsTranslatedName()
    {
        // A flag the user made is their data: it goes to disk and comes back exactly as it was.
        var mine = new FlagDefinition { Name = "Follow_up – Café", ColorHex = "#2B6CB0", SortOrder = 1 };
        var (json, loaded, user) = await InUiCultureAsync(UiLanguage.PseudoLocale, async dir =>
        {
            var svc = Service(dir);
            await svc.SaveFlagDefinitionsAsync([FlagDefinition.CreateBuiltIn(), mine]);
            var text = await File.ReadAllTextAsync(Path.Combine(dir, "flags.json"), TestContext.Current.CancellationToken);
            var defs = await svc.LoadFlagDefinitionsAsync();
            return (text, defs.Single(d => d.IsBuiltIn).Name, defs.Single(d => d.Id == mine.Id));
        });
        var shown = WindowSourceScan.InUiCulture(UiLanguage.PseudoLocale, () => Strings.FlagManager_BuiltInFlagName);
        Assert.Contains("\"" + FlagDefinition.BuiltInStoredName + "\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain(shown, json, StringComparison.Ordinal);
        Assert.Equal(shown, loaded);
        Assert.Equal((mine.Name, mine.ColorHex, mine.SortOrder, false), (user.Name, user.ColorHex, user.SortOrder, user.IsBuiltIn));
    }

    [Fact]
    public void FlagManagersCodeTypesNoEnglishIntoTitlesOrAnnouncements() =>
        WindowSourceScan.AssertNoTypedEnglish("FlagManagerWindow.xaml.cs", minimumCommands: 7, minimumAnnouncements: 1);

    [Fact]
    public void SelectFlagsCodeTypesNoEnglishIntoTitles() =>
        WindowSourceScan.AssertNoTypedEnglish("FlagPickerWindow.xaml.cs", minimumCommands: 3, minimumAnnouncements: 0);
}
