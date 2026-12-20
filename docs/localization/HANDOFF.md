# Localization handoff (#1313, Dutch from #1288)

Read this before picking up localization work. It is written so a new session can carry on
without earlier chat history. Last updated 2026-12-20. Keep it current: update the "State" and
"Next steps" sections, and add a dated progress comment on #1313, at each milestone.

## The goal

QuickMail's UI can be shown in another language, and the first one is Dutch. The Dutch comes
from a volunteer translator (GitHub user rvdstarre) in issue #1288, as Markdown files in a public
gist: <https://gist.github.com/rvdstarre/11ed27c82e7c89e295ace538ee27b026>. The gist also holds a
Dutch user guide (`user-guide-nl-01` to `-18`) and keyboard shortcuts page
(`keyboard-shortcuts-nl.md`), which aren't integrated yet.

## Decisions already made (don't reopen them)

- All localization work happens on the long-lived branch **`l10n/main`**, never on `main`.
  Feature PRs go into `l10n/main`. Syncs from `main` merge as real merge commits (`--merge`), not
  squashes. Everything else squashes.
- **Dutch ships only when it's complete**: every window converted, no Dutch and English mixed.
  The July 2026 attempt (#194-#197) was reverted because English kept leaking into translated
  views.
- **Match until translated.** Each control (its visible text, screen reader name, help text,
  tooltip, heading) is wholly in one language. If any part lacks Dutch, the whole control stays
  English. Never invent Dutch, and never machine-translate. Every Dutch string comes from the
  translator.
- **Names are labels only**: no hints or content in AutomationProperties.Name. Never detect a
  screen reader.
- **Nothing localized is stored or sent.** config.ini, the cache, outgoing mail, ICS invitations,
  theme and sound-scheme exports, and file names written to disk stay English. Text is worded
  when shown, from stored data.
- **Log text:** the app's own log lines stay English. Exception messages in logs follow the UI
  language; that trade-off is accepted.
- **Settings:** tabs have no access keys (#1347). The Language box shows "Nederlands (Dutch)" in
  English and "English (Engels)" in Dutch (#1355). Its access key is Lan_guage (Alt+G).
  Existing Settings access-key clashes in English were left as they are.
- **Previews:** before Dutch ships, people try it through public portable previews. These are
  GitHub pre-releases tagged `nl-preview-N` (never `v*`, so the release and winget workflows
  don't run). They aren't marked latest, and contain only the signed portable exes. There's no
  installer, because its `-test` version would auto-update to English. **nl-preview-1 waits until
  much more of the app is in Dutch**, and publishing any preview waits for the maintainer's
  "go". Draft notes are in `docs/localization/nl/nl-preview-1-notes-draft.md`.
- **Translator:** respect their time. Don't pressure them or ask for much. Two notes were posted
  on #1288 on 2026-12-20 (copies in `replies/`). They say the list of missing strings is in
  `docs/localization/nl/missing/`, and that any amount, in any order, or none, is fine.
- **Repetitive work** (mapping, list generation) can go to a cheaper model (Sonnet). The session
  in charge reviews the result before merging.

## Decisions still needed before Dutch ships

Bring each to the maintainer as its own question, with a recommendation:

1. Do reply and forward headers in outgoing mail ("On … wrote", the forward header block, Re:/Fwd:)
   follow the UI language or stay English? Today they stay English.
2. `DateTimeFieldParser` accepts only English words ("tomorrow", "next week") in date fields.
   Translate the words, accept both languages, or leave it?
3. Once Dutch ships, how are strings added in later releases handled: hold a release until
   they're translated, or show them in English until they are?

## State on 2026-12-20

- **Conversion:** all 48 windows and the shared code read their text from
  `QuickMail/Resources/Strings.resx` (4,519 keys). The last pieces were #1398 (About, Report a
  Bug, tutorial, update windows), #1403 (shared dialogs, startup and crash text, adds
  `UiLanguage.BeforeApply`), #1404 (calendar, sounds, built-in theme and scheme names,
  mail-service errors) and #1407 (message properties, saving, row speech, outbox, toasts, adds
  `SubjectText`).
