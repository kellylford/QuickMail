---
paths:
  - "QuickMail/**/*.xaml"
  - "QuickMail/**/*.xaml.cs"
  - "QuickMail/ViewModels/MainViewModel*.cs"
  - "QuickMail/Services/CommandRegistry.cs"
  - "QuickMail/Helpers/*Shortcut*.cs"
  - "QuickMail/Helpers/ContextMenu*.cs"
  - "docs/KEYBOARD-SHORTCUTS.md"
---

## Keyboard Shortcuts — Enforced

Every user-facing keyboard shortcut **must** be registered in `CommandRegistry` via a `Register(new CommandDefinition(...))` call. Registrations live in two files. `MainWindow.xaml.cs` registers the larger share, in `OnLoaded`: commands that need the window's controls or focus (focus moves, tabs, folder-tree and calendar commands, clipboard, save and print). `MainViewModel.cs` registers the VM-backed actions (mail, view, sort and filter, account, help) in `RegisterCommands`, plus the run-time ones: themes in `RegisterThemeCommands`, saved views in `RegisterOneViewCommand`, and `help.connectionDiagnostics` in `ApplyConnectionDiagnosticsSetting`; the `MainViewModel.SettingsImport.cs` partial registers `settings.export` / `settings.import`. Every one needs a row in `docs/KEYBOARD-SHORTCUTS.md` (`KeyboardShortcutsDocTests`). When adding a command, follow whichever file already registers the related commands. This is not optional: registration is what makes the shortcut appear in the **keyboard customizations** dialog and in the **Command Palette**.

### Rules

- **Register first, hardcode never.** Do not add a raw `if (modifiers == ... && key == ...)` block in `PreviewKeyDown` for a new action. Register the command with `defaultKey` / `defaultModifiers` and let the registry dispatch it.
- **Seven exceptions** are allowed to remain hardcoded (they are framework-level or in-control, not user actions):
  - `Ctrl+Shift+P` — opens the Command Palette itself (cannot dispatch through the palette)
  - Navigation shortcuts `Ctrl+0–3`, `Ctrl+9`, `Ctrl+Y`, `F6` — focus-only pane jumps with no associated command title
  - The stepping gestures inside `Controls/DateTimeField` (arrows, Shift+arrows, Page keys) — in-field editing keys like the arrow keys inside any `TextBox`, meaningless outside the field. See `docs/KEYBOARD-SHORTCUTS.md`.
  - Left/Right/Home/End on a tab header (`Helpers/TabStripNavigation.cs`, issue #528) — in-control navigation, the same kind as the arrow keys inside a list box, and meaningless outside a tab strip. See `docs/KEYBOARD-SHORTCUTS.md`.
  - Tab/Shift+Tab across the folder picker's tree/buttons boundary (`FolderPickerWindow.HandleTreeTab`) — framework focus navigation with no command title, wired by hand only because WPF's reverse traversal cannot enter a `TreeView` at all (`TreeViewItem` leaves `IsTabStop` false). See `docs/KEYBOARD-SHORTCUTS.md`.
  - `Ctrl+F4` in `MessageWindow`, Windows' Close Document Window key as a second gesture for `window.close`, handled after the registry lookup so the palette keeps one Close Window entry. See `docs/KEYBOARD-SHORTCUTS.md`.
  - `Shift+F10` and the Applications key at the window level (`MainWindow.OnWindowKeyDown`, the
    `WM_CONTEXTMENU` hook `OnWmContextMenu`, and the attachment lists in `MainWindow` and
    `MessageWindow`, which open their own menu via `Helpers/ContextMenuKeys.cs`) —
    Windows' own context-menu gestures, with no command title. The focus decision behind them is
    `Helpers/ContextMenuFocusPolicy.cs`, kept a pure function so it can be unit-tested; route any
    new site through it rather than testing `Keyboard.FocusedElement` directly, which is null both
    at startup and while the reading pane holds focus (issues #148, #672). See
    `docs/KEYBOARD-SHORTCUTS.md`.
- **Show a shortcut with `sc:CommandShortcut.Id="mail.forward"`, never a literal** (`Helpers/CommandShortcut.cs`, issue #849). On a menu item or button it sets both what is drawn (`InputGestureText`) and what a screen reader is told (`AutomationProperties.AcceleratorKey`) from the window's registry, and follows a key rebound in Settings. `InputGestureText` on its own is visual only: WPF's `MenuItemAutomationPeer` never reports it, so a menu written that way showed Ctrl+R and was read as just "Reply R". For a button's tooltip use `sc:CommandShortcut.ToolTip="Forward"`, which shows "Forward (Ctrl+Shift+F)" from text inside a `Border`. WPF reports a tooltip's plain text as help text when there is none, and the toolbar was read as "New Message button New Message (Ctrl+N) Ctrl+N"; a Border has no plain text. Where a tooltip says more than the name, give that as `AutomationProperties.HelpText`, without the key. Each window sets `CommandShortcut.Registry` on itself; context menus resolve it through `PlacementTarget`. A key that is not a registry command (Ctrl+Shift+P, WPF's own editing commands) is written as a literal `InputGestureText` *and* a matching `AutomationProperties.AcceleratorKey`. Every menu item that runs a registered command names it, including commands with no default key: a key the user assigns later shows only where the id is (#854). `ShortcutExposureTests` enforces all of this against the XAML; add any new literal to its allowlist with the reason.
- **No app setting for spoken shortcuts.** Whether a shortcut is read out is the screen reader's own setting; the app's job is only to report it.
- **Category** must be one of: `View`, `Mail`, `Account`, `Contacts`, `Calendar`, `Settings`, `Help`. (`Calendar` added 2026-07-17 per the full-calendar spec, resolved question Q4.)

### Adding a new shortcut — checklist

1. `_registry.Register(new CommandDefinition(id: "category.name", category: "…", title: "…", execute: MyMethod, defaultKey: Key.X, defaultModifiers: ModifierKeys.Control));`
2. Add a menu item (and any toolbar button) with `sc:CommandShortcut.Id="category.name"`, not a literal `InputGestureText`.
3. Do **not** add a duplicate hardcoded branch in `PreviewKeyDown`.

See `docs/KEYBOARD-SHORTCUTS.md` for the full registered shortcut table and compose window details.
