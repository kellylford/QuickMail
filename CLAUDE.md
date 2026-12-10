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

## Tests

xUnit v3 (`xunit.v3` 4.0.2) with `Xunit.StaFact` 4.0.24 for WPF STA-thread tests. Note the v3 API
differences from v2: async tests take `TestContext.Current.CancellationToken` (xUnit1051), and
`Assert.Skip`/`SkipWhen` replace the v2 skip patterns. Both test projects set
`IsTestingPlatformApplication=false`: xunit 4 otherwise makes them Microsoft Testing Platform apps,
which the .NET 10 SDK's VSTest-mode `dotnet test` (what CI and the commands below use) refuses to run.
xunit fails a run in which every test passed when the test process is still alive 11 s after the
run ("Foreground threads were left running, forcing process exit" in the trx, `[FATAL ERROR]
TestPipelineException` in the log). Despite the wording, that is a timer and not a look at the
threads: a foreground thread and a hang in shutdown (a `ProcessExit` handler that never returns,
say) look the same. Xunit.StaFact makes its STA threads foreground, so
`ShutDownStaDispatcherAttribute.Before` marks them background; any thread a test starts itself
must set `IsBackground = true` too. That alone did not stop it in CI, so CI runs the tests through
`scripts/run-unit-tests.ps1`, which starts a thread watch (`Tools/ThreadSnapshot`) as a separate
process. The test assembly writes a marker when its last test has run (`ForegroundThreadReport`,
`QUICKMAIL_TESTS_DONE_MARKER`, set by the script), and if the process is still alive 5 s later the
watcher writes a minidump and every managed thread's stack, foreground and background, the main
thread labeled, to `foreground-threads.txt`, ending with when the process exited. A clean full run
can still be exiting at 5 s, so the Test step prints the report only when `dotnet test` failed; it
is uploaded with the trx either way: read it there rather than guessing. It has never reproduced in the test VM. Two reports taken
inside the test process (at exit, then by a watch thread that looked only at foreground threads)
found nothing on the runs that failed (#1138), which is why the snapshot is out of process; the
`thread-watch-proof` job proves it on every run with a deliberate straggler
(`DeliberateStragglerTests`, enabled only by `QUICKMAIL_DELIBERATE_STRAGGLER`). A child process
that runs this test assembly must not inherit the marker variable.

```bat
dotnet test QuickMail.Tests/QuickMail.Tests.csproj -c Release
dotnet test QuickMail.Tests/QuickMail.Tests.csproj -c Release --filter "FullyQualifiedName~ClassName"
```

**A test class that shows a window must be in `[Collection("WpfTests")]`** (or a collection with
`DisableParallelization = true`). Collections run in parallel, and a window shown on another test
thread takes keyboard focus from whichever focus or tab-order test is running in WpfTests, which then
fails at random. `WindowTestCollectionGuard` fails any test that activates a window on its own STA
thread outside those collections, every run. It cannot see a window shown on a thread the test
starts, through another thread's dispatcher, or in a child process, so a test that does any of those
still has to be put in the right collection by hand.

All tests use `StubServices.cs` stub implementations to avoid real network and credential calls. Key test classes in `QuickMail.Tests/`:

- **ViewModelConstructionTests** — VM instantiation with stub services (catches init crashes)
- **XamlParseTests** — XAML loads without `XamlParseException` (requires STA thread via `[StaFact]`)
- **LocalStoreServiceTests** — SQLite round-trip tests
- **SettingsViewModelTests** — settings persistence and hotkey binding logic
- **CommandRegistryTests** / **ViewManagerHotkeyIntegrationTests** — command registration and hotkey override
- **RuleServiceTests** / **UnifiedRulesViewModelTests** / **RuleEditorValidationTests** — rule matching, the rules window, and the rule editor's save checks
- **ComposeViewModelReplyTests** / **ComposeViewModelTemplateTests** — compose VM behavior
- **ConversationBuilderTests** / **SenderGroupBuilderTests** — grouping utilities
- **SavedViewsTests** / **ViewManagerViewModelTests** — saved-view persistence and management
- **TemplateServiceTests** / **TemplatePickerViewModelTests** — message template CRUD
- **TabSessionModelTests** / **MainViewModelTabTests** — tab titles and tab management. The tab tests
  cover Tab mode and reading-pane mode separately: they genuinely diverge (in Tab mode a permanent
  `MessageListTabViewModel` pins index 0, the strip never hides, and it is the fallback when the last
  message tab closes), and conflating them is the likely regression.
- **ComposeWindowTitleTests** / **WindowingPreferencesTests** — compose window title derivation, and
  `MessageOpenMode` round-tripping through `config.ini`
- **ProfileContextTests** — profile directory validation
- **IcsModelTests**, **MessageFilterTests**, **TutorialViewModelTests**, **SessionFeaturesTests**, **BatchObservableCollectionTests**
- **TypeAheadWiringTests** — deterministic guards that every WPF `TextSearch` list declares a `TextSearch.TextPath` and that the path resolves to a real property on its item type. Register any new type-ahead list in its `Sites` table; the suite fails if you don't.

### Synthesized-input tests are opt-in

Tests that drive real keystrokes at a shown window are gated behind `QUICKMAIL_RUN_INPUT_TESTS=1` (CI sets it) and skip with a visible reason otherwise — they depend on focus and elapsed time, so anything on the machine that reacts to windows appearing perturbs them (issue #380). Gate a new one with:

```csharp
[StaFact(Skip = InputTests.SkipReason,
         SkipUnless = nameof(InputTests.Enabled), SkipType = typeof(InputTests))]
```

Do **not** subclass `FactAttribute` to do this — that trips `xUnit3003` (losing the source-file/line info IDE test navigation uses) and is evaluated at discovery rather than execution.

**MouseClickInputTests** is the mouse half of the same bargain (`InputTests.MouseSkipReason`): real `SendInput` clicks at real screen coordinates against a real `MainWindow`, which is the only rung that can prove a click on a given pixel ends up running a given handler. Everything the harness needed to learn is written up in the file's header and in `RealMouse.cs`; the four that will bite anyone extending it:

- **The window runs on its own thread with a real `Dispatcher.Run()` loop.** Pumping it from the test thread with `DispatcherFrame`/`PushFrame` instead is a nested message loop over a live WebView2 — the deadlock the Modal Dialog Rules below describe — and it duly hung the suite.
- **`SendInput` only queues.** Waiting for the dispatcher to go idle races the input it is meant to be waiting for; wait for delivery (`Delivered()`), not for idle.
- **Use `InputHitTest`, never `VisualTreeHelper.HitTest`,** to ask what a click would land on. The latter is a geometric test that cheerfully returns visuals inside a **collapsed** subtree, still carrying their last-arranged bounds — a hidden pane answering for the visible one underneath it.
- **Give the fixture an account.** With none, start-up opens the Account Manager *modally*, which disables the window under test: it receives no input at all while remaining the window `WindowFromPoint` names and hit-testing correctly in WPF, so every click looks exactly like a click the app ignored.

Tests that launch a child process and time it (`UninstallDataPromptTests`, which runs the uninstall prompt's script through `powershell.exe`) are opt-in the same way, behind `QUICKMAIL_RUN_PROCESS_TESTS=1` (`ProcessTests`), which CI also sets and guards. With them in full local runs the test host crashed (0xC0000602) about half the time on a machine with a screen reader running. The cause is unknown and not these tests alone — a run with them skipped crashed too (0xC0000005) — so treat local test-host crashes as their own problem, not a reason to delete these tests.

## User Guide Publishing

The user guide (`docs/USER-GUIDE.md`) is automatically converted to HTML and published to GitHub Pages via `.github/workflows/publish-user-guide.yml`.

### Publishing the User Guide

**Manual publish** — any time, independent of release:
1. Go to **Actions** → **Publish User Guide** → **Run workflow** (green button), **on `main`**
2. Workflow generates single-page (`full.html`) and sectioned HTML with navigation (`index.html`)
3. Deployed to `https://kellylford.github.io/QuickMail/`

The deploy goes through the `github-pages` environment, which admits only `main` and `v*`
tags, so a run started on any other branch is refused rather than publishing that branch.

**Automatic publish** — the `publish-guide` job at the end of `quickmail.yml` calls this
workflow after the release job, on every `v*` tag.

There is no `release: published` trigger any more. It never fired for our releases
(`softprops/action-gh-release` creates them with `GITHUB_TOKEN`, and GitHub does not start
workflow runs from events a `GITHUB_TOKEN` raised — 0.8.44 shipped with the site still
saying 0.8.43 because of it), and for a release made by hand it let anyone with write access
republish an old tag's docs. The publish job runs only on `main` or in a `v*` tag push's
release run; after a release made by hand, run the workflow on `main`.

The version shown on the page comes from the **v\* tags**, not from anything in
`USER-GUIDE.md` — the guide contains no version string. It is the tag on the commit being
published, and failing that the newest tag in the checkout, so a run by hand mid-cycle
names the version people can actually download. It used to read `<Version>` from
`QuickMail.csproj`, which is the version being *worked on*: identical on a tag, but a
mid-cycle run then published a guide announcing a version that did not exist yet. A site
showing a stale version means the workflow has not run since the last release, never that
a document needs editing. The publish must still run from the tagged commit so the content
matches the release; `needs: build` in the same run guarantees that, and the checkout uses
`fetch-depth: 0` because the tags are now load-bearing.

**Every released version needs `docs/release-notes-vX.Y.Z.md`.** `scripts/build-release-history.py`
generates one page per release from those files, plus `releases.html` listing them all, and
the User Guide's Release History section points at it. The script is driven by the tags: a
notes file with no tag is an unreleased version and stays out of the history, and a tag with
no notes file **fails the run** rather than quietly dropping that release from the record.
It strips the Reporting Issues and Download footers, but only where they are a trailing
block — an older file that opens with a download table keeps it, since prose was written
inside those sections up to 0.8.34. Run it with `--dry-run` to check what it would generate
without needing pandoc.

**Before you ship a release**: Update `docs/USER-GUIDE.md` with any changes. The tag
publishes it; a manual run is only for guide edits between releases.

**The Pages site is more than the user guide.** Every deploy (GitHub's `actions/deploy-pages`, formerly `peaceiris/actions-gh-pages` onto a `gh-pages` branch) replaces the whole site, so anything that is not written into `build/docs/` during the workflow is deleted on deploy — there is no branch to add a file to by hand, and the old `gh-pages` branch is no longer served. That is why `docs/privacy.html` 404'd for months while sitting in the repository (issue #556). Every standalone page is therefore either generated (the articles step) or copied (`docs/privacy.html`) inside the workflow. The privacy URL, `https://kellylford.github.io/QuickMail/privacy.html`, is cited by Google OAuth verification and by the winget manifest's `PrivacyUrl`; the copy step fails the run rather than deploying without it.

**Keep `docs/privacy.html` current with the code.** It enumerates the OAuth scopes QuickMail requests, every network destination it contacts, and what a bug report carries. Adding a scope (`Services/OAuthService.cs`, `Services/GoogleOAuthService.cs`), a new outbound host, or a new field in a bug report means updating that page in the same change, and giving it a new effective date.

**Release notes structure**: Every `docs/release-notes-vX.Y.Z.md` runs in this order — what is new (the Changed/Fixed sections), then the **Reporting Issues** footer, then the **Download** footer last. What shipped is what people came to read; the download table is reference material and does not go first. The canonical text of both footers lives in `docs/reporting-issues-footer.md` and `docs/download-footer.md` — copy the section below each one's divider. Keep Reporting Issues in sync with the User Guide's page (`reporting-issues.html`), and replace every `X.Y.Z` in the Download footer with the version being released.

The Download footer's asset links are **live URLs written before the release exists**: `https://github.com/kellylford/QuickMail/releases/download/v<TAG>/<ASSET>` is predictable, and the four asset names are exactly what `quickmail.yml` uploads, so they resolve the moment the tag's release is published. If you rename a release asset in that workflow, fix `docs/download-footer.md` in the same change or every future release ships four dead links.

### GitHub Pages Setup (One-time)

Run the setup script once:
```bat
.\scripts\setup-gh-pages.ps1
```

This sets GitHub Pages to serve what `publish-user-guide.yml` deploys (build type "GitHub Actions"), not a branch. Serving a branch would let anyone with write access publish the site by pushing to it. The published guide appears at `https://kellylford.github.io/QuickMail/`.

## Secrets, environments and releasing

A collaborator with write access must not be able to read a secret, sign, release, deploy the
relay or publish the website from a branch of their own. Repository secrets cannot promise
that — any workflow pushed to any branch can read them — so **every secret belongs in a GitHub
environment**, and the environment's protection decides which runs get in. The table is the
intended layout. Where each secret actually is today is kept in the maintainer's private notes
(Claude's project memory); check there before touching any secret:

| Environment | Protection | Secrets | Entered by |
|---|---|---|---|
| `azure-signing` | Kelly's approval | `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `GOOGLE_CLIENT_ID`, `GOOGLE_CLIENT_SECRET`, `BUG_REPORT_RELAY_KEY` | `quickmail.yml` `build` on `v*` tags only; `build-installer.yml` |
| `relay` | `main` only | `CLOUDFLARE_API_TOKEN`, `RELAY_GITHUB_APP_ID`, `RELAY_GITHUB_INSTALLATION_ID`, `RELAY_GITHUB_PRIVATE_KEY`, `BUG_REPORT_RELAY_KEY` | `deploy-relay.yml` `deploy` |
| `live-smoke` | `main` only | `LIVE_IMAP_HOST`, `LIVE_IMAP_PORT`, `LIVE_IMAP_SSL`, `LIVE_SMTP_HOST`, `LIVE_SMTP_PORT`, `LIVE_SMTP_SSL`, `LIVE_USER`, `LIVE_PASSWORD` | `live-smoke.yml` |
| `github-pages` | `main` and `v*` tags | none | `publish-user-guide.yml` |
| `winget` | `main` and `v*` tags | `WINGET_TOKEN` (Kelly's classic PAT, `public_repo`: write to all his public repos, and his admin role bypasses the rulesets) | `winget-submit.yml`, called by `quickmail.yml`'s `winget` job after each release (tag-only; it must pass `WINGET_TOKEN` by name, or the reusable workflow gets an empty string, #1006), or by hand (real submissions Kelly only) |

A job in an environment gets the environment's copy of a secret name if there is one, and the
repository's otherwise. **Never delete a repository secret** (step 7 below) before its value
has been entered in its environment and a run there has proved it: deleting first breaks
signing, Google sign-in in released builds, bug reports, relay deploys and Live Smoke. GitHub
never shows a secret's value, so moving one means entering it again; the copies cannot be
compared afterwards. Fork pull requests run without secrets, and no workflow uses
`pull_request_target`. **Before giving anyone write access**, check the private notes on where
the secrets are and on the Live Smoke exposure (Live Smoke runs app code alongside the mailbox
password); both must be resolved first.

These protections lean on two repository rules as well, and neither may be loosened: the
**"Tags: admins only"** tag ruleset (otherwise a collaborator could push a `v*` tag and the
`github-pages` environment would admit their run), and **code-owner review on `main`**
(otherwise a collaborator could merge an edited workflow to `main` and the main-only
environments would hand it their secrets).

- **Pull requests, `main` pushes, CodeQL, the flaky hunt and the winget matrix read no
  secrets.** They compile against empty placeholder credentials written by
  `scripts/write-credential-partials.ps1`; nothing they run signs in to Google or files a bug
  report. Do not add a `secrets.` reference to any of them: whatever such a job can read, any
  collaborator can read. Release builds call the script with `-Release`, which fails the run
  if a value is missing rather than shipping an app whose Google sign-in silently fails.
- `BUG_REPORT_RELAY_KEY` is in two environments and **the two copies must match** — the app
  compiled in `azure-signing` sends the key the Worker deployed from `relay` checks.
- Every workflow declares its own `permissions:`; set the repository default token to
  read-only (Settings → Actions → Workflow permissions).

**Settings that go with this** (all at once, right around merging the change that brought it
in, or releases break or holes stay open):
1. Create the environments and their secrets as in the table above.
2. `azure-signing`: Kelly as required reviewer, no self-review bypass for others.
3. `relay` and `live-smoke`: deployment branches `main` only.
4. Pages: build type "GitHub Actions" (`scripts/setup-gh-pages.ps1`). `github-pages`:
   deployment branches `main` and tags `v*` only — remove `gh-pages`, which would let anyone
   push a workflow to that branch and deploy from it.
5. `main` ruleset: require review from Code Owners.
6. Workflow permissions default: read.
7. Delete **every** repository secret (`gh secret list` must come back empty), including any
   no workflow uses. A repository secret left behind is readable from any branch. **Only
   safe after step 1 is done and proven** (see above).

**A tag run waits for Kelly's approval.** Pushing `v<version>` starts `quickmail.yml`, whose
`build` job then waits on `azure-signing`. After Kelly says "go", approve **only the tag run he
asked for** — never a run on someone else's branch, never a `build-installer.yml` run you did
not start for him, and never by removing the environment's reviewer:

```bash
env_id=$(gh api repos/kellylford/QuickMail/environments/azure-signing --jq .id)
id=$(gh run list -R kellylford/QuickMail -w QuickMail -b v<version> --json databaseId -q '.[0].databaseId')
gh api repos/kellylford/QuickMail/actions/runs/$id/pending_deployments   # check it is the tag run, waiting on azure-signing
gh api -X POST repos/kellylford/QuickMail/actions/runs/$id/pending_deployments -F "environment_ids[]=$env_id" -f state=approved -f comment=release
```

The on-demand signed installer (`build-installer.yml`) waits for the same approval, because
it signs and can be started on any branch.

### Help Menu Link

Users access the guide via **Help** → **Open User Guide** (F1). The link in `MainViewModel.ViewUserGuide()` points to `https://kellylford.github.io/QuickMail/`.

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
- **Folder picker**: `FolderPickerWindow` has two presentations. `useTreeView: true` opens a folder tree — use it wherever the user is choosing a destination folder they already know from the folder tree (move/copy message, move/copy folder, a rule's target folder; issues #250, #431), and default new destination pickers to it. The flat virtualized list with a search box (`/` moves focus to search) is now only what "Go to Folder" needs, being the only picker that also offers the virtual folders (All Inboxes, All Mail, …). Reach a destination picker through its named factory — `ForFolderMoveCopy`, `ForRuleTarget` — rather than the constructor: the factory is what the presentation tests can exercise without standing up the owning window, and a call site that goes back to `new FolderPickerWindow(...)` is exactly the regression #431 reported. **A picker must not open with nothing selected** — a tree with no selection announces the tree and no item, and leaves the user to work out that Down is what starts things. Every destination picker passes `initialFolder`: the folder the user came from, or for a rule the folder it already files into. Tree mode stands something in when that folder is not in the tree (the parent it is being moved out of, else the first real folder), and never opens on a header or path segment, which carry no folder and leave `Open` disabled.
- **Folder destinations are account-scoped**: the mail backends move and copy by *name* over the source account's connection and never look at the destination's `AccountId`. Offering another account's folders is therefore not merely useless — with a name collision ("Archive") it silently acts on the wrong folder. `FolderPickerWindow.ForFolderMoveCopy` scopes to the one owning account, and `ForRuleTarget` to the rule's account (a rule files within one mailbox); any new destination picker must too. `ForRuleTarget` falls back to every account when the rule has no account or that account has no cached folders — an unscoped picker beats an empty one, and an empty tree is a dead end the user cannot get a folder out of. **Messages** are the exception, since #929: `MainViewModel.TransferAsync` moves and copies them between accounts by downloading each original and calling `IMailService.AppendMessageAsync` on the destination's own account, so `MainWindow.BuildMessageFolderPicker` offers every account whose backend `CanAppendMessages` (IMAP and POP3; not Graph, which would file the message as a draft). Same-account groups still go through MOVE/COPY by name, which is correct there. Route any new message-transfer path through `TransferAsync`, never straight to `MoveMessagesAsync` with a destination from another account. Folders themselves stay account-scoped. **Opened messages** (a .eml file, an attached email; #939) live in `OpenedMessageService` under the reserved `OpenedMessageService.AccountId`, registered with the router, so every read path works on them unchanged. That id is in no account list: code that looks an account up by a message's `AccountId` must cope with finding none (`MainViewModel.SendingAccountFor` picks the default account for replies), and a window showing one has `IsInMailbox` false.
- **A `Window` joins `Application.Current.Windows` at construction, not at `Show()`**, and leaves only on `Close()`. A window built and then dropped without being shown keeps the default `OnLastWindowClose` shutdown from firing — the zombie process that still holds the per-profile single-instance mutex (issue #252). If a factory may decide not to show what it just constructed, it must `Close()` it (see `ForFolderMoveCopy`), not return it for the caller to abandon.
- **Logging**: `LogService` appends to `quickmail.log`; `LogService.Debug()` writes only when `/debug` is present. Avoid logging credentials or unnecessary PII.
- **Inclusive language in documentation and UI text**: Use verbs like "activate", "select", "choose", or "press" instead of "click".
- **Screen reader references**: Do not name a specific screen reader product (NVDA, JAWS, VoiceOver, Narrator, etc.) in documentation, release notes, commit messages, or UI text unless the content is specific to that product. Use the generic term "screen readers" instead.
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

### Screen Reader User Experience — Defer to User Expertise

**Critical principle**: When working on accessibility features, AI should NEVER make claims about how screen readers work or what the user experience is without explicit user guidance. The person using the assistive technology is the expert.

- **Never assume** screen reader behavior based on training data or general knowledge
- **Always ask clarifying questions** about what the user actually hears/experiences rather than explaining it back to them
- **Trust the user's report** of their actual experience — they have the real data from using the technology
- **Document user feedback** accurately — if a user with decades of assistive technology experience reports a problem, that report is authoritative

When accessibility issues arise, the investigation should be user-centric:
1. Ask: "What do you hear/experience right now?"
2. Ask: "What should you hear/experience instead?"
3. Verify the fix matches the user's actual experience, not theoretical expectations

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

## Keyboard Shortcuts — Enforced

Every user-facing keyboard shortcut **must** be registered in `CommandRegistry` via a `Register(new CommandDefinition(...))` call. Registrations live in two files. `MainWindow.xaml.cs` registers the larger share, in `OnLoaded`: commands that need the window's controls or focus (focus moves, tabs, folder-tree and calendar commands, clipboard, save and print). `MainViewModel.cs` registers the VM-backed actions (mail, view, sort and filter, account, help) in `RegisterCommands`, plus the run-time ones: themes in `RegisterThemeCommands`, saved views in `RegisterOneViewCommand`, and `help.connectionDiagnostics` in `ApplyConnectionDiagnosticsSetting`; the `MainViewModel.SettingsImport.cs` partial registers `settings.export` / `settings.import`. Every one needs a row in `docs/KEYBOARD-SHORTCUTS.md` (`KeyboardShortcutsDocTests`). When adding a command, follow whichever file already registers the related commands. This is not optional: registration is what makes the shortcut appear in the **keyboard customizations** dialog and in the **Command Palette**.

### Rules

- **Register first, hardcode never.** Do not add a raw `if (modifiers == ... && key == ...)` block in `PreviewKeyDown` for a new action. Register the command with `defaultKey` / `defaultModifiers` and let the registry dispatch it.
- **Six exceptions** are allowed to remain hardcoded (they are framework-level or in-control, not user actions):
  - `Ctrl+Shift+P` — opens the Command Palette itself (cannot dispatch through the palette)
  - Navigation shortcuts `Ctrl+0–3`, `Ctrl+9`, `Ctrl+Y`, `F6` — focus-only pane jumps with no associated command title
  - The stepping gestures inside `Controls/DateTimeField` (arrows, Shift+arrows, Page keys) — in-field editing keys like the arrow keys inside any `TextBox`, meaningless outside the field. See `docs/KEYBOARD-SHORTCUTS.md`.
  - Left/Right/Home/End on a tab header (`Helpers/TabStripNavigation.cs`, issue #528) — in-control navigation, the same kind as the arrow keys inside a list box, and meaningless outside a tab strip. See `docs/KEYBOARD-SHORTCUTS.md`.
  - Tab/Shift+Tab across the folder picker's tree/buttons boundary (`FolderPickerWindow.HandleTreeTab`) — framework focus navigation with no command title, wired by hand only because WPF's reverse traversal cannot enter a `TreeView` at all (`TreeViewItem` leaves `IsTabStop` false). See `docs/KEYBOARD-SHORTCUTS.md`.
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

## Accessibility Checklist — Apply to Every XAML Change

Before committing any XAML, verify each of these:

- **`AutomationProperties.Name` is a short label only.** No descriptions, no role names (not "tab", "button", "checkbox"), no keyboard shortcuts, no sentences. The screen reader already announces the role; repeating it doubles the speech. Wrong: `"General settings tab"`. Right: `"General settings"`.
- **Hints and usage instructions go through `AccessibilityHelper.Announce`**, not into `AutomationProperties.Name`. If a keyboard shortcut or usage tip is worth surfacing, deliver it as `AnnouncementCategory.Hint` when the control is first focused — where the user's hint preference applies.
- **Radio button groups have one tab stop.** The container must have `KeyboardNavigation.TabNavigation="Once"` and `KeyboardNavigation.DirectionalNavigation="Cycle"`. All buttons in the group share the same `GroupName`. Individual radio buttons must not each be reachable via Tab.
- **New primary pane controls are in the F6 ring.** Any list, tree, or panel that is a major navigation destination must be added to `CycleFocusAsync` and `GetFocusedPaneIndex` in `MainWindow.xaml.cs`. A control that can receive focus but is not in F6 is stranded.
- **Data-bound `Selector` items must expose their display text via `ToString()`.** A screen reader reads a `ComboBox`/`ListBox`/`ListView` item's accessible name from **`item.ToString()`**, *not* from `DisplayMemberPath` — `DisplayMemberPath` only drives the on-screen visual. So any type used as `ItemsSource` (record **or** class) must override `ToString()` to return its display text. Without it the item is announced as its fully-qualified type name (`QuickMail.Models.SavedView`) or, for a record, as `ThemeOption { Id = ..., Name = ... }` — punctuation and all. This looks perfect on screen, so it **passes sighted review and visual QA every time**; only inspecting the UIA tree / listening with a screen reader reveals it. This exact bug shipped in the theme ComboBox. `SelectorItemAccessibilityTests` reads the real item automation-peer names and asserts each bound type's `ToString()` — **add every new Selector-bound item type there.** When reviewing accessibility, do not eyeball the rendered text; query the automation peer (`UIElementAutomationPeer.CreatePeerForElement(control).GetChildren()` → `GetName()`).
- **A row's `AutomationProperties.Name` goes on the row CONTAINER, never inside the `DataTemplate`.** Set it with a `Setter` in the list's `ItemContainerStyle` (`<Setter Property="AutomationProperties.Name" Value="{Binding AccessibleName}"/>`). A screen reader reads the *item* automation peer, whose name comes from the container and, failing that, from the item's `ToString()` — a `Grid`, `StackPanel`, or `TextBlock` inside the template never contributes it, however correct the binding on it looks. Put it there and the row is announced as its `ToString()`: `"QuickMail.Models.ContactModel"` if the type has no override, or a *stale-but-plausible* string if it does, which is worse — the address book's Groups list read correctly for months by accident this way while the contacts list beside it read its type name (issue #644). The rendered row is pixel-identical either way, so this survives every sighted review. Two exceptions, both because the named element is itself the focusable one: a `CheckBox` or `Button` that *is* the item's interactive content (`GrabAddressesDialog`, `ForwardAttachmentDialogWindow`), and a secondary control inside a template such as a tab's close button. Guard a new list with a test that asserts the container carries the name — asserting only the spoken text passes when the composed name happens to equal `ToString()`, and then silently stops catching the regression (`AddressBookRowSpeechTests`).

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

### The visual verification harness (#175/#180)

```bat
powershell -File scripts\ui-probe.ps1
```

Seeds a deterministic fixture profile (Tools/QuickMail.Fixtures), launches the real exe
offline once per (surface × theme × scale) entry in `scripts/ui-probe-plan.json`, and
collects labeled PNGs. Review the run folder with the checklist in
`scripts/ui-review-prompt.md`. Notes:

- **Run it after any change to `Views/`, `Styles/`, or `Themes/`** — at minimum the
  affected surfaces in parchment + dark.
- **Your own desktop session must be unlocked** — the one the probe renders into, which is
  not necessarily the one at the machine. On a locked session DWM never composites new
  windows: captures come out white, and focus/clipboard-dependent tests flake. The driver
  exits 4 and the script refuses to start.
  - **Over RDP, `Get-Process LogonUI` on its own proves nothing.** Windows keeps a LogonUI
    at the physical console's login screen for as long as nobody is sitting at the machine,
    in a *different session* from the remote one. An unfiltered check therefore reports
    "locked" at a remote desktop that is unlocked and working — which is exactly what
    `ui-probe.ps1` did until it was scoped to `(Get-Process -Id $PID).SessionId`. Compare
    session ids, or just run `query session` and find the `Active` one.
  - The app-side guard (`UiProbeDriver.IsSessionLocked`) uses `OpenInputDesktop`, which
    answers for the calling session and needs no such care. A run where the script starts
    but individual entries exit 4 means the secure desktop came up mid-run — a UAC prompt
    will do it. Those entries are retryable; build a one-off plan and pass `-ProfileDir` to
    reuse the fixture rather than reseeding.
- Every WPF control type used in Views/ and Controls/ must have an implicit style in
  `Styles/ThemedControls.xaml` or a reviewed exemption — enforced by
  `ThemedControlCoverageTests`. WPF default chrome ignores theming; the unstyled ToolBar
  shipped washed-out for months and passed every sighted spot-check.

## Spec Writing Requirements

When AI generates a spec from a conceptual directive, the spec is not ready for implementation until it includes all three of these sections.

### Keyboard walkthrough

A numbered step-by-step sequence showing exactly what the user does and what they hear or see, for each distinct mode or path. Example:

1. User presses Enter on a message. Screen reader announces: "Opening message."
2. A window appears with focus on the message body. Screen reader announces: "Message body. [Subject]."
3. User presses F6. Focus moves to the toolbar. Screen reader announces: "Toolbar."
4. User presses Escape. Window closes. Focus returns to the originating message in the list.

This forces every interaction to be explicitly designed before any code is written. A gap in the walkthrough means a missing design decision — not something to be resolved during coding.

### Infrastructure changes

Explicitly list every change to shared infrastructure:
- Which panes are added to or removed from the F6 ring
- Which commands are added to `CommandRegistry`, with category and whether a default key is assigned
- Which `AutomationProperties.Name` values are introduced or changed
- Which `AccessibilityHelper.Announce` calls are added, with category (Hint/Status/Result). **Reminder**: announcements in each category are gated by user configuration (`AnnounceHints`, `AnnounceStatus`, `AnnounceResults`) — specs must explicitly choose the category so implementation respects user preferences.
- Whether VM state properties (e.g. `IsMessageOpen`) need updating to reflect the new feature

### Out of scope

Explicitly state what the feature does not do. This surfaces assumptions that need a design decision and prevents scope creep. If something is deferred, say so — do not leave it implicit.
