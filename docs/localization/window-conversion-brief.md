# Brief: convert one QuickMail window for localization (#1313)

You are converting one window of QuickMail (WPF, .NET 10, C#) so all its user-visible English comes from `QuickMail/Resources/Strings.resx`. This is the same work already done for every window and the shared code on the long-lived branch `l10n/main` (see `docs/localization/HANDOFF.md`); use it for windows or strings added on `main` since. Never touch `main`.

## Setup
- Repo: kellylford/QuickMail. In your worktree, run as plain separate commands: `git fetch origin`, then `git checkout -b l10n/<window-slug> origin/l10n/main`.
- Read first: `CLAUDE.md`, `.claude/rules/xaml-accessibility.md`, `.claude/rules/tests.md`, `.claude/rules/keyboard-shortcuts.md`, `docs/planning/localization-pm-dev-spec.md` (the "As built" notes win over the spec text).
- Study the earlier conversions as the model to copy: PRs #1330, #1331, #1332, #1335, #1337 (`gh pr diff <n>`), and how `QuickMail/Views/SettingsDialog.xaml`, `QuickMail/Resources/Strings.resx`, `QuickMail/Resources/StringsHelper.cs`, `QuickMail.Tests/LocalizationTests.cs`, `QuickMail.Tests/XamlSource.cs`, `QuickMail.Tests/SettingsViewModelTextTests.cs` look now.

## What to convert
Your window's XAML, its code-behind, its ViewModel(s), and any helper or service text that only this window shows. Everything a user can see or hear: content, headers, labels, AutomationProperties.Name and HelpText, tooltips, menu items, command palette titles and categories, message boxes, announcements (`AccessibilityHelper.Announce` text), status text, validation messages, file dialog filter descriptions. Not: log messages, exception messages that never reach the UI, config keys, protocol strings, file patterns.

## Rules (all enforced by review)
- XAML: `xmlns:res="clr-namespace:QuickMail.Resources"` and `{x:Static res:Strings.Key}`. Code: `Strings.Key`, `StringsHelper.Format(Strings.Key, args)`, plurals with `StringsHelper.Count` and `_One`/`_Other` key pairs. Never build sentences by concatenating fragments; a whole sentence is one string with `{0}` placeholders.
- Key prefix: the window or VM name, as earlier PRs do (e.g. `Compose_`, `ComposeVm_`). Reuse shared keys where they exist: `Common_*`, `Commands_Category*` (the palette categories; `LocalizationTests.EveryCommandPaletteCategoryUsesTheSharedKey` enforces them).
- Every resx entry gets a `<comment>` for the translator: where it appears ("Compose window, toolbar: button."), and for an access key the exact phrase "The underscore marks the access key, which must be unique among these: A, B, C." listing the real set it shares (the menu, the dialog). `LocalizedAccessKeyTests` reads that phrase (and "Used in: Main menu > …" comments); a comment that mentions an access key but puts it in no group fails `EveryAccessKeyTheCommentsDescribeIsInAGroup` unless the key is on its Ungrouped list with a reason. A screen reader name gets "Use the same words as <LabelKey>." or "The visible text is <LabelKey>; …" — the label/name pairing test reads these.
- Names are labels only (no hints, no content). Do not change what any control exposes: same names, roles, access keys, HelpText as today, just sourced from resx. If you find an existing accessibility defect, note it in the PR body; don't fix it in this PR.
- No line breaks inside a resx value (they break the pseudo-locale test); split and join in code.
- Keep English byte-identical to today, except where a test proves a sentence had to be restructured; list every English change in the PR body.
- Append your keys at the end of Strings.resx as one block (other windows are converted in parallel; this keeps merges simple). Strings.Designer.cs is generated: build twice after editing the resx; if the Designer is newer than the resx, `touch` the resx first. Commit the regenerated Designer.
- Add your XAML file(s) to `LocalizedXamlPaths` in LocalizationTests.
- Add a `<Window>TextTests.cs` (like SettingsViewModelTextTests) covering the rebuilt sentences and plural choices in English.
- Comments in code say why, not what. No `#pragma` without a real reason.

## Lessons from earlier reviews (check each)
- Any count inside a string gets an `_One`/`_Other` pair, even if English doesn't vary ("{0} ({1} missing)" needed one).
- A key handler that hard-codes a letter (`Key.U`) whose label letter is now translatable must read the letter from the same resource.
- No logic may compare against display text (a label, a mode name); use a value.
- Text written into HTML is HTML-encoded once; tests that look for it in HTML compare against the encoded form.
- Underscores in user data put into a menu header or label are doubled.
- Access-key comments name every letter the window already takes, including window commands dispatched in PreviewKeyDown (e.g. Alt+S Send).
- Nothing localized is persisted and later compared; text that goes into outgoing mail stays English, except the lines above the original in a reply or forward (`QuotedOriginalText`), which follow the app's language.
- Access-key comments must use the exact phrase "The underscore marks the access key, which must be unique among these: A, B, C." Other wording puts the key in no group, so the clash test can't check it; `EveryAccessKeyTheCommentsDescribeIsInAGroup` then fails unless the key is listed as Ungrouped with a reason.
- Before adding a key, search Strings.resx for the same English. If the main window (or another converted window) already has it for the same thing, reuse that key and add "Also used by …" to its comment; don't add a duplicate.
- Never store worded text that is built before `UiLanguage.Apply` runs at startup, or saved and read later: store data (a kind and its counts and names) and word it when shown.
- Reused keys from another window: update their comments to say this window uses them too.
- Add a source scan for literal `title: "`, `description: "` and `Announce(this, "` in your code-behind, with a minimum-count check.
- Before your final push: `git fetch origin` and merge `origin/l10n/main`; at the end of Strings.resx keep both blocks, then rebuild twice to regenerate the Designer.
- Scratch files go outside the repo, in a temp folder of your own (`%TEMP%\<slug>\`).

## Testing
- Before adding any test class to a local `--filter`, grep its file for `Collection("WpfTests")`, `new Window`, `.Show(` and `Window(` — every time, not after the run. Earlier agents ran SettingsTransferFollowupTests and ReturnToOpenerTests on this PC by mistake; both open windows.
- Build the app with `dotnet build QuickMail/QuickMail.csproj -c Release -warnaserror`: 0 warnings. The test project: 0 errors (its existing analyzer warnings are not yours; add none).
- Run only windowless tests on this PC: `--filter "FullyQualifiedName~LocalizationTests|FullyQualifiedName~LocalizedAccessKeyTests|FullyQualifiedName~<YourTextTests>"` plus any existing non-WPF tests for your VM. **Never run tests in the `WpfTests` collection or anything that creates a Window on this PC** — the user works here with a screen reader. Check a test class for `[Collection("WpfTests")]` or `new Window`/`Show()` before including it. CI runs them.
- Push the branch, open a **draft** PR into `l10n/main` (not main) titled "Localization: <Window> strings from resources (#1313)", and get CI green on every job. Known flaky tests: #1179 (real-mouse tests), #1333, #1343 — rerun failed jobs once if those are the only failures; anything else is yours to fix.
- Commit messages end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`; subjects must not start with `#`. PR body ends with `🤖 Generated with [Claude Code](https://claude.com/claude-code)`. Don't name the repo owner in public text.
- Do not merge, do not mark ready, do not approve.

## Report back
PR number, CI run and result, key count added, every English change, anything you left in English and why, and any accessibility defects you noticed.
