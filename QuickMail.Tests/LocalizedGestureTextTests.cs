using System;
using System.Globalization;
using System.Windows.Input;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Key names in shortcut text follow the UI language where the translator gave one: Space reads
/// "Spatie" in Dutch, while Escape, Enter and Delete stay as they are (#1288, question 3). Only the
/// shown text is worded. What is stored and parsed back (config.ini's hotkeys, saved views) stays
/// English, so a shortcut saved in Dutch still works after switching to English.
/// Windowless: only the helper, the registry, and view models without windows.
/// </summary>
public class LocalizedGestureTextTests
{
    private static T InUi<T>(string ui, Func<T> body)
    {
        var (oldUi, oldFormat) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ui);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (oldUi, oldFormat); }
    }

    private static T Dutch<T>(Func<T> body) => InUi("nl-NL", body);
    private static T English<T>(Func<T> body) => InUi("en-US", body);

    private static CommandDefinition ClearFormatting() => new(
        id: "compose.clearFormatting", category: "Compose", title: "Clear Formatting",
        execute: () => { }, defaultKey: Key.Space, defaultModifiers: ModifierKeys.Control);

    [Fact]
    public void TheSpaceKeyIsCalledSpatieInDutchAndSpaceInEnglish()
    {
        Assert.Equal("Space", English(() => Strings.Gesture_SpaceKey));
        Assert.Equal("Spatie", Dutch(() => Strings.Gesture_SpaceKey));
    }

    [Fact]
    public void ShownShortcutsSaySpatieInDutchAndSpaceInEnglish()
    {
        Assert.Equal("Ctrl+Spatie", Dutch(() => GestureHelper.FormatForDisplay(Key.Space, ModifierKeys.Control)));
        Assert.Equal("Ctrl+Shift+Spatie", Dutch(() => GestureHelper.FormatForDisplay(Key.Space, ModifierKeys.Control | ModifierKeys.Shift)));
        Assert.Equal("Ctrl+Space", English(() => GestureHelper.FormatForDisplay(Key.Space, ModifierKeys.Control)));
    }

    [Theory]
    [InlineData(Key.Escape, ModifierKeys.Control, "Ctrl+Escape")]
    [InlineData(Key.Return, ModifierKeys.Alt, "Alt+Enter")]
    [InlineData(Key.Delete, ModifierKeys.None, "Delete")]
    [InlineData(Key.R, ModifierKeys.Control, "Ctrl+R")]
    [InlineData(Key.None, ModifierKeys.Control, "")]
    public void OtherKeysKeepTheirNamesInDutch(Key key, ModifierKeys modifiers, string expected)
    {
        Assert.Equal(expected, Dutch(() => GestureHelper.FormatForDisplay(key, modifiers)));
        Assert.Equal(expected, Dutch(() => GestureHelper.Format(key, modifiers)));
    }

    [Fact]
    public void TheStoredFormStaysEnglishInDutch()
        => Assert.Equal("Ctrl+Space", Dutch(() => GestureHelper.Format(Key.Space, ModifierKeys.Control)));

    [Fact]
    public void SpaceStillParsesInBothLanguages()
    {
        foreach (var ui in new[] { "en-US", "nl-NL" })
        {
            var (ok, key, mods) = InUi(ui, () =>
            {
                var parsed = GestureHelper.TryParse("Ctrl+Space", out var k, out var m);
                return (parsed, k, m);
            });
            Assert.True(ok, ui);
            Assert.Equal(Key.Space, key);
            Assert.Equal(ModifierKeys.Control, mods);
        }
    }

    [Fact]
    public void TheParserReadsOnlyTheStoredEnglishName()
    {
        // The parser is not given shown text anywhere, and stays invariant: "Spatie" is not a stored name.
        Assert.False(Dutch(() => GestureHelper.TryParse("Ctrl+Spatie", out _, out _)));
    }

    [Fact]
    public void AShortcutSavedInDutchStillParsesInEnglish()
    {
        // What Settings > Keyboard writes to config.ini for a key the user captured in Dutch.
        var saved = Dutch(() =>
        {
            var row = new SettingsViewModel.HotkeyRowViewModel(ClearFormatting());
            row.SetCustomBinding(Key.Space, ModifierKeys.Control | ModifierKeys.Shift);
            Assert.Equal("Ctrl+Shift+Spatie", row.CustomGesture);
            Assert.Equal("Ctrl+Shift+Spatie", row.ActiveGesture);
            return row.ToBinding().Gesture;
        });
        Assert.Equal("Ctrl+Shift+Space", saved);

        var (ok, key, mods) = English(() =>
        {
            var parsed = GestureHelper.TryParse(saved, out var k, out var m);
            return (parsed, k, m);
        });
        Assert.True(ok);
        Assert.Equal(Key.Space, key);
        Assert.Equal(ModifierKeys.Control | ModifierKeys.Shift, mods);
    }

    [Fact]
    public void TheRegistryShowsSpatieForDefaultsAndUserBindingsInDutch()
    {
        var (byDefault, byUser) = Dutch(() =>
        {
            var registry = new CommandRegistry();
            var command = ClearFormatting();
            registry.Register(command);
            var shownDefault = registry.GetGestureText(command.Id);

            registry.ApplyUserOverrides([new HotkeyBinding { CommandId = command.Id, Gesture = "Ctrl+Shift+Space" }]);
            return (shownDefault, registry.GetGestureText(command.Id));
        });
        Assert.Equal("Ctrl+Spatie", byDefault);
        Assert.Equal("Ctrl+Shift+Spatie", byUser);

        // And the binding read from the English config still answers to the key.
        var registryEn = new CommandRegistry();
        var cmd = ClearFormatting();
        registryEn.Register(cmd);
        registryEn.ApplyUserOverrides([new HotkeyBinding { CommandId = cmd.Id, Gesture = "Ctrl+Shift+Space" }]);
        Assert.Same(cmd, registryEn.FindByGesture(Key.Space, ModifierKeys.Control | ModifierKeys.Shift));
    }

    [Fact]
    public void ShowingAStoredGestureOnlyRewordsATranslatedKeyName()
    {
        Assert.Equal("Ctrl+Spatie", Dutch(() => GestureHelper.ToDisplay("Ctrl+Space")));
        Assert.Equal("Ctrl+Space", English(() => GestureHelper.ToDisplay("Ctrl+Space")));
        Assert.Equal("Ctrl+Escape", Dutch(() => GestureHelper.ToDisplay("Ctrl+Escape")));
        Assert.Equal("Ctrl+1", Dutch(() => GestureHelper.ToDisplay("Ctrl+1")));
        Assert.Equal(HotkeyBinding.NoKeyGesture, Dutch(() => GestureHelper.ToDisplay(HotkeyBinding.NoKeyGesture)));
        Assert.Equal(string.Empty, Dutch(() => GestureHelper.ToDisplay(string.Empty)));
        Assert.Equal(string.Empty, Dutch(() => GestureHelper.ToDisplay(null)));
    }

    [Fact]
    public void TheViewManagerShowsSpatieButSavesTheEnglishForm()
    {
        var (stored, shown) = Dutch(() =>
        {
            var vm = new ViewManagerViewModel(
                new StubViewService(), new StubConfigService(), new StubCommandRegistry(), [],
                currentFolder: null, currentAccount: null, currentViewMode: ViewMode.Messages,
                currentFilter: MessageFilter.All, currentSort: MessageSort.DateDescending);
            vm.ApplyHotkey(Key.Space, ModifierKeys.Control);
            return (vm.EditHotkey, vm.EditHotkeyDisplay);
        });
        Assert.Equal("Ctrl+Space", stored);
        Assert.Equal("Ctrl+Spatie", shown);
    }
}
