# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

# QuickMail

WPF desktop email client (.NET 10, C#). Multi-account IMAP/SMTP with unified inbox, keyboard-centric UI, local SQLite cache, and WebView2 reading pane.

## Build & Run

```bat
build.bat            # debug build
build.bat release    # release build
build.bat run        # debug build + launch
build.bat publish    # self-contained single-file win-x64 -> publish/QuickMail.exe
build.bat publish-arm64  # same, native win-arm64 -> publish-arm64/QuickMail.exe (cross-compiles on x64)
build.bat installer  # publish + Velopack pack -> installer/Output/Releases/ (setup exe + update packages)
build.bat smoke      # build + launch for 6s
build.bat clean
```

Or directly: `dotnet run --project QuickMail`.

The `installer` target requires the Velopack CLI at the version pinned in `.github/vpk-version` (`dotnet tool install -g vpk --version <that version>`; CI reads the same file). See `docs/INSTALLER.md` for packaging and auto-update details. Packaging constraint: `App.xaml.cs` declares an explicit `Main` that must call `VelopackApp.Build().Run()` first — `vpk pack` verifies this via IL inspection and refuses to pack without it.

Startup flags: `/debug` enables verbose file logging. `--profileDir <path>` overrides the data directory (default `%APPDATA%\QuickMail`); useful for isolated testing. `--updateFeed <path>` points the update check at a local folder of `vpk pack` output instead of GitHub Releases (see `docs/INSTALLER.md` for the local update-cycle test procedure). `--startup` is what the Windows Run entry passes when Settings → Startup → *Start QuickMail automatically when I sign in to Windows* is on (#770); with *Start minimized* it starts minimized / in the tray and defers focus and startup dialogs to the first activation. That setting is installed-copies-only (`VelopackRuntime.IsInstalled`), lives in `HKCU\…\Run` rather than `config.ini`, and honors Task Manager's disable mark under `Explorer\StartupApproved\Run`.

## Path-scoped rules

More rules live in `.claude/rules/` and load when a file they cover is read. Read one directly when doing its work without opening a matching file (a release or tag run, a spec):

- `tests.md`: test internals and opt-in test gates.
- `user-guide-and-release-notes.md`: user guide publishing, release notes structure, the Pages site, the Help menu link.
- `secrets-and-releasing.md`: secrets and environments, and approving a tag run.
- `folders-and-message-transfer.md`: folder pickers, account-scoped folders, moving messages between accounts.
- `keyboard-shortcuts.md`: registering and showing shortcuts.
- `xaml-accessibility.md`: the accessibility checklist for every XAML change.
- `visual-verification-harness.md`: `scripts/ui-probe.ps1`.
- `spec-writing.md`: what a spec needs before implementation.

## Tests

```bat
dotnet test QuickMail.Tests/QuickMail.Tests.csproj -c Release
dotnet test QuickMail.Tests/QuickMail.Tests.csproj -c Release --filter "FullyQualifiedName~ClassName"
```

Test internals (xUnit v3 notes, the foreground-thread report, `WpfTests` collections, opt-in input and process tests) are in `.claude/rules/tests.md`.

## Architecture

Manual DI root in `App.xaml.cs` — no container. Services wired in `OnStartup`:
`ProfileContext` → `AccountService` → `CredentialService` → `OAuthService` → `ImapMailService` → `SmtpService` → `ConfigService` → `LocalStoreService` → `ContactService` → `TemplateService` → `RuleService` → `SyncService` → `ConnectivityService` → `OutboxService` → `ViewService` → `CommandRegistry` → `MainViewModel` → `MainWindow`.

Every service has a matching interface in `Services/I*.cs`. See `docs/ARCHITECTURE.md` for full service descriptions, runtime modes, and virtual folder sentinels.

## Key Conventions

- **MVVM strictly**: no business logic in code-behind. Code-behind is limited to UI-only concerns such as focus, keyboard routing, dialogs requested by the VM, and WebView2 host behavior.
- **Passwords**: never written to JSON; always use `CredentialService` (Windows Credential Manager). OAuth accounts bypass password storage.
- **HTML sandbox**: WebView2 `NavigateToString` uses strict CSP. Scripts, objects, frames, forms, remote images, and active handlers are blocked or stripped.
- **Heavy HTML rendering**: build reading-pane HTML off the UI thread; large/table-heavy messages use simplified reader mode before `NavigateToString`.
- **Plain-text links**: render http/https/mailto text as links, and open clicked links in the default browser rather than inside the reading pane.
- **A `Window` joins `Application.Current.Windows` at construction, not at `Show()`**, and leaves only on `Close()`. A window built and then dropped without being shown keeps the default `OnLastWindowClose` shutdown from firing — the zombie process that still holds the per-profile single-instance mutex (issue #252). If a factory may decide not to show what it just constructed, it must `Close()` it (see `ForFolderMoveCopy`), not return it for the caller to abandon.
- **Logging**: `LogService` appends to `quickmail.log`; `LogService.Debug()` writes only when `/debug` is present. Avoid logging credentials or unnecessary PII.
- **Inclusive language in documentation and UI text**: Use verbs like "activate", "select", "choose", or "press" instead of "click".
- **Screen reader references**: In documentation, release notes and commit messages, name a screen reader (JAWS, NVDA, Narrator) only when the change was actually tested with it, or the content is specific to it; otherwise say "screen readers". Never name a JAWS version or build in public text. UI text says "screen readers".
- **Commit subjects starting `#NNN:` are silently destroyed by rebase.** The house convention
  (`#333: remove the dead ViewModel`) collides with git's default commit-message cleanup, which
  strips lines beginning with `#` as comments. A `git rebase --continue` therefore drops the whole
  subject line and promotes the body's first line to subject — losing both the summary and the issue
  reference, with no warning. Seen for real on PR #467. Either amend with `--cleanup=verbatim`
  afterwards, or write the subject as `Fix #333: …` / `#333 —` so it does not start with `#`. Always
  check `git log --oneline -1` after rebasing a commit that uses this form.

### Screen Reader Announcement Infrastructure

All custom screen reader announcements are user-configurable and governed by `ConfigModel` settings (`config.ini`):

**Configuration settings** (in `[config.ini]`, all optional, default to `true` except spelling-while-typing):
- `CustomAnnouncements` — Master on/off switch for all programmatic announcements
- `AnnounceHints` — Instructional tips (e.g. "Press Escape to return")
- `AnnounceStatus` — Background progress (e.g. "Syncing…", "N messages loaded", connection state)
- `AnnounceResults` — Action outcomes (e.g. "3 messages copied", "Delete may not have completed")
- `AnnounceSpellingWhileTyping` — Misspellings during typing (off by default, adds overhead)
- `AnnounceSpellingWhileNavigating` — Misspellings on navigation

**Implementation rules:**
- **All custom announcements must go through `AccessibilityHelper.Announce(text, category, force)`**. Never call `RaiseNotificationEvent` directly.
- **Every call must pass a `category` argument** — maps to config settings above:
  - `AnnouncementCategory.Hint` → respects `AnnounceHints` setting
  - `AnnouncementCategory.Status` → respects `AnnounceStatus` setting (sync progress, loading, connection state)
  - `AnnouncementCategory.Result` → respects `AnnounceResults` setting (search counts, operation confirmations)
- **`force: true`** bypasses config settings — use only for meta-announcements (e.g. "Custom announcements toggled on/off"). All regular content respects user preferences.
- **Never announce what the platform already reports.** A standard control's own name, role, value, or state change — a radio button being chosen, a checkbox toggling, a list selection moving — is reported already, and how much of it is spoken is a decision the user has made in their own software. Announcing on top of that overrides their decision: an accessibility defect, not an accessibility feature. If a state change is not being reported, the control is behaving wrongly — fix the control. Settings announced radio-button choices for exactly this reason (f71f86f) when the real fault was that arrowing moved focus without selecting anything (#441); the announcement was deleted once the groups behaved correctly. A flag that mutes a custom announcement in some cases is a sign the announcement should not exist in any.
- **Do not bake instructional text into `AutomationProperties.Name`** on controls. Keep the name a short identifying label ("Search messages", not "Search messages. Press Tab to move to results."). If the instruction is worth surfacing, deliver it as a `Hint` announce at the moment the control is focused or activated.

**Example**: Sync status updates use `AnnouncementCategory.Status` so users who disable background progress announcements won't hear every folder completion. Message counts at sync end use `AnnouncementCategory.Status` (when `AnnounceStatus` is on) and appear as visual status bar text regardless (for sighted users and always-visible state).

### Screen Reader User Experience

Code to the standards: give every control the right role, states, name (the label, never its content) and value or text in UI Automation, and judge what a screen reader says against the same native Windows control, not against a theory of what it should say. Don't state how a screen reader behaves from general knowledge; measure it (the automation peer, a speech log) or ask. A screen reader user's report of what they hear is evidence and outranks a theory, and when a request about speech is ambiguous, ask what they hear now and what they expect before changing anything.

## The Message Editor (hosted WinUI) — Enforced

The compose body is WinUI 3's `RichEditBox` in a XAML island inside the WPF compose window
(#1099): `Controls/WinUiEditorHost` (the host), `Controls/WinUiRuntime` (starts WinUI on first
use), `Controls/RichEditDocument` (a formatted body, for HTML mode), `Helpers/RichBodyModel`
(the flat form a body takes between the two), and `Views/ComposeWindow.Editor.cs` /
`ComposeWindow.RichEditor.cs` (the wiring). **Settings → General → Composing → Use the new
message editor** (`UseNewEditor`; `NewMessageEditor` in `config.ini`; on by default) chooses it; off, the WPF `EditorTextBox` and
`EditorRichTextBox` run instead, and that path must keep working: it is the user's way back and
what runs if WinUI cannot start. It was chosen because WPF's text provider is where the
compose reading bugs were (#891, #1077, #300); do not "fix" a reading problem in the new editor
by going back to WPF without Kelly hearing both.

Every rule here was a real failure first. `Tools/EditorHostSpike/README.md` has the history.

- **No Windows App SDK code may run while the setting is off.** The SDK's auto-initializers are
  off in `Directory.Build.props`; `WinUiRuntime.EnsureStarted` does their work on first use,
  inside the try that falls back to the WPF editor. Reference only
  `Microsoft.WindowsAppSDK.WinUI`: the whole SDK's single-file exe does not start.
- **Ask Windows where focus is, not WPF.** WPF's `Keyboard.FocusedElement` is sometimes null
  while the island has focus, and then `IsKeyboardFocusWithin` is false and key events go to the
  window alone. Use `WinUiEditorHost.HasFocus` (and `ComposeWindow.AnyBodyHasFocus` /
  `FocusedHost`). The window's `HostedFocus_PreviewKeyDown` / `HostedFocus_KeyDown` give such
  keys to the editor's handlers; a new key handler on the host needs no extra wiring, but a new
  "is focus in the body?" check must not use `IsKeyboardFocusWithin` on a host.
- **WPF sees every key before the island, except Tab.** So command keys work from the body
  through the window's `PreviewKeyDown`, and Tab is handled inside WinUI (`TabPressed`). A key
  WPF leaves unhandled bubbles to the window: Escape reaches the Cancel button (`IsCancel`),
  and Ctrl+arrow is taken as focus navigation. `WinUiEditorHost.HandleKeyDown` sends the
  editor's keys straight to it; typed characters go through `TranslateCharCore`, or WPF's access
  keys take them ("t" moved focus to the To field).
- **An editor made a moment ago cannot take focus.** Use `FocusWhenReady`, and lay the grid out
  first (`ApplyComposeMode` does). Otherwise what the user types next goes to the editor that
  was just hidden.
- **Release the island while its container is being destroyed** (`WM_DESTROY` in `WndProc`).
  Disposing it after the window has closed is an access violation that ends the process with
  nothing in the log. WPF does not dispose an `HwndHost` on window close, so the window calls
  `WinUiEditorHost.Close()` from `Closed`.
- **WinUI raises `TextChanged` after the fact.** Never hold a flag across the call that caused
  it. Compare the text with what was last agreed (`_syncedBody`, `_newRichLoadedText`), and
  flush the body to the view model before anything reads it (`FlushNewEditorBody`).
- **The control resets fonts and sizes when it first loads**, after a body loaded as the window
  opened. `EditorLoaded` writes an unedited body again.
- **Hidden text is not hidden from a screen reader** in this control: NVDA read it and the caret
  walked through it. Do not store anything in hidden text. Paragraph properties RichEdit keeps
  but does not draw are what carry structure: right indent (quote depth), keep together (code
  block), keep with next / no line number / widow control (a table's cells, rows and tables).
- **Tables are one cell per line, by design.** NVDA read RichEdit's own table a row at a time
  with the cells run together. Do not switch to native tables without a listening test.
- **Spelling underlines stay off** (`IsSpellCheckEnabled = false`) unless Kelly decides
  otherwise: in this control they come with Windows' autocorrect, which changes typed words
  with nothing said. Spelling goes through `WindowsSpellChecker` and `PlainTextSpelling`.
- **Do not write `\uXXXX` escapes for special characters in these files.** They have been
  saved as raw, invisible characters by the tooling. Use `(char)0xFFFC`.
- **The exe's resource index is `resources.pri`**, so a renamed exe still finds WinUI's styles.
- **Test it in the VM.** The test assembly keeps compose windows on the WPF editors
  (`NewEditorOffInTests`); the new editor is proven by the walkthroughs and NVDA steps
  (`Tools/EditorPrototypes/nvda-steps/`), which compare it with the WPF editor on the same keys.

## Modal Dialog Rules — Enforced

These rules prevent a class of crashes (`STATUS_CALLBACK_RETURNED_THREAD_APT_CHANGED`) that
occur when parent-window UI is mutated while a modal dialog's message loop is still running.

### Every modal goes through `SafeModal`

Show message boxes and modal dialogs with `SafeModal.MessageBox`, `SafeModal.ShowDialog` or
`SafeModal.Run` (`Views/SafeModal.cs`), never `MessageBox.Show` or `.ShowDialog()` directly. It moves
keyboard focus out of the active window's WebView2 message body before the modal loop starts, and
afterwards puts it back the way Tab enters the body. With NVDA the reader then carries on from where
they were (measured in the VM, #1123). That replaced four site-by-site fixes of the same freeze
(#676, #728).

- A dialog with editable text opened over a message is still made modeless (below). `SafeModal` is for
  the modal boxes that remain.
- A box raised on behalf of a message window is owned by the window the user is in
  (`SafeModal.OwnerFor`).
- `ModalSiteTests` scans every .cs file under QuickMail/ and fails on any direct call. A file whose
  modals can never open over a body (it hosts no WebView2) can be allowlisted with its exact count and
  a reason. A file that hosts a WebView2 can't.

### Prefer modeless `Show()` for dialogs launched over a window with a live WebView2 — especially if they contain an editable text field

`ShowDialog()` runs a **nested message loop** on the UI thread. When such a dialog is opened
on top of a window that hosts a live WebView2 (e.g. the reading pane or a `MessageWindow`),
and the dialog contains an editable `TextBox`, focusing that text field with a screen reader
active can **hard-deadlock the UI thread** — the dispatcher freezes and *all* keyboard input
to the app stops. The screen reader's synchronous UIA query, the editable control's text/COM
activation, the out-of-process WebView2 UIA provider, and the nested modal loop combine into
a cross-apartment STA wait that never resolves.

This is the root cause of the GrabAddresses keyboard lockup. The fix was to launch the dialog
with `.Show()` (modeless) instead of `.ShowDialog()`. The compose window — modeless, editable,
and used constantly without issue — is the proof that modeless is the safe pattern.

- ✅ `new GrabAddressesDialog(...) { Owner = this }.Show();` when the dialog has editable text
  and is opened over an open message.
- ❌ `…ShowDialog();` for the same dialog — modal nesting + editable text + WebView2 + screen
  reader = frozen dispatcher.
- A vanilla `TextBox` is **not** the problem (editable boxes work everywhere else in the app,
  all modeless). Do **not** chase exotic "the screen reader redirects focus" theories, disable
  the input-method/TSF context, or remove `Focus()` calls — those are red herrings. The
  differentiator is the **modal nested message loop**, so look there first.

**Modeless trade-off to handle:** a modeless window has no `DialogResult`, so `IsCancel="True"`
and Escape no longer auto-close it. Wire Cancel and Escape to `Close()` explicitly (a
`PreviewKeyDown` Escape handler — guarded so it does not steal Escape from an open ComboBox
dropdown — plus a Cancel `Click` handler). Save handlers should call `Close()` directly.

### Never fire ViewsChanged (or any event that triggers UpdateSavedViews / RebuildViewsMenu) while a modal dialog is open

`ShowDialog()` blocks the caller but runs a nested message loop.  If code inside the dialog
fires an event that causes the **parent window** to rebuild its menu, re-query the folder tree,
or otherwise touch WPF objects — all while the dialog's loop is still active — the UI thread
enters a re-entrant state that violates COM apartment rules and crashes the app.

- ✅ Fire `ViewsChanged` **after** `dialog.ShowDialog()` returns (the dialog is gone, its message loop is dead).
- ✅ If you need the parent to sync state, set a flag or let the caller call `UpdateSavedViews()` post-close.
- ❌ `vmVm.ViewsChanged += (_, _) => _vm.UpdateSavedViews();` before `dialog.ShowDialog()` — this crashes on Delete, Save, or any in-dialog operation that raises the event.
- ❌ Calling `ViewsChanged?.Invoke(...)` from `OnClosing` — the message loop is still unwinding.

This was the root cause of two separate crashes: Escape in the Save View dialog, and Delete/Save in the View Manager.

### Event subscriptions on dialog VMs must be cleaned up

If you subscribe to a VM event before `ShowDialog()`, unsubscribe after — even if the VM is
short-lived — to prevent ghost callbacks if the object graph is retained longer than expected.

```csharp
void OnChanged(object? s, EventArgs e) { ... }
vmVm.SomeEvent += OnChanged;
dialog.ShowDialog();
vmVm.SomeEvent -= OnChanged;   // always pair += with -=
```

### XAML element names in tests must use `as` + `Assert.NotNull`

`window.FindName("ElementName")` returns `null` if the element is renamed or removed from XAML.
A direct cast `(Button)null` silently produces a null reference; `.Visibility` then throws
`NullReferenceException` with no indication of which element is missing.

- ✅ `var btn = window.FindName("MyButton") as Button; Assert.NotNull(btn);`
- ❌ `var btn = (Button)window.FindName("MyButton");`  — crashes instead of failing cleanly

### Data validation at entry points, not exit points

Virtual folder sentinel strings (`FullName` starting with `\x00`) must be excluded when saving
view state.  Use `IsRealImapFolder()` in `ViewManagerViewModel` at the point where a folder
**enters** a saved view.  Defensive guards in load/fetch code are belt-and-suspenders only;
they should never be the primary protection.

## IDisposable Rules — Enforced

Fixing CA1001 by implementing `IDisposable` is only half the job. Before the PR can merge, verify the full ownership chain:

### Always cancel before disposing a CancellationTokenSource

```csharp
// Wrong — in-flight tasks get ObjectDisposedException instead of OperationCanceledException
public void Dispose() { _cts.Dispose(); }

// Correct — Cancel is safe to call twice; sends the clean signal before the handle is released
public void Dispose() { _cts.Cancel(); _cts.Dispose(); GC.SuppressFinalize(this); }
```

### Verify Dispose() is actually called

Adding `IDisposable` to a class means nothing unless something calls `Dispose()`. For every new `IDisposable` implementation, identify where `Dispose()` is called before the PR is merged:

- **Services created in `App.xaml.cs`**: store in a private field; call `?.Dispose()` in `OnExit`.
- **ViewModels owned by a Window**: call `vm.Dispose()` in `OnClosed` (not `OnClosing` — the window may still cancel the close and stay open).
- **Process-lifetime singletons where disposal is genuinely a no-op**: suppress CA1001 with a `[SuppressMessage]` explaining why nothing calls Dispose, rather than implementing the interface.

### `[RelayCommand]` methods must stay instance methods

Do not make a `[RelayCommand]` method `static` to satisfy CA1822. Use `#pragma warning disable CA1822` instead. Static relay commands are unidiomatic in CommunityToolkit.Mvvm and lose integration with the owning `ObservableObject` instance.

### `#pragma warning disable` comments must state the real reason

When suppressing a warning, the comment must state *why* the suppression is correct, not just echo the warning text. Two common mistakes found in this codebase:

- ❌ `// instance property required for XAML data binding` — XAML can bind to static properties; the real reason is `[NotifyPropertyChangedFor]` fires `PropertyChanged` on the instance.
- ❌ `// Window subclasses cannot implement IDisposable` — they can; the real reason is WPF does not call `Dispose` on `Window` instances.

## MVVM Rules — Enforced

These rules apply to every change. Violations must be corrected before a PR can merge.

### ViewModels must not touch the View layer

- **No `MessageBox`, `Window`, or any `System.Windows` UI type in a ViewModel.** Confirmation dialogs, alerts, and window navigation must be requested via an event or callback that the View subscribes to.
  - ✅ `public event Action? ConfirmDeleteRequested;` — raise it from the VM; the View shows the dialog and calls back.
  - ❌ `MessageBox.Show("Delete?", ...)` inside a ViewModel method.
- **No direct references to controls** (`TextBox`, `ListBox`, `Button`, etc.) in a ViewModel. Expose properties and commands; let bindings do the wiring.
- **No `Dispatcher` calls in a ViewModel.** If you need to marshal to the UI thread, use `Application.Current.Dispatcher` only in Views or services, never in a VM.

### Code-behind must not duplicate bindings

- If a control is already bound two-way to a VM property, **do not also set that control's value directly in code-behind**. Pick one path: either the binding, or explicit code-behind assignment — not both.
  - ✅ `vm.NewName = contact.DisplayName;` — updates the VM; the binding propagates to the TextBox.
  - ❌ `NewNameBox.Text = contact.DisplayName;` when `NewNameBox` is already bound to `vm.NewName`.

### Code-behind is allowed only for UI-only concerns

Permitted in `.xaml.cs`:
- Keyboard shortcut wiring (`PreviewKeyDown`, `KeyDown`)
- Focus management (`element.Focus()`, `Keyboard.Focus()`)
- WebView2 navigation and CSP setup
- Subscribing to VM events and showing dialogs in response
- Animation or visual-state transitions that have no business logic

Not permitted in `.xaml.cs`:
- Business logic, data transformation, or validation
- Direct calls to services (`ImapMailService`, `ContactService`, etc.)
- State decisions ("if account has unread messages, do X")

### Async event handlers in Views

- `async void` event handlers are acceptable **only** in Views (code-behind) for fire-and-forget UI reactions.
- When an `async void` handler calls a service that may be slow (e.g. autocomplete search), use a `CancellationTokenSource` field — cancel and replace it on each invocation so stale results from a superseded call never overwrite fresher results.

## New Window Checklist — Apply When Creating Any Window Subclass

Every `Window` subclass requires all of the following before it is committed:

- **F6 / Shift+F6 focus cycle.** Define the logical pane stops (e.g. toolbar, header fields, body). Implement a cycle method and handle `F6` / `Shift+F6` in `PreviewKeyDown`.
- **WebView2 F6 relay.** If the window contains a WebView2, the injected JS keydown script must relay `F6` and `Shift+F6` as postMessages back to WPF, exactly as `MainWindow` does. Without this, F6 pressed inside the body is swallowed and the cycle breaks.
- **Command palette.** Wire `Ctrl+Shift+P` to open a local command palette containing all window-scoped actions (close, navigate, move, etc.). Follow the pattern in `ComposeWindow.xaml.cs`. Actions that have no default hotkey still belong in the palette so users can discover them.
- **Cancellation token.** Any async load must use a `CancellationTokenSource` field. Cancel and dispose it in `OnClosing`. Re-create it at the start of each new load so navigating away cancels in-flight fetches.
- **Focus restoration on close.** Capture the originating focused element (or its index) before the window opens. When the window closes, explicitly return focus to that position. WPF's default return-to-owner behaviour is not reliable for virtualised list items.

## Feature Checklist — Apply Before Committing Any New Feature

Before a feature branch is committed:

1. **Exercise every entry point.** A message-opening feature must be tested from the flat message list, the conversations tree, and the from/to group trees. A feature that only works from one view is incomplete.
2. **Exercise every configured mode.** If a feature has a mode setting (e.g. ReadingPane / Tab / Window), verify it works correctly in every mode before committing.
3. **Keyboard-only walkthrough.** Perform the full user journey using only the keyboard — Tab, arrow keys, Enter, Escape, F6. If focus is lost or stranded at any point, it is a bug, not a follow-up.
4. **No silent empty state from caught exceptions.** A `catch` block that swallows an exception and leaves the UI blank is never acceptable. If a primary data source fails (e.g. SQLite unavailable in `--online` mode), the catch must fall through to a visible fallback (e.g. IMAP fetch) or surface an error. Catch blocks that silently return convert failures into debugging marathons. See the **standard fetch pattern** in `docs/ARCHITECTURE.md` — the local store and IMAP calls must be in separate catch scopes so a local store failure does not prevent the IMAP fallback from running.
5. **Test in `--online` mode** for any feature that calls `LocalStoreService`. Run with `--online` and verify the feature works correctly from IMAP alone. Features that only pass in normal mode are incomplete.
6. **If the feature affects startup state, verify it activates before the user sees content.** Any feature that influences what the user sees or hears at launch (default view, folder selection, announcement text, connection status, etc.) must be applied in `InitialLoadAsync`, not deferred to the end of `StartBackgroundSyncAsync`. Deferring to post-sync means the user sees a different state for 20–40 seconds before the feature takes effect.

## Visual Quality — Enforced

QuickMail is built screen-reader-first by a developer who cannot see the screen. The
visual channel is covered by measurement and tooling, never by assumption.

### Grounding rules for any visual claim

- **No screenshot, no claim.** A statement about how the UI looks must cite a specific
  captured image. Reviews written from memory or general knowledge of "how WPF looks"
  are speculation, and speculation is not a work item.
- **Contrast is computed, never eyeballed.** Use the WCAG math in `BuiltInThemeTests`
  against the theme token JSON. (History: an external review claimed text-contrast
  problems that measured 7:1–15:1, and missed real border/focus failures that
  measurement caught in minutes.)
- **Hedged language is a rejection signal.** "Can/may/likely/risks being" describes a
  color family, not this app. Findings state what is visible, in which image.
