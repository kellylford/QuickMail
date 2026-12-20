using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The Theme description of every built-in theme, word for word as it read before its text moved to
/// Strings.resx (#1313): captured from the hard-coded English that came before, so any change to the
/// English shows here. Windowless.
/// </summary>
public sealed class ThemeDescriberEnglishTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "qm-theme-english-" + Guid.NewGuid().ToString("N"));

    public ThemeDescriberEnglishTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Theory]
    [InlineData("parchment", false)]
    [InlineData("dark", false)]
    [InlineData("ember", false)]
    [InlineData("fjord", false)]
    [InlineData("heather", false)]
    [InlineData("parchment", true)]
    [InlineData("dark", true)]
    public void EachBuiltInThemesDescriptionKeepsItsEnglish(string id, bool isSystem)
    {
        var store = new ThemeStore(new ProfileContext(_dir));
        var theme = store.LoadBuiltIns().First(t => t.Id == id);
        var baseTheme = store.LoadBuiltIns().First(t => t.Id == (theme.Base == "dark" ? "dark" : "parchment"));
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        string text;
        try { text = ThemeDescriber.Describe(theme.ResolveAgainst(baseTheme), isSystem); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }

        // Line endings are the checkout's in the expected text, and Environment.NewLine in the description.
        Assert.Equal(Expected[(id, isSystem)].ReplaceLineEndings("\n"), text.ReplaceLineEndings("\n"));
    }

    private static readonly Dictionary<(string, bool), string> Expected = new()
    {
        [("parchment", false)] = """"
            Parchment — a light theme.

            Overall
            An off-white background with very dark cool gray text and a dark muted blue accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: off-white (#FBFAF8, like Snow) — the main window and the message reading area.
            Panel background: warm off-white (#F5F3EF, like White Smoke) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: warm off-white (#EFEDE8, like Linen) — the menu bar, toolbars, and the status bar.
            Input background: white (#FFFFFF, like White) — inside text boxes, search fields, and dropdowns.
            Border: warm gray (#837E74, like Gray) — lines around controls and between panels.
            Subtle border: warm gray (#BFBAB0, like Silver) — faint dividers, such as between list rows.
            Input border: warm gray (#8A857B, like Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: very dark cool gray (#1F2328, like Black) — body text — messages, list items, and labels.
            Secondary text: dark cool gray (#495057, like Dark Slate Gray) — supporting detail — timestamps, previews, and hints.
            Disabled text: cool gray (#7E858C, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: white (#FFFFFF, like White) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: dark muted blue (#3D5A80, like Dark Slate Blue) — primary highlights — default buttons and the unread marker.
            Subtle accent: cool off-white (#E7EDF4, like Lavender) — soft accent fills, such as hover backgrounds.
            Hyperlink: medium blue (#2A5D9E, like Dark Slate Blue) — clickable links in messages and text.
            Selection background: dark muted blue (#3D5A80, like Dark Slate Blue) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: light cool gray (#D4D8DE, like Gainsboro) — the selected item when its list does not have keyboard focus.
            Focus outline: very dark cool gray (#1F2328, like Black) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: medium vivid red (#B3261E, like Firebrick) — error text and icons.
            Error background: warm off-white (#FBEAE9, like Linen) — the fill behind error messages.
            Warning: dark orange (#8A5A00, like Saddle Brown) — warning text and icons.
            Warning background: warm off-white (#FBF3E2, like Old Lace) — the fill behind warnings.
            Success: dark muted green (#2E6B3E, like Dark Slate Gray) — success text and confirmations.
            Success background: off-white (#E9F3EC, like White Smoke) — the fill behind success messages.
            Information: dark blue (#31597F, like Dark Slate Blue) — informational text and icons.
            Information background: cool off-white (#EAF0F7, like White Smoke) — the fill behind informational messages.
            """",
        [("dark", false)] = """"
            Parchment Dark — a dark theme.

            Overall
            A very dark gray background with light gray text and a light muted blue accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: very dark gray (#1E2023, like Black) — the main window and the message reading area.
            Panel background: very dark cool gray (#26292E, like Dark Slate Gray) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: very dark cool gray (#2B2F34, like Dark Slate Gray) — the menu bar, toolbars, and the status bar.
            Input background: very dark cool gray (#26292E, like Dark Slate Gray) — inside text boxes, search fields, and dropdowns.
            Border: cool gray (#757A83, like Gray) — lines around controls and between panels.
            Subtle border: dark cool gray (#4A4F55, like Dark Slate Gray) — faint dividers, such as between list rows.
            Input border: cool gray (#7B828C, like Slate Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: light gray (#E8E6E3, like Gainsboro) — body text — messages, list items, and labels.
            Secondary text: light cool gray (#B4B9C1, like Silver) — supporting detail — timestamps, previews, and hints.
            Disabled text: cool gray (#767B83, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: very dark cool gray (#16202E, like Black) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: light muted blue (#8FB0D9, like Light Steel Blue) — primary highlights — default buttons and the unread marker.
            Subtle accent: dark muted blue (#2C3A4C, like Dark Slate Gray) — soft accent fills, such as hover backgrounds.
            Hyperlink: light blue (#8FB8E8, like Sky Blue) — clickable links in messages and text.
            Selection background: medium blue (#4677B4, like Steel Blue) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: dark cool gray (#3C434C, like Dark Slate Gray) — the selected item when its list does not have keyboard focus.
            Focus outline: light gray (#E8E6E3, like Gainsboro) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: light red (#F0857C, like Light Coral) — error text and icons.
            Error background: very dark warm gray (#3B2523, like Dark Slate Gray) — the fill behind error messages.
            Warning: light orange (#E0B45C, like Sandy Brown) — warning text and icons.
            Warning background: very dark warm gray (#3A3223, like Dark Slate Gray) — the fill behind warnings.
            Success: light muted green (#87C795, like Dark Sea Green) — success text and confirmations.
            Success background: very dark cool gray (#233A2A, like Dark Slate Gray) — the fill behind success messages.
            Information: light muted blue (#A3C4E8, like Light Steel Blue) — informational text and icons.
            Information background: very dark cool gray (#24303C, like Dark Slate Gray) — the fill behind informational messages.
            """",
        [("ember", false)] = """"
            Ember — a light theme.

            Overall
            A warm off-white background with very dark warm gray text and a dark red accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: warm off-white (#FBF7F2, like Floral White) — the main window and the message reading area.
            Panel background: warm off-white (#F5EFE7, like Linen) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: warm off-white (#EFE7DC, like Antique White) — the menu bar, toolbars, and the status bar.
            Input background: white (#FFFFFF, like White) — inside text boxes, search fields, and dropdowns.
            Border: warm gray (#847A6C, like Gray) — lines around controls and between panels.
            Subtle border: light muted orange (#C2B8A8, like Silver) — faint dividers, such as between list rows.
            Input border: warm gray (#8A8072, like Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: very dark warm gray (#24211D, like Black) — body text — messages, list items, and labels.
            Secondary text: dark warm gray (#52493F, like Dark Slate Gray) — supporting detail — timestamps, previews, and hints.
            Disabled text: warm gray (#7E7669, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: white (#FFFFFF, like White) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: dark red (#8F4531, like Sienna) — primary highlights — default buttons and the unread marker.
            Subtle accent: warm off-white (#F5E9E3, like Linen) — soft accent fills, such as hover backgrounds.
            Hyperlink: dark red (#96391D, like Saddle Brown) — clickable links in messages and text.
            Selection background: dark red (#8F4531, like Sienna) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: light warm gray (#E3D9CC, like Gainsboro) — the selected item when its list does not have keyboard focus.
            Focus outline: very dark warm gray (#24211D, like Black) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: medium vivid red (#B3261E, like Firebrick) — error text and icons.
            Error background: warm off-white (#FBEAE9, like Linen) — the fill behind error messages.
            Warning: dark orange (#8A5A00, like Saddle Brown) — warning text and icons.
            Warning background: warm off-white (#FBF3E2, like Old Lace) — the fill behind warnings.
            Success: dark muted green (#2E6B3E, like Dark Slate Gray) — success text and confirmations.
            Success background: off-white (#E9F3EC, like White Smoke) — the fill behind success messages.
            Information: dark blue (#31597F, like Dark Slate Blue) — informational text and icons.
            Information background: cool off-white (#EAF0F7, like White Smoke) — the fill behind informational messages.
            """",
        [("fjord", false)] = """"
            Fjord — a light theme.

            Overall
            An off-white background with very dark cool gray text and a dark muted cyan accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: off-white (#F8FAFA, like Ghost White) — the main window and the message reading area.
            Panel background: off-white (#F0F5F4, like White Smoke) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: cool off-white (#E8EFEE, like Lavender) — the menu bar, toolbars, and the status bar.
            Input background: white (#FFFFFF, like White) — inside text boxes, search fields, and dropdowns.
            Border: cool gray (#76827F, like Gray) — lines around controls and between panels.
            Subtle border: light cool gray (#B9C4C2, like Silver) — faint dividers, such as between list rows.
            Input border: cool gray (#7E8A87, like Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: very dark cool gray (#1C2422, like Black) — body text — messages, list items, and labels.
            Secondary text: dark cool gray (#46534F, like Dark Slate Gray) — supporting detail — timestamps, previews, and hints.
            Disabled text: cool gray (#75817E, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: white (#FFFFFF, like White) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: dark muted cyan (#2E6462, like Dark Slate Gray) — primary highlights — default buttons and the unread marker.
            Subtle accent: cool off-white (#E4EFEE, like Lavender) — soft accent fills, such as hover backgrounds.
            Hyperlink: dark muted cyan (#1E6360, like Dark Slate Gray) — clickable links in messages and text.
            Selection background: dark muted cyan (#2E6462, like Dark Slate Gray) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: light cool gray (#D7E0DE, like Gainsboro) — the selected item when its list does not have keyboard focus.
            Focus outline: very dark cool gray (#1C2422, like Black) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: medium vivid red (#B3261E, like Firebrick) — error text and icons.
            Error background: warm off-white (#FBEAE9, like Linen) — the fill behind error messages.
            Warning: dark orange (#8A5A00, like Saddle Brown) — warning text and icons.
            Warning background: warm off-white (#FBF3E2, like Old Lace) — the fill behind warnings.
            Success: dark muted green (#2E6B3E, like Dark Slate Gray) — success text and confirmations.
            Success background: off-white (#E9F3EC, like White Smoke) — the fill behind success messages.
            Information: dark blue (#31597F, like Dark Slate Blue) — informational text and icons.
            Information background: cool off-white (#EAF0F7, like White Smoke) — the fill behind informational messages.
            """",
        [("heather", false)] = """"
            Heather — a light theme.

            Overall
            An off-white background with very dark gray text and a cool gray accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: off-white (#FAF9FB, like Ghost White) — the main window and the message reading area.
            Panel background: off-white (#F4F2F7, like White Smoke) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: off-white (#EDEAF2, like Lavender) — the menu bar, toolbars, and the status bar.
            Input background: white (#FFFFFF, like White) — inside text boxes, search fields, and dropdowns.
            Border: cool gray (#7F7A88, like Gray) — lines around controls and between panels.
            Subtle border: light cool gray (#C2BECB, like Silver) — faint dividers, such as between list rows.
            Input border: cool gray (#868090, like Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: very dark gray (#232028, like Black) — body text — messages, list items, and labels.
            Secondary text: dark cool gray (#4E4958, like Dark Slate Gray) — supporting detail — timestamps, previews, and hints.
            Disabled text: cool gray (#7B7683, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: white (#FFFFFF, like White) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: cool gray (#5E566E, like Dim Gray) — primary highlights — default buttons and the unread marker.
            Subtle accent: off-white (#ECEAF1, like Lavender) — soft accent fills, such as hover backgrounds.
            Hyperlink: medium indigo (#5F3F96, like Dark Slate Blue) — clickable links in messages and text.
            Selection background: cool gray (#5E566E, like Dim Gray) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: light cool gray (#DEDAE6, like Gainsboro) — the selected item when its list does not have keyboard focus.
            Focus outline: very dark gray (#232028, like Black) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: medium vivid red (#B3261E, like Firebrick) — error text and icons.
            Error background: warm off-white (#FBEAE9, like Linen) — the fill behind error messages.
            Warning: dark orange (#8A5A00, like Saddle Brown) — warning text and icons.
            Warning background: warm off-white (#FBF3E2, like Old Lace) — the fill behind warnings.
            Success: dark muted green (#2E6B3E, like Dark Slate Gray) — success text and confirmations.
            Success background: off-white (#E9F3EC, like White Smoke) — the fill behind success messages.
            Information: dark blue (#31597F, like Dark Slate Blue) — informational text and icons.
            Information background: cool off-white (#EAF0F7, like White Smoke) — the fill behind informational messages.
            """",
        [("parchment", true)] = """"
            System theme — follows the Windows light and dark setting.
            It currently shows the Parchment colors, described below.

            Overall
            An off-white background with very dark cool gray text and a dark muted blue accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: off-white (#FBFAF8, like Snow) — the main window and the message reading area.
            Panel background: warm off-white (#F5F3EF, like White Smoke) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: warm off-white (#EFEDE8, like Linen) — the menu bar, toolbars, and the status bar.
            Input background: white (#FFFFFF, like White) — inside text boxes, search fields, and dropdowns.
            Border: warm gray (#837E74, like Gray) — lines around controls and between panels.
            Subtle border: warm gray (#BFBAB0, like Silver) — faint dividers, such as between list rows.
            Input border: warm gray (#8A857B, like Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: very dark cool gray (#1F2328, like Black) — body text — messages, list items, and labels.
            Secondary text: dark cool gray (#495057, like Dark Slate Gray) — supporting detail — timestamps, previews, and hints.
            Disabled text: cool gray (#7E858C, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: white (#FFFFFF, like White) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: dark muted blue (#3D5A80, like Dark Slate Blue) — primary highlights — default buttons and the unread marker.
            Subtle accent: cool off-white (#E7EDF4, like Lavender) — soft accent fills, such as hover backgrounds.
            Hyperlink: medium blue (#2A5D9E, like Dark Slate Blue) — clickable links in messages and text.
            Selection background: dark muted blue (#3D5A80, like Dark Slate Blue) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: light cool gray (#D4D8DE, like Gainsboro) — the selected item when its list does not have keyboard focus.
            Focus outline: very dark cool gray (#1F2328, like Black) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: medium vivid red (#B3261E, like Firebrick) — error text and icons.
            Error background: warm off-white (#FBEAE9, like Linen) — the fill behind error messages.
            Warning: dark orange (#8A5A00, like Saddle Brown) — warning text and icons.
            Warning background: warm off-white (#FBF3E2, like Old Lace) — the fill behind warnings.
            Success: dark muted green (#2E6B3E, like Dark Slate Gray) — success text and confirmations.
            Success background: off-white (#E9F3EC, like White Smoke) — the fill behind success messages.
            Information: dark blue (#31597F, like Dark Slate Blue) — informational text and icons.
            Information background: cool off-white (#EAF0F7, like White Smoke) — the fill behind informational messages.
            """",
        [("dark", true)] = """"
            System theme — follows the Windows light and dark setting.
            It currently shows the Parchment Dark colors, described below.

            Overall
            A very dark gray background with light gray text and a light muted blue accent.

            Fonts
            Interface font: Segoe UI, base size 13 pixels.
            Code font: Cascadia Code.

            Backgrounds and borders
            Window background: very dark gray (#1E2023, like Black) — the main window and the message reading area.
            Panel background: very dark cool gray (#26292E, like Dark Slate Gray) — raised surfaces — the message list, the folder tree, and dialogs.
            Toolbar background: very dark cool gray (#2B2F34, like Dark Slate Gray) — the menu bar, toolbars, and the status bar.
            Input background: very dark cool gray (#26292E, like Dark Slate Gray) — inside text boxes, search fields, and dropdowns.
            Border: cool gray (#757A83, like Gray) — lines around controls and between panels.
            Subtle border: dark cool gray (#4A4F55, like Dark Slate Gray) — faint dividers, such as between list rows.
            Input border: cool gray (#7B828C, like Slate Gray) — the outline of text boxes and dropdowns.

            Text
            Primary text: light gray (#E8E6E3, like Gainsboro) — body text — messages, list items, and labels.
            Secondary text: light cool gray (#B4B9C1, like Silver) — supporting detail — timestamps, previews, and hints.
            Disabled text: cool gray (#767B83, like Gray) — labels on disabled buttons and unavailable options.
            Text on accent: very dark cool gray (#16202E, like Black) — text drawn on top of the accent color, such as on a selected button.

            Accent and selection
            Accent: light muted blue (#8FB0D9, like Light Steel Blue) — primary highlights — default buttons and the unread marker.
            Subtle accent: dark muted blue (#2C3A4C, like Dark Slate Gray) — soft accent fills, such as hover backgrounds.
            Hyperlink: light blue (#8FB8E8, like Sky Blue) — clickable links in messages and text.
            Selection background: medium blue (#4677B4, like Steel Blue) — the highlighted background of the selected list or tree item.
            Selection text: white (#FFFFFF, like White) — text of the selected item, over the selection background.
            Inactive selection: dark cool gray (#3C434C, like Dark Slate Gray) — the selected item when its list does not have keyboard focus.
            Focus outline: light gray (#E8E6E3, like Gainsboro) — the keyboard focus rectangle around the focused control.

            Status colors
            Error: light red (#F0857C, like Light Coral) — error text and icons.
            Error background: very dark warm gray (#3B2523, like Dark Slate Gray) — the fill behind error messages.
            Warning: light orange (#E0B45C, like Sandy Brown) — warning text and icons.
            Warning background: very dark warm gray (#3A3223, like Dark Slate Gray) — the fill behind warnings.
            Success: light muted green (#87C795, like Dark Sea Green) — success text and confirmations.
            Success background: very dark cool gray (#233A2A, like Dark Slate Gray) — the fill behind success messages.
            Information: light muted blue (#A3C4E8, like Light Steel Blue) — informational text and icons.
            Information background: very dark cool gray (#24303C, like Dark Slate Gray) — the fill behind informational messages.
            """",
    };
}
