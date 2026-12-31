# Localization handoff (#1313, Dutch from #1288)

**Start here.** This is the one place to learn the state of QuickMail's localization and how to
continue it, without earlier chat history. It supersedes the "Next" lists in older comments on
#1313. Last updated 2026-12-31.

Keep it current. At each milestone, update "State" and "Next steps" here, in the same PR as the
work, and add a short dated comment on #1313.

## The goal

QuickMail's UI can be shown in another language, and the first one is Dutch.
- **Where the Dutch comes from:** a volunteer translator, Robbert van der Starre (GitHub
  rvdstarre), in issue #1288. Credit them by that name; they asked for it on #1288.
- **Format:** Markdown files in a public gist,
  <https://gist.github.com/rvdstarre/11ed27c82e7c89e295ace538ee27b026>.
- **Not integrated yet:** the gist also holds a Dutch user guide (`user-guide-nl-01` to `-18`)
  and a keyboard shortcuts page (`keyboard-shortcuts-nl.md`).

Background reading: `docs/planning/localization-pm-dev-spec.md`. Where it and this file disagree,
this file and the code win.

## Decisions already made (don't reopen them)

- **Branch:** since 2026-12-31 the translation is in **`main`**, and work on it goes there like
  any other. Before that it was all on the long-lived branch **`l10n/main`**, which the rest of
  this file often names.
  - Work PRs are squash-merged.
  - Syncs from `main` merge as real merge commits (`gh pr merge --merge`).