- **Dutch:** `Strings.nl.resx` has 2,365 keys (#1414 mapped the gist onto the current keys).
  Another 120 Dutch strings are set aside until the rest of their control is translated:
  `docs/localization/nl/set-aside-keys.txt`, with details in `nl/translator-questions.md`
  section 8.
- **Still needing Dutch:** 2,154 strings, listed one file per window in
  `docs/localization/nl/missing/` (#1415).
- **Last test build:** build 12, `OneDrive\testing\quickmail\0.8.83\bld12\`, made from l10n/main
  at 442429da, when only 3 windows were converted. Its testing guide wrongly said Alt+S saves
  Settings; Alt+S clashes on the General tab, and Enter saves. Acceptance results are in
  `bld12\acceptance\results.html`.
- **`main` sync:** l10n/main last took main at #1405 (main's #1363 and #1374). Main has moved
  since (0.8.84 work). Sync it before the next build.

## How it works

- **Resources.** XAML uses `{x:Static res:Strings.Key}` (with
  `xmlns:res="clr-namespace:QuickMail.Resources"`). Code uses `Strings.Key`,
  `StringsHelper.Format(...)` and `StringsHelper.Count(...)` with `_One`/`_Other` key pairs
  (`{0}` is the count). `Strings.Designer.cs` is generated: build twice after a resx edit, and
  commit the Designer.
- **Dutch file.** `QuickMail/Resources/Strings.nl.resx`. Every entry has
  `<comment>Translates: <English></comment>`. `LocalizationTests` checks that each one still
  translates the current English. When the English changes, the Dutch must be dropped or
  updated.
- **Language choice.** `QuickMail/Helpers/UiLanguage.cs`:
  - `Available` is the offered languages (en, nl).
  - Settings → General → Language follows Windows or picks one. A language change takes effect
    on restart.
  - `Apply` runs at startup, and nothing may call it earlier, because it records
    `WindowsUiCulture` (#1310).
  - Text worded before `Apply` goes through `UiLanguage.BeforeApply(() => …)`.
  - `ContentCulture` is the language of what leaves the app.
- **Pseudo-language.** Start the app with `--pseudoLocale` and a test `--profileDir`. Every
  resource string then reads inside ⟦ ⟧ brackets, and any announcement with words outside the
  brackets is logged to `l10n-english.log` in the profile folder. `scripts/find-english.ps1` walks
  the UI Automation tree of the running app and lists text without brackets, which is hard-coded
  English. Run it in the vmtest VM, never on the maintainer's PC.
- **Tests that guard all this** (windowless; safe to run locally):
  - `LocalizationTests`:
    - `LocalizedXamlPaths` lists every converted XAML file. Add new windows there.
    - Label/name pairing. It reads translator comments: "Use the same words as X", "The visible
      text is X", "Its heading is X", "HelpText for the control labeled X", "Translate it
      together with X". Use those exact phrases, or the pairing is missed.
    - It also checks that no control mixes bound text and resource text without a named pair,
      and that the run-report verbs match.
  - `LocalizedAccessKeyTests`: Dutch access keys must be unique within a group. A group comes
    from the exact phrase "The underscore marks the access key, which must be unique among these:
    A, B, C." Other wording silently puts the key in no group.
  - Per-window `*TextTests` classes pin the English word for word and check plurals and the
    pseudo-language.

## Rules for every change on l10n/main

- Same as the rest of the repo: CLAUDE.md, `.claude/rules/`, 0 warnings with
  `-warnaserror`, an independent code review before merging, and CI green. Merge with
  `gh pr merge --squash --admin` (never approve your own PR).
- Never run window tests (the `WpfTests` collection, anything that creates a `Window`) on the
  maintainer's PC. Grep a test class for `Collection("WpfTests")`, `new …Window(`, `.Show(` before
  running it locally. CI and the vmtest VM run window tests.
- Never switch the shared main checkout of the repo to another branch. Other
  sessions use it. Work in a worktree, and read other branches with `git show origin/<b>:<path>`.
- Commit subjects must not start with `#` (rebase drops them).
- Known flaky tests: #1179 (real-mouse tests), #1333, #1343, #1138, #1406 and #1411. Rerun a
  failed job once if only those failed, and add the occurrence to the issue.

## How to do each kind of work

### Bring main into l10n/main

1. Make a worktree from `origin/l10n/main`.
2. `git merge origin/main`. When Strings.resx conflicts, keep both blocks, then build twice.
3. List the user-visible English that main added: new literals in XAML or code. Convert them in
   the same PR, or in a follow-up PR into l10n/main, following
   `docs/localization/window-conversion-brief.md`.
4. Build with 0 warnings, run the windowless localization tests, open a PR into l10n/main, get
   CI green, and merge with `--merge`.

### Convert a new window or new strings

Follow `docs/localization/window-conversion-brief.md`. It lists the rules and every lesson from
the reviews of the 48 windows.

### Map a new batch of Dutch from the translator

The translator may send a new gist, a filled-in copy of the `missing/` files, or a comment.
Every Dutch string must come from them.

- **Gist format** ("English → Dutch", grouped by window). Use the tools in `scripts/l10n/`:
  1. `python -I scripts/l10n/parse_gist.py <gist dir> pairs.json unparsed.txt`. Check
     `unparsed.txt`.
  2. `python -I scripts/l10n/match_resx.py QuickMail/Resources/Strings.resx pairs.json matched.resx <report dir> <gist dir>`.
     It matches exactly and after normalizing, and makes only mechanical fixes: placeholder
     names, the access-key underscore at the translator's letter, and a trailing …/:.
     `tables_extra.py` links key prefixes to the gist file and section of the same window, so
     access letters come only from that window.
  3. `python -I scripts/l10n/merge.py QuickMail/Resources/Strings.resx QuickMail/Resources/Strings.nl.resx matched.resx QuickMail/Resources/Strings.nl.resx added.txt docs/localization/nl/set-aside-keys.txt`.
     It only adds; existing entries stay byte-identical.
  4. Build twice. Run `LocalizationTests` and `LocalizedAccessKeyTests`. When a pairing or clash
     test fails because an added key's partner has no Dutch, remove the added key and record it
     in the set-aside list and in `nl/translator-questions.md` section 8. Repeat until both pass.
  5. Review before merging:
     - Check placeholders, underscores, ellipsis and colon, and edge spaces against the English.
     - Read every normalized match.
     - **`parse_gist.py` misreads lines that map a quoted list to a list**, such as
       `"To", "Cc", "Bcc" → "Aan" (A), "Cc" (C), "Bcc" (B)`. It paired the last English item
       with the first Dutch one. Check any such line by hand: `grep -n -E '"[^"]+",\s*"[^"]+"[^→]*→'`
       on the gist files.
- **Filled-in `missing/` files.** Each line is `English → Dutch` followed by the key in
  backticks. No parser exists yet. Write a small one that reads the key and the Dutch, then apply
  the same merge, tests and review. Keep the existing `Translates:` comment format
  (`scripts/l10n/add_source_comments.py` writes it).
- Afterwards, regenerate the list:
  `python -I scripts/l10n-missing-list.py` (see its header; it reads
  `docs/localization/nl/set-aside-source.md`). Check that the line count equals the keys
  without Dutch.

### Make a Dutch test build

Follow the maintainer's test-build standard (`TEST-BUILDS.md` in the projects repo). The next folder is
`OneDrive\testing\quickmail\<current version>\bldNN\`, using the next free number; never reuse
one.

1. Sync main first if it has moved. In the vmtest VM (load the vmtest skill), run the app with
   `--pseudoLocale` and a test profile, open each window, and run `scripts/find-english.ps1`.
   Fix any English left in code before building.
2. `gh workflow run build-installer.yml --ref l10n/main -f architecture=both`.
3. The run waits for the `azure-signing` environment. Approve it:
   `gh api repos/kellylford/QuickMail/actions/runs/<run id>/pending_deployments -X POST -F "environment_ids[]=<id>" -f state=approved -f comment="Dutch test build"`.
   Get the id from `gh api …/pending_deployments`.
4. Download the artifacts (`QuickMail-<version>-<arch>-installer`) and take the signed portable
   `QuickMail.exe` for each architecture. Rename them `QuickMail-nl-preview-N-<arch>.exe`.
   Check that the Authenticode signature is Valid and that `nl/QuickMail.resources.dll` is
   inside.
5. Write START-HERE.md, a testing guide and STATUS.md fresh. Mark steps that didn't run as
   "not run". The guide must say Settings saves with Enter.
6. Tell the maintainer the build is ready, with its path, and run the `acceptance-tester` agent
   on the folder in a VM, with JAWS and NVDA for speech steps.

### Publish a preview (only on "go")

Create the pre-release `nl-preview-N` on the l10n/main commit that was built, attach the two
portable exes, mark it a pre-release (not latest), and use the reviewed notes. Then post the
translator questions (`docs/localization/nl/translator-questions.md`) on #1288.

## Next steps, in order

1. When the translator sends more Dutch, map it (above), then regenerate the missing list.
2. Sync main into l10n/main.
3. Build 13: the pseudo-locale scan, then the build, then acceptance testing. The maintainer
   chose to wait until more of the app is in Dutch.
4. Ask the three open decisions above.
5. Integrate the Dutch user guide and keyboard shortcuts page from the gist (check
   `.claude/rules/user-guide-and-release-notes.md` for how the guide is published).
6. nl-preview-1, on "go".
7. When Dutch is complete and approved, merge l10n/main into main for a normal release.

## Leftovers to clean up

- Worktree `QM-l10n-base` (next to the main checkout) on branch `l10n/vm-check`, which is no longer
  needed. Remove the worktree, then delete the branch.
- The vmtest task `acceptance-nl-bld12` (saved on ClaudeTesting-2 on THESTADIUM). End it with
  vmtest from the repo folder that owns it, once build 13's acceptance testing replaces it.

## Related issues

- **Accessibility and naming** (found during conversion, not yet fixed): #1368, #1369, #1371,
  #1372, #1378, #1383, #1389, #1390, #1391, #1394, #1397, #1400, #1401 and #1402.
- **Bugs found during conversion:** #1379, #1380, #1382, #1385 and #1386.
- **Flaky tests:** #1179, #1406 and #1411.
