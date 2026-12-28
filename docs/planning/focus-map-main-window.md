# Focus map, part 1: main window and message windows

First step of #1555. This is a map of what the code does today. It proposes no changes.
Part 2, on dialogs, is `focus-map-dialogs.md`.

**What was read.** This branch: 0.8.85 plus the held 0.8.86 fixes. Line numbers are for this branch. Where 0.8.85 was checked and differs, the text says so.

**How it was read.** From source only. No app was started and no test was run. Speech in quotes is text the code sends. It isn't proof that a screen reader speaks it.

**Labels.**

- *Inferred*: worked out from the code, not stated by it.
- *Walk*: needs a check in a VM.

**Short names for files.** `MW` is `Views/MainWindow.xaml.cs`, `MWX` is `Views/MainWindow.xaml`, `MsgW` is `Views/MessageWindow.xaml.cs`, `VM` is `ViewModels/MainViewModel.cs`. All are under `QuickMail/`.

## 1. Places

### Facts that apply everywhere

- **F6 order in the main window** (MW:6203): toolbar, account list, folder tree, search box if a search is open, message list or calendar, tab strip if showing, message body if a message is open and its browser is ready, status bar. Shift+F6 is the reverse.
- **The message list leaves the F6 ring** when a message tab fills the pane in Tab mode (VM:1789).
- **F6 from a place it doesn't know** counts as being on the toolbar (MW:6171). Header fields, the attachment list and the Clear search button are such places. From them F6 goes to the account list and Shift+F6 goes to the status bar.
- **Ctrl+1 to Ctrl+9 change meaning** when the tab strip is showing. They pick tabs instead of panes (MW:2785-2830). The strip always shows in Tab mode. In other modes it shows while a message tab is open. Ctrl+Alt+1, 2 and 3 always go to panes.
- **Most moves say nothing of their own.** The screen reader reads the control that gets focus. The tables list only what QuickMail adds.
- **Announcements are raised on the window.** Ones raised while focus is in the message page may be dropped (#329, #1416). *Walk.*
- **Tab order**: account list, folder tree, message list or calendar, then the stops with no TabIndex in document order: tab strip, header fields, attachments, body, search controls, status bar. *Inferred from the TabIndex values; walk.*

### Main window: places that are the same in all three modes

| Place | Ways in | Where focus lands | What QuickMail says | Ways out | Where you land |
|---|---|---|---|---|---|
| Menu bar | Alt, F10, Alt+letter. Not in the Tab order (MWX:495) | The menu | Nothing | Escape, or running a command | Back where you were. From a message, `ReturnToBodyAfterMenu` (MW:2508) |
| Toolbar | F6, Ctrl+0 | First button, New Message. Not the button last used (MW:6179) | Nothing | Tab, F6, Escape | Tab: next pane. Escape: closes an open message, see finding 13 |
| Account list | F6, Tab, Ctrl+1 (no strip), Ctrl+Alt+1 | Selected account | Nothing | Tab, F6 | Folder tree |
| Folder tree | F6, Tab, Ctrl+2 (no strip), Ctrl+Y, Ctrl+Alt+2, Shift+Tab from the list, Escape from the calendar | From another pane: the open folder. From a menu or another window: the item you were on (MW:3292, #1278) | "Folders are still loading." from the commands (MW:3009). From F6, nothing | Tab, F6, Enter on a folder | Message list |
| Search box | Ctrl+Shift+S. F6 or Tab once open | The edit box | "Search box. Type to filter messages." (MW:1201) | Escape, Down, F6 | Message list. Escape also clears the search |
| Calendar pane | Ctrl+Shift+C, F6, Tab, Enter on Calendar in the tree | The list or month grid | The calendar's own text. Search adds "Search appointments. Type to filter." (MW:3927) | Escape, F6 | Folder tree. If a search is active, the first Escape only clears it |
| Status bar | F6, Ctrl+9 (no strip), Tab | First region | "Status bar: …" (MW:5805), as well as what the screen reader reads | F6, Tab | Toolbar. Left and Right move between regions, but skip the update button (MW:5874) |

### Main window: places that differ by mode

| Place | Reading pane mode | Tab mode | Window mode |
|---|---|---|---|
| **Message list, ways in** | F6, Tab, Ctrl+3, Ctrl+Alt+3, Escape or Ctrl+W from a message | Ctrl+1 (the list is tab 1), Ctrl+Alt+3, Escape from a message. F6 only when no message tab is showing | F6, Tab, Ctrl+3, Ctrl+Alt+3, closing a message window |
| Message list, where it lands | Selected row | Selected row | Selected row |
| Message list, what is said | Nothing added | Nothing added | Nothing added |
| Message list, ways out | Enter opens in the pane below. Ctrl+Enter opens a window | Enter opens a tab. Ctrl+Enter opens a window | Enter opens a window |
| **Grouped trees** | As the list. Lands on the kept item, by message, then group, then position (`GroupedPlace`) | Same | Same |
| **Tab strip, ways in** | Only while a message tab is open: F6, Tab, Focus Tab Strip | Always there: F6, Tab, Focus Tab Strip | As Reading pane mode |
| Tab strip, what is said | "Ctrl+Tab for next tab, Ctrl+Shift+Tab for previous, Ctrl+W to close." (MW:8394). It leaves out Enter and the arrow keys | Same | Same |
| Tab strip, inside | Left and Right move between tabs and close buttons without showing them (#1523). Enter shows the tab | Same | Same |
| **Header fields** (Subject, From, To, Cc, Date) | Tab from the list. Shift+Tab from the body lands on the last one. Not an F6 stop, no key of its own | Same, and the list is hidden | Not shown |
| **Attachment list** | Alt+A, or Tab after the Date field. "No attachments." if empty (MW:5430) | Same | Not shown |
| **Message body, ways in** | Enter on a message, F6, Tab from the header fields | Enter, F6, Tab, Ctrl+Tab, Ctrl+number | None in the main window |
| Body, where it lands | On open: start of the text. F6 back: the element the page kept, else the start | Same. Changing tabs renders again, so the place is lost | Not applicable |
| Body, what is said | "Message body. {subject}", then "Press Escape to return to message list." on open and on every F6 (MW:5196) | Same, plus "Opened tab: …" (VM:1869) or "Tab {i} of {n}" (VM:2047) | Not applicable |
| Body, ways out | Escape, Ctrl+W, F6, Shift+Tab, Alt | Escape keeps the tab. Ctrl+W closes it | Not applicable |
| **Invitation card** | Part of the page, at the top. Reached by reading, or Tab to its Accept, Tentative and Decline links. It isn't a pane. The Mail commands also answer | Same | In the message window |

### Message windows

These are the same whichever mode opened them.

| Place | Ways in | Where focus lands | What QuickMail says | Ways out | Where you land |
|---|---|---|---|---|---|
| Menu bar | Alt, F10, Alt+letter | The menu | Nothing | Escape | The message, if you came from it (MsgW:951) |
| Toolbar | F6, Shift+Tab from Subject | First enabled button | Nothing | Tab, F6 | Subject |
| Header fields | F6 lands on Subject. Tab goes through the rest | Subject | Nothing | F6, Tab | Body by F6, next field by Tab |
| Attachment list | Alt+A, Tab | The list | "No attachments." if empty | Tab | Body |
| Message body | Opening, F6, Tab, Alt+Left, Alt+Right | Start of the text on open | On open: "Message body. {subject}" (MsgW:893). By F6: nothing | F6, Shift+Tab, Escape | Toolbar, last header field, or the window closes |
| Status bar | None. It can't take focus | Not applicable | Not applicable | Not applicable | Not applicable |

F6 here has three stops: toolbar, Subject, body (MsgW:1056).

## 2. Transitions

### Opening and closing

| Action | Reading pane | Tab | Window |
|---|---|---|---|
| Enter on a message | Pane opens, focus to the body once the page is ready | Tab opens, list is hidden, focus to the body | Window opens, focus to the body |
| Opening fails | Status bar text only: "Failed to load message: …" (VM:7015). Focus stays on the list | Same | Logged only (MsgW:611). An empty window and no message |
| Escape in the message | Closes it, focus to its row | Shows the list, tab stays open | Closes the window |
| Ctrl+W | Closes it, focus to its row | Closes the tab. Next tab's message, or the list | Closes the window (Ctrl+F4 too) |
| Escape in another pane, message open | Closes the message, focus to the list, from any pane (MW:2883) | Shows the list | Closes only from the message window |
| Escape in the list, nothing open | Closes contact mail or search results, if showing | Same | Same |

### Working on messages

| Action | What happens to focus |
|---|---|
| Delete, archive or move from the list | Moves to the next surviving row before the rows go (#667, #670) |
| Same, while reading in the main window | The message closes and focus goes to the list. It never opens the next message |
| Delete or archive in a message window | The window closes. Focus to the main window's list (MW:8025). If archiving is refused, the window stays and says so |
| Next or previous message, main window | No command. Alt+Up and Alt+Down go to unread rows, only in the list, and don't open them |
| Next or previous message, message window | Alt+Left and Alt+Right. Focus always goes to the body. At either end, nothing happens and nothing is said (MsgW:1173) |
| Ctrl+Tab, Ctrl+Shift+Tab | Next or previous message tab, focus to its body. Never reaches the list tab |
| Ctrl+number past the last tab | Nothing, silently (VM:2068) |
| Close Other Tabs | Nothing is said (VM:2104) |
| Move to Main Window | Meant to land in the message. In Window mode it shows a blank message and leaves focus in the list (#1554, open) |

### Leaving and coming back

| Action | What happens to focus |
|---|---|
| Alt+Tab from the list and back | Selected row, set again (MW:5720) |
| Alt+Tab from the message and back | The place in the message, if the same message is open. Otherwise the list (MW:5727). This is the held fix |
| Alt+Tab from any other pane | Left to WPF |
| Menu or toolbar from a message | Back to the place in the message |
| Command palette from a message | Back to the message (MW:2930-2987), unless the command moved focus |
| Reply closed or sent | Back to the window that opened it, if the reply was the active window (`ReturnToOpener`, MW:1021). Then as for Alt+Tab |
| Message window closed | The main window. Two moves are queued, see section 3 |
| List refills | The row is kept. Focus moves only if it was in the list. Skipped while a menu or the toolbar has focus, or a message is open (MW:597-785) |
| App start | The message list, once loaded. A quiet start waits until the window is first activated (#770, #939) |
| Restore from the tray | Goes through the same activation code as Alt+Tab |

### Changing Message Open Mode in Settings

Nothing is announced about the change in any case. The code is VM:3207-3231 and MW:9734-9751.

| Change | What happens |
|---|---|
| Window to Reading pane or Tab | **The message pane's browser never starts** until QuickMail restarts. See finding 1 |
| Reading pane to Tab or Window | An open message closes. Focus returns to the list if it was in the message |
| Tab to Reading pane | All tabs close. A message on show can stay on show (*inferred*) |
| Tab to Window | All tabs close and the message closes. Focus to the list |
| Reading pane to Tab, with a message tab already open | That tab may stay chosen with no message showing (*inferred; walk*) |

## 3. Mechanisms

### Counts

Counted by script from code, leaving out comments, strings and method definitions.

| What | Count |
|---|---|
| Direct focus calls: main window, message window, body control and their helpers | **149** |
| of which `MainWindow.xaml.cs` | 103 |
| of which `MessageWindow.xaml.cs` | 13 |
| of which `ListRowFocus` | 11 |
| of which `MessageBodyWebView` | 6 |
| of which everything else | 16 |
| Calls to `ListRowFocus`'s focus methods, on top of those | 13 |
| `Activate()` calls | 21 |
| Lines of page script that call `focus()` | 6 |
| Dispatcher calls for any purpose, main window | 100 (79 at Input, 19 at Background) |
| Dispatcher calls for any purpose, message window | 20 (16 at Input) |
| Named focus methods | 47 (41 main window, 6 message window) |
| Flags and remembered state that take part | **42** |
| Policy and helper classes that take part | **30** |

In 0.8.85 the same script finds 113 direct calls in `MainWindow.xaml.cs` and 13 in `MessageWindow.xaml.cs`.

So 72 things can take part in deciding a move: 42 flags and 30 classes.

### Flags and remembered state

Main window, 29:

| Flags | What for |
|---|---|
| `_webViewReady` (119), `_messageBodyRenderVersion` (149), `_openFocus` (5207) | Is the page ready, which render is current, is an open still moving focus (#959) |
| `_messageBodyHasFocus` (132) | Focus is in the page. WPF can't tell on its own (#672, #1244) |
| `_origin` (135) | Where a command was asked for (#1278, #1469) |
| `_paneIndexBeforeDeactivation` (153), `_messageBeforeDeactivation` (5664), `_checkFocusOnActivation` (7715), `_focusGoesToMovedMessage` (5764) | Coming back to the window (#1237, #1408) |
| `_paletteRestoresFocus` (158) | The palette is putting focus back (#676) |
| `_menuEnteredFromBody` (2454), `_barEnteredFromBody` (3188), `_focusChanges` (3097), `_keyboardNavigationsPending` (3101) | Coming back from a menu or toolbar (#148, #1473) |
| `_placeBeforeRebuild` (1276), `_landingsPending` (1279), `_collapsedWhileViewing` (9128) | Keeping a place in a grouped tree |
| `_treeSyncedFolder` (1341), `_folderTreeSpot` | Which folder the tree lands on (#1278) |
| `_messageListKeyPresses` (4177) | The user has pressed a key in the list since |
| `_quietStartGate` (2265) | A start in the background (#770, #939) |
| `_tabShownVersion` (7712), `_tabChangedVersion` (8228), `_paneToLeave` (7719), `_tabList` (7862), `_shownBeforeTheTabList` (7866), `_settingStripSelection` (8224) | Changing tabs (#1489, #1517, #1523) |
| `_rulesReturnTo`, `_rulesReturnFocus` (10274) | Coming back from the Rules Manager |

View model, 6: `IsLeavingTabWithoutFocus`, `IsLeavingTabOpen`, `ClosedTabsRow`, `IsMessageOpenInWindow`, `IsReplacingInBackground`, `RowKeptByReplacement`.

Message window, 7: `_webViewReady` (32), `_renderVersion` (33), `_f6FocusStop` (52), `_openFocus` (903), `_menuEnteredFromBody` (912), `_bodyFocusedBeforeDeactivation` (958), `_paletteOpenedFromBody` (1228).

### Policy and helper classes

| Class | Decides |
|---|---|
| `MessageOpenFocusPolicy`, `MessageOpenFocusGate` | When an opening message takes focus (#851, #959) |
| `MessageBodyFocusFlag`, `HostedWindowFocus` | Whether focus is in the page (#672, #1244) |
| `MessageBodyWebView`, `MessageBodyFocus` | How focus enters the page and returns to a place in it |
| `MessageBodyNavigation`, `BodyKeyRelay` | What the page does with keys and links |
| `MessageBodyAnnouncer` | Speech from inside the page (#1416) |
| `KeptBrowser` | Keeps the browser process, so later message windows are read (#1481) |
| `ReadingPaneTabOrder` | Tab into and out of the message (#106, #1245) |
| `ActivationFocusPolicy` | Coming back to the main window (#1237, #1408) |
| `ReturnToOpener` | Which window a closed reply hands back to |
| `ContextMenuFocusPolicy`, `ContextMenuInitialFocus` | Shift+F10 menus (#672, #148, #255, #693) |
| `MenuBarAccess` | Alt and F10, from the page too |
| `EscapeOwnership` | Whether a menu or the window gets Escape |
| `CommandOrigin` | Where a command was asked for |
| `TabMessageOpening` | Whether a tab's message is still to open (#1489) |
| `ListRowFocus` | Landing on a list row (#1354, #1470) |
| `GroupedPlace`, `GroupedMessageTreeController`, `TreeViewItemRealizer`, `TreeViewFocusHelper` | Landing on a tree item (#617) |
| `NavigationFocusPolicy` | Whether a folder change moves focus |
| `StartupFocusPolicy`, `QuietStartGate` | The first focus move (#770, #939) |
| `StatusBarFocusPolicy` | A status region that hides under focus (#806) |
| `RadioGroupNavigation` | The calendar's view group (#441, #1531) |
| `SafeModal` | Where focus waits during a dialog (#1123) |

### Timers and waits

| Wait | Where |
|---|---|
| Up to 4 s for a page to load, 3 s to take focus, retry each 100 ms, focus anyway after 2 s | `MessageOpenFocusPolicy` |
| 2 s for a list row to exist | `ListRowFocus` |
| 1 s to enter the page from its end | `MessageBodyWebView` |
| 50 ms between the two steps of a return to the page | `MessageBodyFocus` |
| 1 s before spoken text is cleared from the page | `MessageBodyAnnouncer` |

### Where two of them can decide the same move

1. **Escape in the message.** The window's key handler has a branch for Tab mode (MW:2875). The page's own relay always calls `CloseReadingPane` (MW:4851). Which one runs depends on which sees the key. They don't do the same thing. In Tab mode `CloseReadingPane` shows the list but leaves the message's tab as the active one, because `LeaveTabOpen` does nothing outside Reading pane mode (VM:1965). Choosing that tab again would then do nothing. *Inferred; walk.*
2. **Coming back from a menu or toolbar.** WPF's restore, `ReturnToBodyAfterMenu`, `GiveFocusBackAfterTheBar` and `OnActivated` can all act.
3. **Closing a message window.** The Closed handler queues a move to the list (MW:8158-8199) with no check that the main window is active. `OnActivated` queues its own. Both are at Input priority.
4. **Coming back to the window.** `OnActivated` tests four flags in order before it asks `ActivationFocusPolicy` (MW:5685).
5. **A list refill after a delete.** The rebuild handler and the six "land on" methods both queue a move. A comment at MW:593 relies on the order they were queued in.
6. **Going to the message list.** At least five methods do it, with different rules: `FocusActiveMessagePanel`, `ReturnFocusToMessageList`, `FocusMessageListPane`, `FocusSelectedMessageRowNow`, `FocusWhatIsOnShow`.
7. **Entering the folder tree.** The caller picks a target, then `FolderList_GotKeyboardFocus` picks again from where focus came from (#1219).
8. **F6 in a message window.** A counter decides, not where focus is (MsgW:1056).

### What still holds from draft PR #1413

| Part of the prototype | Now |
|---|---|
| Park and restore focus when the window is left | Solved another way by #1527: `MessageBodyWebView.ReturnFocus` is the one way back into a message |
| Menu and toolbar return | Solved another way by #1520 |
| Tab close and Ctrl+Alt+3 | Solved another way by #1521 |
| Landing on a row in list windows | Solved another way by #1501 (`ListRowFocus.OpenOnRow`) |
| Later message windows not read | Solved another way by #1552 (`KeptBrowser`) |
| A ticket that cancels a queued move once the user presses a key | **Still only in the prototype.** Today only separate checks do part of this |
| Waiting for the page's text to reach accessibility before focusing | **Still only in the prototype** |
| One owner for each window | **Still only in the prototype** |

"Solved another way" is *inferred* from comparing the code. It isn't a statement from those issues.

## 4. Findings

"Reading" means the code settles it. "Walk" means a VM check is needed to know what the user gets.

### Messages that don't appear, or can't be reached

1. **Switching from Window mode to Reading pane or Tab doesn't work until a restart.** The code that starts the browser waits for a change notice on `MessageOpenMode` (MW:565). That property never sends one (VM:1813, set at VM:2254 and VM:3208). Enter then opens a pane with header fields and an empty body. Focus stays on the list. The status bar says "Message loaded." F6 has no body stop. 0.8.85 has the same code. *Reading; walk to confirm.*
2. **A message opened from a calendar event isn't displayed, and focus doesn't move to it.** `OpenCalendarSourceMessage` (VM:14125) runs the select command and nothing else. Only three places render a message (MW:1113, 7568, 7703), and this path reaches none of them. Its comment says it follows Message Open Mode. It doesn't. *Reading; walk.*
3. **Move to Main Window in Window mode shows a blank message** (#1554). It's the same missing browser as finding 1. Already confirmed there.
4. **A message window that fails to load says nothing.** The error is only logged (MsgW:611). The main window at least writes to the status bar. *Reading.*

### No way in, or no way to learn it

5. **Turning on the reading pane tells the user nothing.** The pane stays hidden until a message is opened. Settings says messages open "when you press Enter or select one" (`SettingsDialog.xaml`:846-879). Selecting one doesn't open it. *Reading.*
6. **No key goes straight to the message or its header fields.** F6 reaches the body. The header fields are reached only by Tab or Shift+Tab. In a message window, Subject is an F6 stop. *Reading.*
7. **Focus Tab Strip's key doesn't work while a message is selected.** Ctrl+Shift+T also belongs to Create Rule from Message, which is registered first (VM:3475, MW:1710). `KEYBOARD-SHORTCUTS.md` lists both (lines 44 and 114). *Reading; walk.*
8. **A message window's "Message 3 of 47" can't be reached.** Its status bar takes no focus and isn't an F6 stop. *Reading.*
9. **There's no next or previous message command while reading in the main window.** Alt+Left and Alt+Right work only in message windows. *Reading.*

### The same action landing differently

10. **Ctrl+1, 2, 3 and 9 change meaning with the tab strip.** In Reading pane mode, opening one tab changes them. Nothing says so at the time. *Reading.*
11. **Tab numbers don't match.** Ctrl+Tab says "Tab 1 of 2" and counts only message tabs (VM:2047). Ctrl+number counts the message list as tab 1. So "Tab 1" is Ctrl+2. "Tab moved to position N" counts the list too (VM:2090). *Reading.*
12. **Escape and Ctrl+W differ by mode.** In Reading pane mode both close the message. In Tab mode Escape keeps the tab. In a window both close the window. *Reading.*
13. **Escape from any pane closes an open message.** From the folder tree, toolbar or status bar it closes the message and moves to the list (MW:2883). That includes the search box: the window's handler sees the key first, so Escape closes the message and doesn't clear the search. *Reading; walk the search box.*
14. **F6 from the header fields goes to the account list,** not to the body right below (MW:6171). Shift+F6 goes to the status bar. *Reading; walk.*
15. **F6 in a message window goes by its last count.** After Tab or Alt+A, F6 may go somewhere other than the next part (MsgW:1056). *Reading; walk.*
16. **F6 to the body speaks in the main window and is silent in a message window** (MW:5196, MsgW:1056). *Reading.*
17. **Closing a message window returns to the message it was opened from,** not the one last read with Alt+Left or Alt+Right. *Inferred; walk.*
18. **Closing a message window after an Alt+Tab trip may bring up another program.** Replies have `ReturnToOpener`. Message windows don't. *Inferred; walk.*
19. **After arrowing to another folder, Tab to the list and Shift+Tab back lands on the open folder,** not the one arrowed to (MW:3292, #1219). *Reading.*

### Moves and keys that say nothing

20. **Changing Message Open Mode is silent,** even when it closes a message or every tab (VM:3207-3231). *Reading.*
21. **Alt+Left and Alt+Right at the first or last message do nothing, silently** (MsgW:1173). *Reading.*
22. **Ctrl+number past the last tab, and Close Other Tabs, say nothing** (VM:2068, VM:2104). *Reading.*
23. **Ctrl+Alt+3 in the calendar probably does nothing.** `FocusMessageListPane` has no calendar case (MW:7852). F6 works. *Inferred; walk.*
24. **Some dialogs opened while reading may not return to the message.** Report Bug (MW:6036), Sound Tutorial (6072), Admin Consent (6095) and Theme Manager (9780) save WPF's focused element, which is nothing while the page has focus. *Inferred; walk.*
25. **Announcements made while focus is in the message may be lost.** They include "Message body. {subject}" and the Escape hint (MW:5196-5197), "No attachments." (5430), Load Pictures (5094), plain text view (5975), and the tab announcements (397-402). *Walk.*

### Announcements that are false or repeated

26. **"Message loaded." over an empty body** (VM:7001), in finding 1. *Reading.*
27. **"No account added. Press Enter here to add one…"** is said even if focus fell back to the empty Accounts list (MW:7452-7466). *Reading; walk.*
28. **The Escape hint repeats on every F6 to the message** (MW:5197). *Reading.*
29. **The status bar may be read twice,** once by QuickMail and once by the screen reader (MW:5805). *Inferred; walk.*

### Where the docs disagree with the code

30. **`USER-GUIDE.md` 627-632** lists four F6 panes and calls the fourth "the currently selected message". The code has up to eight stops, and the reading pane shows only an opened message.
31. **`USER-GUIDE.md` 634-641** gives Ctrl+1, 2, 3 and 9 with no word about the tab strip. The exception comes some 2,600 lines later.
32. **`USER-GUIDE.md`, the Reading Pane section (from 1202),** never says where focus goes when a message opens, or that Escape closes it.
33. **`USER-GUIDE.md` 1256-1258** says F6 in a message window visits "the header fields". It visits only Subject. It also says closing returns to "that message in the list". See finding 17.
34. **`USER-GUIDE.md`, main shortcuts table (3245-3293),** leaves out Ctrl+0, Alt+A and Ctrl+W, and says Escape only closes contact mail.
35. **`KEYBOARD-SHORTCUTS.md` 22** says Escape closes the reading pane, with no note for Tab mode. Alt+Left and Alt+Right in message windows aren't listed.
36. **The keyboard tutorial** (`TutorialViewModel.cs`:44-47) says F6 cycles "through all panes" including the reading pane. It doesn't say a message must be open, and leaves out the search box and tab strip.

## 5. Steps to walk in the VM

Use formatted HTML mail. Run each step with JAWS and with NVDA. Prove focus by pressing a key and seeing what it does. Don't bring the window to the front between keys.

1. Start in Window mode. In Settings, change to Reading pane. Press Enter on a message, then F6 all the way around. (1, 5, 20, 26)
2. Restart. Press Enter on the same message. Note what is said, then press F6 around and back to the message. (25, 28)
3. From the message, Shift+Tab to the header fields. Press F6. Go back and press Shift+F6. (14)
4. With a message open, press Escape from the folder tree, the toolbar, then the search box with text in it. (13)
5. With a message open, Alt+Tab away and back. Repeat with a menu, the palette, and a reply that is closed. Then repeat with Report Bug and Theme Manager. (24)
6. Delete a message from the list, then while reading. Let new mail arrive while on a row, and while reading.
7. Change to Tab mode. Open two messages. Press Ctrl+Tab, then Ctrl+1, 2, 3 and 4. (11, 22)
8. In a tab, press Escape several times across fresh opens. Check that the tab stays, and that choosing it again shows the message. Then press Ctrl+W. (12, and section 3 item 1)
9. With a message selected, press Ctrl+Shift+T. (7)
10. With a message tab open, change to Reading pane mode, then back to Tab. Note what is showing and where focus is.
11. Change to Window mode and restart. Open a message. Press Tab twice, then F6. Press Alt+A, then F6. (15)
12. Press Alt+Right three times, then Escape. Note which row has focus. (17)
13. Open a message window, Alt+Tab to another program and back, then press Escape. Note which program is in front. (18)
14. Open the calendar. Press Ctrl+Alt+3. Then open the message behind an invitation, in each of the three modes. (2, 23)
15. Press Ctrl+9 with no tabs open and listen for a repeat. Press Right through every region. (29)
16. Start with no accounts, cancel adding one, and press Enter where focus lands. (27)
17. Hide to the tray while reading, then restore.
18. Press Tab and Shift+Tab all the way around the main window, with a message open and without, and around a message window.