- **Dutch ships only when it's complete**: every window converted, and no Dutch and English
  mixed. For strings added later, see "Decided before Dutch ships". The July 2026 attempt (#194-#197) was reverted because English kept leaking into
  translated views.
- **Match until translated.** Each control is wholly in one language: its visible text, screen
  reader name, help text, tooltip and heading. If any part lacks Dutch, the whole control stays
  English.
  - Never invent Dutch, and never machine-translate.
  - Every Dutch string comes from the translator.
- **Names are labels only**: no hints or content in AutomationProperties.Name. Never detect a
  screen reader.
- **Nothing localized is stored or sent**, except the reply and forward lines (below). These stay English: config.ini, the cache, the
  rest of what QuickMail adds to outgoing mail, ICS invitations, theme and sound-scheme exports, and file names written to disk. Text is
  worded when shown, from stored data.
- **Logs:** the app's own log lines stay English. Exception messages in logs follow the UI
  language; that trade-off is accepted.
- **Settings:**
  - Tabs have no access keys (#1347).
  - The Language box shows "Nederlands (Dutch)" in English and "English (Engels)" in Dutch
    (#1355). Its access key is Lan_guage (Alt+G).
  - Existing Settings access-key clashes in English were left as they are.
  - The General tab has more labeled controls than letters, so letters repeat across it, in
    every language. Letters must be unique within each group, and none may match Save or
    Cancel. `LocalizedAccessKeyTests` checks the General tab per group (decided 2026-12-21).
  - Group headings on the General tab and five on the Advanced tab have no access key (#1437),
    and a translation adds none; `LocalizedAccessKeyTests` fails a translated string with an
    access key its English lacks.
  - The sync that brought in #1437 (PR #1442, 2026-12-22) made one exception to "When English
    changes under existing Dutch": where the English only moved its underscore, the Dutch and
    its letter were kept and the `Translates:` comment updated (six keys), and the 13 headings
    that lost their English underscore lost the Dutch one too, words unchanged. The Dutch letters
    were chosen for Dutch, not to match the English letter (decided 2026-12-22).
- **Folder tree names in Dutch** keep the translator's longer form, with the noun: "Postvak IN,
  3 ongelezen berichten" (decided 2026-12-21).
- **Special folder names are worded when shown** (decided 2026-12-22), as the Inbox is and as
  Thunderbird and Outlook do. Stored names never change. The rule:
  - Keys `Folder_DraftsName`, `Folder_SentName`, `Folder_TrashName`, `Folder_JunkName` and
    `Folder_ArchiveName`. The Dutch (Concepten, Verzonden items, Prullenbak, Ongewenste e-mail,
    Archief) is the translator's own, from `Settings_AlsoKeepsTheTextOfMessages` and
    `Settings_AddsPOP3SMTPToTheConnection`.
  - Gmail's All Mail, Important and Starred (`SpecialFolderKind.AllMail`, `Important`, `Starred`;
    IMAP \All, \Important, \Flagged) follow the same rule (decided 2026-12-22, PR
    `l10n/gmail-folder-names`): keys `Folder_AllMailName`, `Folder_ImportantName` and
    `Folder_StarredName`. The translator's Dutch arrived in batch 4 (2026-12-26): "Alle e-mail",
    "Belangrijk" and "Met ster". The All Mail folder's Dutch is the same words as QuickMail's own
    All Mail view (`MainVm_AllMail`), which the context line in the missing list pointed out; it is their
    choice and was applied as sent. Tests prove the wording with the pseudo-language (qps-ploc),
    which has a value for every key.
  - Worded only when the UI language has a translation (its value differs from the English).
    English shows the server's name exactly as before: "Sent Items" stays "Sent Items".
  - Only common English names, in any letter case: Drafts; Sent, Sent Items, Sent Mail, Sent
    Messages; Trash, Deleted Items, Deleted Messages, Bin; Junk, Junk E-mail, Junk Email, Spam;
    Archive, Archives, Archived; All Mail; Important; Starred. A folder the server names in
    another language keeps its name. A server's "Flagged" folder (Dovecot's virtual \Flagged)
    keeps its name: Gmail's word for Starred is not QuickMail's word for a flag.
  - Under [Gmail], folders still sort by their stored English names, as Archive already did, so
    in a language whose words fall in another order All Mail, Important and Starred read out of
    alphabetical order. Dutch keeps the order. Accepted for now.
  - Which folders: an IMAP or POP3 folder (no `ParentId`) the backend gives that kind and that is
    the account's own (`IsOwnStandard` not false), such as "Sent Items" or "[Gmail]/Sent Mail".
    POP3's built-in Sent, Drafts and Trash are worded. A folder with no kind keeps its name, and
    so does a second one of a kind beside the account's own ("Deleted Messages" beside the tagged
    "Trash"), so no two folders read the same. A user's nested folder, such as "Clients/Archive",
    keeps its name.
  - No two folders may read the same, so the account's whole list decides too
    (`FolderPaths.DecideSpecialNames`, run in `MergeFolderList`, at startup when the list is
    restored, and after a rename; it sets `MailFolderModel.KeepsStoredName`). A special folder
    keeps its stored name when the account has two of its own of that kind (Dovecot tags both
    "Sent" and "Sent Messages" \Sent), or another folder is already called by the word ("Verzonden
    items" made by Outlook in Dutch). A change in a shown name rebuilds the tree.
  - Microsoft 365 folders keep the mailbox's names, as its Inbox does: they have a `ParentId`
    and an opaque id for a path.
  - IMAP client rules: the rules list and the rule editor's folder buttons word a special folder
    in the rule's path as the tree does ("Postvak IN.Archief"); otherwise the raw path stays, so
    English is unchanged.
  - Paths read as the tree does: "Archive/2024" shows "Archief/2024", "INBOX.Sent" shows
    "Postvak IN.Verzonden items". `FolderPaths.Build` takes each part from the nearest folder
    above it in the list; a part not in the list keeps its name.
  - Only a folder model can tell the account's own special folder from another of the same
    name, so a site that knows a folder only by its path and stored name looks it up in the
    account's folder list (matched as the startup folder resolves: exactly, then ignoring case,
    then ignoring edge spaces) and shows that folder's `ShownName`:
    `FolderPaths.Shown(fullName, storedName, accountFolders)`,
    `StartupFolderMigration.ShownLabel(…, accountFolders)` and `FolderPaths.Describe`. The list
    comes from `MainViewModel.FoldersOf`, which the View Manager (`ViewManagerViewModel.FoldersOf`,
    its folder summary and the folder-conflict question) and Settings
    (`SettingsViewModel.FoldersOf`, the startup folder) are given when they open.
  - Without the list (before it has loaded, or a folder that is gone from it) only the Inbox is
    worded; other names stay as stored rather than risk wording the wrong folder. A message's
    location in an aggregate view is stamped again when the list arrives
    (`RestampDisplayedFolderLabels`), so it ends up as the tree reads. The startup folder's name
    in "not found" and "account gone" notices is always this case: the folder isn't in the list.
  - Where: `MailFolderModel.ShownName` (by kind), `FolderPaths.Shown`, `Build`, `Describe` and
    `StartupFolderMigration.ShownLabel`. The folder pickers give `Build` the account's folders for
    IMAP too. Tests: `SpecialFolderNamesTests`.
- **Key names in shortcut text** (translator's answer, 2026-12-26): Escape, Enter, Delete and the
  rest stay as they are; only Space is translated, "Spatie" (key `Gesture_SpaceKey`).
  - Display only. `GestureHelper.FormatForDisplay` and `GestureHelper.ToDisplay` word the key
    name for menus' InputGestureText and AcceleratorKey, tooltips, the command palette
    (`CommandDefinition.GestureText` and `DefaultGestureText`), the Keyboard Shortcuts tab in
    Settings (the list, its screen reader names, the restore question and announcements), the
    key capture window, and the View Manager (`ViewManagerViewModel.EditHotkeyDisplay`).
  - What is stored and parsed stays English: `GestureHelper.Format` and `TryParse`, config.ini's
    hotkeys, saved views' hotkeys (`EditHotkey`) and log lines. The shortcut editors carry the
    captured `Key` and `ModifierKeys`, never the shown text, so nothing shown is parsed back, and
    the parser accepts only the English "Space". Tests: `LocalizedGestureTextTests`.
  - Another key translated later only needs a resource and a case in
    `GestureHelper.DisplayKeyName`.
- **Previews.** Before Dutch ships, people try it through public portable previews:
  - Each one is a GitHub pre-release tagged `nl-preview-N`, never `v*`, so the release and
    winget workflows don't run.
  - Not marked latest, and contains only the signed portable exes. There's no installer,
    because its `-test` version would update itself to English.
  - **nl-preview-1 is published** (2026-12-28): https://github.com/kellylford/QuickMail/releases/tag/nl-preview-1,
    on commit 5990136e, with the bld08 exes. Announced to the projects list and on Mastodon.
  - **Stop and evaluate** (decided 2026-12-27; **superseded 2026-12-31**, see "Decided before
    Dutch ships": Dutch ships in 0.8.87). After nl-preview-1, no Dutch work is released:
    no nl-preview-2 and no merge into main, until the maintainer decides whether Dutch rolls into
    0.8.86 or needs another preview. Only 0.8.86 work on main continues meanwhile. Publishing any
    preview waits for the maintainer's "go".
- **Credit.** Contributors are credited all together or not at all. The About window's list of
  every contributor, the translator included, went to main for 0.8.86 (#1543, PR #1544). The
  preview credits the translator in its release notes only. PR #1542 (translator-only credit on
  l10n/main) was closed for this reason.
- **Ship over polish** (decided 2026-12-27). A Dutch build or preview is held only for something
  that stops a Dutch user from using the app: a crash, lost data, a dead end, a broken keyboard
  path. A label or name that is wrong or could be better, where the Dutch is acceptable, is
  filed as an issue and fixed at its root later. The open decisions below don't hold a preview.
- **When to build.** Don't decide when the next Dutch test build is worth making. After each
  mapped batch of Dutch, ask the maintainer.
- **The translator.** Respect their time; don't pressure them or ask for much.
  - Two notes were posted on #1288 on 2026-12-20; copies are in `replies/`.
  - They say the list of missing strings is in `docs/localization/nl/missing/`, and that any
    amount, in any order, or none, is fine.
- **Repetitive work** (mapping, list generation) can go to a cheaper model (Sonnet). The session
  in charge reviews the result before merging.

## Decided before Dutch ships (2026-12-31)

1. **Reply and forward lines follow the app's language.** "On … wrote", "Forwarded message" and
   the From, Date, Subject and To lines come from the `QuotedOriginal_*` strings, in
   `UiLanguage.ContentCulture`. This is the one exception to "nothing localized is sent".
   - The date in them keeps the Windows regional format.
   - Re: and Fwd: stay as they are in every language: other mail programs recognize them.
   - A translation built in but not offered is never sent: those lines are English then.
   - Spell check finds the lines in every offered language (`QuotedOriginalText`), so a draft
     started in one language still works in another.
2. **Date and time fields accept words in both languages.** English always works. The app's
   language adds the words in the `DateWords_*` strings, and .NET's names for the days. The unit
   letters in offsets such as "+1y" stay English.
3. **Text without a translation shows in English** until it has one. Releases don't wait. CI
   lists what is missing: the `translations` job in `quickmail.yml` runs
   `scripts/l10n-missing-summary.py`, on the run's summary page.
4. **Message-box buttons follow the Windows display language, and dates, with the day and month
   names in them, the Windows regional format**, not the app's language. The 0.8.87 release notes
   say so. Text of QuickMail's own, such as the days in the appointment window's "On days", is
   translated like any other.

## State on 2026-12-31

- **Dutch is in main** as the first work of 0.8.87 (#1587, merged 2026-12-31). 0.8.86 shipped in
  English only.
- **The translator was told** on 2026-12-31 (comment 8262011636 on #1288, copy in
  `replies/2026-12-31-1288-in-main.md`). Nothing was asked for.
- **`main` sync:** l10n/main has main as of 0.8.86 (f74d499f), branch `l10n/sync-main-086`.
  - 26 strings are new and have no Dutch yet; the reply lines and date words above add 12. They are in `docs/localization/nl/missing/`, and
    show in English until they do.
  - Five strings main no longer uses are gone, with their Dutch: `Tabs_Opened`,
    `Tabs_OpenCount_One` and `_Other`, `MainWindow_EscapeReturnsToListHint` and
    `MainWindow_StatusBarSpoken`.
  - The Outbox keeps one more reason on disk in English, `CertificateRevocation.StoredReason`.
    It is worded when shown, as `OutboxItem.AwaitingSignInReason` is.

### Before that sync (2026-12-26)


- **Conversion:** every window and the shared code read their text from
  `QuickMail/Resources/Strings.resx` (4,575 keys then). `LocalizationTests.LocalizedXamlPaths` lists
  every `.xaml` file except `App.xaml` and `AccessibleStyles.xaml`. The last pieces were:
  - #1398: About, Report a Bug, the tutorial and the update windows.
  - #1403: shared dialogs, startup and crash text. Adds `UiLanguage.BeforeApply`.
  - #1404: calendar, sounds, built-in theme and scheme names, and mail-service errors.
  - #1407: message properties, saving, row speech, the outbox and toasts. Adds `SubjectText`.
- **Dutch:** `Strings.nl.resx` has Dutch for every key it had then (4,575 of 4,575).
  - #1414 mapped the first gist onto the current keys.
  - The translator then filled in all 2,154 missing strings (#1288, 2026-12-21, #1432). The same
    PR applied their changes to existing Dutch, from `nl-changes-to-existing.md` in that gist and
    their answers to `translator-questions.md` questions 2 to 6, which are now all answered.
- **Set aside:** nothing. `set-aside-keys.txt` is empty and `set-aside-source.md` says so.
- **Translator's third reply** (#1288, 2026-12-22): Dutch for the two unexpected-error strings,
  "startmap" instead of "opstartmap" in 7 status messages, "rij" instead of "regel" for a row in
  two notes and one command of the Message List Fields window, and "Standaard_woord herstellen"
  (singular, like the English).
- **Translator's fourth batch** (#1288, 2026-12-26, two comments; copy in
  `replies/2026-12-26-1288-batch4-reply.md`), PR `l10n/translator-batch4`:
  - Dutch for all 57 missing strings, from the `2512-*.nl.md` files in gist
    <https://gist.github.com/rvdstarre/0936245b97c435d6ec7cd38f068ff958>, mapped with
    `parse_missing.py` and `merge.py`. The parser flagged nothing.
  - Their later corrections override those files: calendar Ma_and (`MainWindow_Month`) and
    Bewer_ken (`MainWindow_Edit`), so Alt+M and Alt+B no longer clash with the Map and Bestand
    menus (#1436); and on the Message menu, Bewerken als nieuw beri_cht
    (`MainWindow_EditAsNewMessage`) and Openen in nieu_w venster (`MainWindow_OpenInNewWindow`),
    freeing N and O for Markeren als geleze_n and Markeren als _ongelezen.
  - 11 wording changes to existing Dutch for questions 4 to 6: "rij" for a row everywhere
    (`MainWindow_CmdViewRowFieldsDesc`, `RowFieldsVm_Silent`,
    `RowFieldsVm_NoteCountWithHasUnread`, `Settings_WhichFieldsMessageListRowsSpeak`,
    `Settings_MoreSpaceAroundEachMessageRow`, `Settings_TighterRowsMoreMessagesVisibleAt`,
    `Properties_Hint`, `Properties_RowsCopied_One` and `_Other`), "Startweergave"
    (`MainVm_StartupViewGone`) and "Kon de geschiedenis van ontvangers niet wissen. {0}"
    (`SettingsVm_ForgetPeopleFailed`). "Regel" stays for the Rules feature and a line of text.
  - "planningweergave" instead of "agendaweergave" in `CalendarVm_OpenHint_One` and `_Other`.
  - Space reads "Spatie" in shortcut text (new key `Gesture_SpaceKey`); see "Key names in
    shortcut text" under "Decisions already made".
  - Their answers to the 2026-12-22 note, all applied: Planning, Dag, Week and Maand are clear
    (Q2); keep Escape, Enter and Delete, translate only Space (Q3); "rij" everywhere for a row
    (Q4); "Startweergave" (Q5); Forget People should match (Q6); "Algemeen" and "Geavanceerd"
    are fine (Q7); folders that keep their server names when two would read the same are right
    (Q8). No question to the translator is open.
  - They tested the Message menu with NVDA in an earlier build (21 items, each with its own
    letter) and the new calendar letters in their own build. The calendar, message windows,
    status messages and Gmail folders, and the newest wording, are not yet tested by them.
- **Calendar view radio group** (#1447, synced 2026-12-22): Agenda, Day, Week and Month are
  radio buttons named by their labels. `MainWindow_AgendaViewName` and the other three hold the
  label words ("Agenda" … in English; the translator's "Planning", "Dag", "Week" and "Maand" in
  Dutch, their labels without the underscore). The Dutch letters are _Planning, _Dag, _Week and
  Ma_and.
- **Acceptance fixes after bld01** (PR `l10n/acceptance-fixes-1221`):
  - The Inbox is worded when shown: new key `Folder_InboxName`, Dutch "Postvak IN", the
    translator's own word. The backends still name it "Inbox" (`FolderPaths.InboxStoredName`),
    and that is what the cache, saved views and config.ini keep; `MailFolderModel.ShownName`,
    `FolderPaths.Shown` and `StartupFolderMigration.ShownLabel` word it for display. A Microsoft
    365 Inbox keeps the name its mailbox gives it, like every other server folder name.
  - Drafts, Sent, Trash, Junk and Archive are worded the same way (PR
    `l10n/special-folder-names`); the rule is under "Decisions already made". Gmail's All Mail,
    Important and Starred followed (PR `l10n/gmail-folder-names`); their Dutch came in batch 4.
  - A message with no subject is titled "(geen onderwerp)" in the message window, the main
    window's title, the subject field, the body's document title and Properties.
  - Save As names a message with no subject "No subject - …" in every language; the key
    `MessageExport_NoSubjectFileName` is gone, since file names written to disk stay English.
  - `MessageSaveFormat_Eml` held a translator's note after the Dutch; it is now "E-mailbericht".
    No other Dutch value had a note appended.
  - The Dutch names of the General and Advanced Settings tabs are the visible word alone
    ("Algemeen", "Geavanceerd"), so the name contains the visible text (WCAG label in name).
    `DutchAcceptanceFixesTests.EveryTabsNameContainsItsVisibleText` checks every tab in both
    languages.
- **Acceptance fixes after build 4** (PR #1538):
  - The maintainer decided a Dutch group's name is its visible label alone, without the
    access-key underscore: `Settings_MessageOpenModeSettingsName` "Berichten openen in",
    `Settings_DiagnosticsSettingsName` "Diagnose (foutopsporing)" and `ServerRule_AdvancedName`
    "Geavanceerde voorwaarden & acties". The last keeps the "&" of its visible label, although the
    English note asks for "and" written out; the "&" versus "and" question is part of #1540.
  - `EveryGroupsNameContainsItsVisibleHeader` checks every GroupBox, Expander and
    HeaderedContentControl in both languages. Eight English names don't contain their header
    ("Sync" / "Synchronization settings" and others, #1540); they are on the test's
    `GroupLabelInNameAllowlist`, which fails when an entry starts passing or matches no group.
  - Other findings of build 4's acceptance run were filed, not fixed: #1531 to #1537, and the
    calendar navigation row on #1453.
- **Last Dutch test build:** `OneDrive\testing\quickmail\0.8.85\bld08\`, made from l10n/main at
  5990136e (version 0.8.85-test.154.1); its exes are nl-preview-1. Acceptance: 38 checks, no
  blocker. Three guide claims were slightly off and weren't fixed: Ctrl+Tab to Vensters already
  lands in the group, JAWS did read the menu letters, and Escape in the palette first clears the
  filter. JAWS doesn't read a palette row's shortcut (#1549); a portable copy shows the
  auto-update check box (#1550). bld06 and bld07 are Dutch test build 4 (5705fee7); bld04 and
  bld05 are English release candidates from main.

## How it works

- **Resources.**
  - XAML uses `{x:Static res:Strings.Key}`, with `xmlns:res="clr-namespace:QuickMail.Resources"`.
  - Code uses `Strings.Key`, `StringsHelper.Format(...)` and `StringsHelper.Count(...)`, with
    `_One`/`_Other` key pairs where `{0}` is the count.
  - `Strings.Designer.cs` is generated: build twice after a resx edit, and commit the Designer.
  - `main` has no `QuickMail/Resources` folder until l10n/main merges into it.
- **Dutch file.** `QuickMail/Resources/Strings.nl.resx`. Every entry has
  `<comment>Translates: <English></comment>`, recording the English the Dutch was made from.
  `EveryTranslatedStringStillTranslatesTheCurrentEnglish` fails when the English has changed
  since.
- **Language choice.** `QuickMail/Helpers/UiLanguage.cs`:
  - `Available` is the offered languages (en, nl).
  - Settings → General → Language follows Windows or picks one. A change takes effect on
    restart.
  - `Apply` runs at startup, and nothing may call it earlier, because it records
    `WindowsUiCulture` (#1310).
  - Text worded before `Apply` goes through `UiLanguage.BeforeApply(() => …)`.
  - `ContentCulture` is the language of what leaves the app.
- **Pseudo-language.** Start the app with `--pseudoLocale` and a test `--profileDir`.
  - Every resource string then reads inside ⟦ ⟧ brackets.
  - Any announcement with words outside the brackets is logged to `l10n-english.log` in the
    profile folder.
  - `scripts/find-english.ps1` walks the UI Automation tree of the running app and lists text
    without brackets, which is hard-coded English.
  - Run it in the vmtest VM, never on the maintainer's PC.
- **Tests that guard all this** are windowless and safe to run locally.
  - **`LocalizationTests`:**
    - `LocalizedXamlPaths` lists the converted XAML; add new windows there.
    - The label/name pairing reads these exact translator-comment phrases: "Use the same words
      as X", "The visible text is X", "Its heading is X", "HelpText for the control labeled X"
      and "Translate it together with X".
    - It also checks that no control mixes bound text and resource text without a named pair,
      and that each Dutch string still translates the current English.
  - **`LocalizedAccessKeyTests`:**
    - Groups come from comments with the exact phrase "The underscore marks the access key,
      which must be unique among these: A, B, C.", from "Used in: Main menu > …" comments, and
      from fixed groups for the Settings tabs and the Add Account window.
    - `EveryAccessKeyTheCommentsDescribeIsInAGroup` fails on a key whose comment mentions an
      access key but puts it in no group, unless it's on the `Ungrouped` list with a reason.
    - A clash between two Dutch strings fails. A clash between a Dutch string and one still in
      English is only written to the test output.
    - `KnownClashes` lists two accepted Dutch clashes: MainWindow_ReplyAll with SaveAs, and
      MainWindow_Forward with Print. The test also fails when a listed clash is gone, so remove
      it from the list when new Dutch fixes it.
  - **Per-window `*TextTests` classes** pin the English word for word and check plurals and the
    pseudo-language.

## Rules for every change on l10n/main

- **Same as the rest of the repo:** CLAUDE.md, `.claude/rules/`, 0 warnings with
  `-warnaserror`, an independent code review before merging, and CI green. Merge with
  `gh pr merge --squash --admin`, and never approve your own PR.
- **Window tests:** never run them on the maintainer's PC. That means the `WpfTests` collection
  and anything that creates a `Window`. Grep a test class for `Collection("WpfTests")`,
  `new …Window(` and `.Show(` before running it locally. CI and the vmtest VM run window tests.
- **The shared checkout:** never switch the main checkout of the repo to another branch. Other
  sessions use it. Work in a worktree, and read other branches with
  `git show origin/<branch>:<path>`.
- **Commit subjects** must not start with `#`; rebase drops them.
- **Known flaky tests:** #1179 (real-mouse tests), #1333, #1343, #1138, #1406 and #1411. Rerun a
  failed job once if only those failed, and add the occurrence to the issue.

## How to do each kind of work

### Bring main into l10n/main

1. Make a worktree from `origin/l10n/main`, then run `git merge origin/main`.
2. Conflicts come from XAML and C# where main changed an English literal that l10n/main has
   already turned into `{x:Static …}` or `Strings.X`.
   - Keep main's behavior.
   - Put main's new English into Strings.resx: change the existing key's value, or add a key
     with a translator comment.
   - Keep the resource reference.
3. Find new user-visible English that main added in files without conflicts: new windows, new
   literals, new announcements. Convert it following
   `docs/localization/window-conversion-brief.md`. In the VM, `scripts/find-english.ps1` finds
   leftovers.
4. Build twice, then run `LocalizationTests` and `LocalizedAccessKeyTests`. Where an English
   value changed, `EveryTranslatedStringStillTranslatesTheCurrentEnglish` fails; handle it as
   described under "When English changes" below.
5. Open a PR into l10n/main, get CI green, and merge with `--merge`.

### Convert a new window or new strings

Follow `docs/localization/window-conversion-brief.md`. It has the rules and every lesson from
the reviews of the converted windows.

### When the translator sends more Dutch

**Watch for it** in three places: comments on #1288, a new gist revision, and pull requests by
rvdstarre.
- The notes to the translator offered three ways back: a gist, a pull request, or a comment.
- On #1288 they also said they might edit `Strings.nl.resx` themselves, so expect a fork PR
  into l10n/main that edits it or the `missing/` files.
- A fork PR's CI approval and merge need the maintainer in chat.
- Check its entries before merging: the `Translates:` comment, placeholders, underscores, and
  the pairing and access-key tests.

**To check the gist for a new revision:**
`gh api gists/11ed27c82e7c89e295ace538ee27b026 --jq '.updated_at, (.history|length)'`. On
2026-12-20 it was updated 2026-12-17T21:54Z, with 2 revisions.

**From the gist:**
1. Clone it into a new, empty folder outside the repo:
   `gh gist clone 11ed27c82e7c89e295ace538ee27b026 <empty dir>`.
2. Run `python -I scripts/l10n/parse_gist.py <gist dir> pairs.json unparsed.txt`, and read
   `unparsed.txt`.
   - It reads `ui-*.md` and needs `keyboard-shortcuts-nl.md` to exist.
   - `tables_extra.py` and the tables in `match_resx.py` are keyed to the `ui-NN` file numbers
     and their `## ` section headings. If the translator renames or adds files, update those
     tables first.
3. Create a report folder, then run
   `python -I scripts/l10n/match_resx.py QuickMail/Resources/Strings.resx pairs.json matched.resx <report dir> <gist dir>`.
   - It matches exactly, and after normalizing.
   - It only makes mechanical fixes: placeholder names, the access-key underscore at the
     translator's letter, and a trailing … or colon.
   - Access letters come only from the gist section of the same window.
   - Read `problems.txt`, `conflicts.txt` and `tail-adjustments.txt` in the report folder.
     `translated-keys.tsv` has a `match` column (exact, exact-names or normalized).
4. Merge:
   `python -I scripts/l10n/merge.py QuickMail/Resources/Strings.resx QuickMail/Resources/Strings.nl.resx matched.resx QuickMail/Resources/Strings.nl.resx added.txt docs/localization/nl/set-aside-keys.txt`.
   - It only adds keys, and existing entries stay byte-identical.
   - If the translator changed the Dutch for a key that already has Dutch, apply that change by
     hand and keep its `Translates:` comment.
5. Build twice, then run `LocalizationTests` and `LocalizedAccessKeyTests`. When a pairing or
   clash test fails because an added key's partner has no Dutch, set the added key aside (see
   below). Repeat until both pass.
6. Review before merging:
   - Check placeholders, underscores, the ellipsis and colon, and edge spaces against the
     English.
   - Read every normalized match.
   - **`parse_gist.py` misreads lines that map a quoted list to a list**, such as
     `"To", "Cc", "Bcc" → "Aan" (A), "Cc" (C), "Bcc" (B)`. It paired the last English item with
     the first Dutch one.
   - Check every such line by hand; this finds them in the gist folder:
     `grep -n -E '"[^"]+",\s*"[^"]+"[^→]*→' ui-*.md`.

**From filled-in `missing/` files:**
- A filled-in line reads `- <English> → <Dutch>   ` followed by the key in backticks.
  - The Dutch is the text between the arrow and the key, trimmed.
  - Lines that start with two spaces and a dash are notes; skip them.
- Parse them with
  `python -I -X utf8 scripts/l10n/parse_missing.py QuickMail/Resources/Strings.resx QuickMail/Resources/Strings.nl.resx matched.resx report.txt <files>.md`,
  then give `matched.resx` to `merge.py` (step 4), which adds the `Translates:` comment.
  - It matches each line by its exact current English, so a line whose English has changed is
    reported, not used.
  - It puts back leading and trailing spaces the English has (separators such as ", ").
  - `report.txt` lists English that differs, unknown or repeated keys, keys that already have
    Dutch, and placeholder, underscore, ellipsis and colon differences. Read all of it. The
    ellipsis check flags English ending "…)" against Dutch ending "…"; those are fine.
- The translator's second batch (2026-12-21) was a separate gist,
  <https://gist.github.com/rvdstarre/0936245b97c435d6ec7cd38f068ff958>, with the `missing/`
  file names plus `.nl.md`. Batch 4 (2026-12-26) went into the same gist with `2512-` in front of
  the names; download only the files for the batch being mapped
  (`gh api gists/<id> --jq '.files["<name>"].content'`, checking `truncated`).
- The underscore is already where the translator wants it, so don't move it.
- Then follow steps 5 and 6 above.

**Afterwards:** regenerate the list with `python -I scripts/l10n-missing-list.py`. It reads
`set-aside-source.md` and checks that the line count equals the keys without Dutch.

### Set aside, and bring back, Dutch for a partly translated control

- **Setting a key aside:** remove its `<data>` from `Strings.nl.resx`. Record it in all three
  places: `set-aside-keys.txt`, `set-aside-source.md` (under its control, with the Dutch held
  back) and `translator-questions.md` section 8.
- **Bringing a control back:** when new Dutch completes a set-aside control:
  1. Remove its keys from `set-aside-keys.txt`, because `merge.py` skips everything listed
     there.
  2. Add back the earlier Dutch from `set-aside-source.md`, or the translator's newer Dutch if
     they gave any.
  3. Remove the control from `set-aside-source.md` and from section 8.

### When English changes under existing Dutch

`EveryTranslatedStringStillTranslatesTheCurrentEnglish` names the key.
1. Delete that key's `<data>` from `Strings.nl.resx`, together with the Dutch of every key paired
   with it; the pairing test names them.
2. Never edit the Dutch yourself.
3. **Never run `add_source_comments.py` to clear the failure.** It only adds comments that are
   missing, and an updated comment would hide stale Dutch.
4. Regenerate `missing/`, and the key goes back on the translator's list.

### Make a Dutch test build

Follow the maintainer's test-build standard, `TEST-BUILDS.md` in their projects repo. Read it
first.

1. **Where it goes.** The version is `<Version>` in `QuickMail/QuickMail.csproj` on l10n/main
   (0.8.85 on 2026-12-26; main is 0.8.86, so a build made after the next sync goes under
   `0.8.86\`). Builds from main share that version's folder, so list the folder first, take
   the next free `bldNN`, and fail rather than reuse a folder that exists.
2. **Scan for English first.** Sync main if it has moved. In the vmtest VM (load the vmtest
   skill), run the app with `--pseudoLocale` and a test profile, open each window, and run
   `scripts/find-english.ps1`. Fix any English left in code first.
3. **Start the build:** `gh workflow run build-installer.yml --ref l10n/main -f architecture=both`.
4. **Approve signing.** The run waits for the `azure-signing` environment.
   - Get its id with `gh api repos/kellylford/QuickMail/environments/azure-signing --jq .id`.
   - Then approve:
     `gh api repos/kellylford/QuickMail/actions/runs/<run id>/pending_deployments -X POST -F "environment_ids[]=<id>" -f state=approved -f comment="Dutch test build"`.
   - `.claude/rules/secrets-and-releasing.md` allows this only for a build-installer run you
     started for the maintainer's test build. Never approve anyone else's run.
5. **Take the exes.** Download the artifacts (`QuickMail-<version>-<arch>-installer`) and take
   the signed portable `QuickMail.exe` for each architecture.
   - Name them for the build, for example `QuickMail-nl-0.8.85-bld02-x64.exe`. The name
     `nl-preview-N` is only for a published preview.
   - Check that the Authenticode signature is Valid (`Get-AuthenticodeSignature`).
   - Check that the Dutch resources are bundled:
     `grep -c -a "nl/QuickMail.resources.dll" <exe>` prints a non-zero count.
6. **Write the documents.** Write START-HERE.md, a testing guide, STATUS.md and
   `Release notes <version>.md` fresh, as TEST-BUILDS.md describes.
   - START-HERE says there's no installer, and why.
   - The guide says Settings saves with Enter.
   - Mark steps that didn't run as "not run".
7. **Hand it over.** Tell the maintainer the build is ready, with its path. Run the
   `acceptance-tester` agent on the folder in a VM, with JAWS and NVDA for speech steps.

### Publish a preview (only on "go")

1. Write the notes, starting from nl-preview-1's (`docs/localization/nl/nl-preview-1-notes.md`,
   as published).
2. Have the notes approved.
3. Create the pre-release `nl-preview-N` on the l10n/main commit that was built, attach the two
   portable exes renamed `QuickMail-nl-preview-N-<arch>.exe`, and mark it a pre-release, not
   latest.
4. Once the maintainer approves its text, post a short thank-you note on #1288 linking the
   preview. Ask the translator for nothing in it; their feedback is welcome, not requested.

## Next steps, in order

1. Done: l10n/main is merged into main (#1587).
2. When the translator sends more Dutch, map it (above), regenerate the missing list, and ask
   the maintainer whether to make a test build.
3. No question to the translator is open. The note of 2026-12-22 (comment 7962252971, copy in
   `replies/2026-12-22-1288-batch4-note.md`) and the follow-up of 2026-12-24 (comment
   8040040922, `replies/2026-12-24-1288-sync-note.md`) were answered on 2026-12-26 (copy in
   `replies/2026-12-26-1288-batch4-reply.md`), and every answer is applied. Strings that main
   adds in later syncs go on the missing list as before; tell the translator only when there are
   some, and keep it short.
4. Unfinished items from #1313 and #1288:
   - **Dutch user guide:** put it in `docs/nl/USER-GUIDE.md`, after removing the translator's
     "Let op" notes and source links. Read `.claude/rules/user-guide-and-release-notes.md` for
     how the guide is published. The translator agreed to keep it current.
   - **Keyboard shortcuts page:** add the Dutch page from the gist.
   - **Still open from #1313's "Found in #1288" list:**
     - search keywords (`from:`, `is:unread` in `ServerSearchQuery.cs`);
     - calendar letter keys;
     - rules that match English words;
     - shortcuts that are awkward on a Dutch keyboard;
     - message-box buttons in the Windows language (decided: they follow Windows);
     - #1311, the English "no description" marker the code matches on.
   - **#1310:** `ContentCulture` covers part of it: sent HTML follows the language chosen in
     Settings. A separate setting for outgoing mail, and a choice for one message, are still
     to do, so it stays open.
5. Make a test build from main and run acceptance testing on it in both languages before 0.8.87
   is released.

## Leftovers to clean up

- **Old worktree:** `QM-l10n-base`, next to the main checkout, on branch `l10n/vm-check`, which
  is no longer needed. Remove the worktree, then delete the branch.
- **Old VM task:** the vmtest task `acceptance-nl-bld12`, saved on ClaudeTesting-2 on
  THESTADIUM.
  - Run vmtest `status` to see which repo folder and branch own it.
  - End it from that folder, once the next build's acceptance testing replaces it.
  - Don't end a task that belongs to other work.

## Related issues

- **Accessibility and naming** (found during conversion, not yet fixed): #1368, #1369, #1371,
  #1372, #1378, #1383, #1389, #1390, #1391, #1394, #1397, #1400, #1401 and #1402.
- **Bugs found during conversion:** #1379, #1380, #1382, #1385 and #1386.
- **Flaky tests:** #1179, #1406 and #1411.
