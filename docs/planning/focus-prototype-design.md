# Focus prototype: design

Issue #1555. The rules are in `focus-rules-draft.md`, and they win if this document differs from them. The findings, given here by number, are in `focus-map-main-window.md` and `focus-map-dialogs.md`.

This began as a prototype, tried in test builds 6 and 7. It ships in 0.8.86. What it doesn't cover yet is tracked in #1555.

**Short names for files.** `MW` is `Views/MainWindow.xaml.cs`, `MsgW` is `Views/MessageWindow.xaml.cs`, and `VM` is `ViewModels/MainViewModel.cs`. Line numbers are for commit eca8a962. *Inferred* marks what was worked out from the code and not tried.

"Build 5" is the fifth test build of 0.8.86, which the prototype is compared with.

**The first message opened with NVDA** is gone into in two parts (`FirstEntry`, #1481): the page gets the keyboard, QuickMail waits for the browser to answer, and then the usual entry runs. Once for each browser process, in the main window and message windows alike. In the reading pane it was silent 1 time of 39, and 15 of 47 without it. In message windows it made no difference with NVDA. When a message is silent, pressing F6 around to it has it read.

## 1. The design

### Types

| Type | Job |
|---|---|
| `Pane` | Toolbar, Accounts, Folders, Search, List, TabStrip, Header (fields and attachments), Body, StatusBar, Nowhere |
| `FocusRing` (pure) | The next F6 stop, from where focus is and which panes are available |
| `EscapeRule` (pure) | What Escape does: close the message, show the list, clear the search, or nothing of ours |
| `FocusIntent` (pure) | Which keys count as the user moving on, from draft #1413 |
| `FocusRequest` | Target pane, kind, reason, what it waits for, render version, attempt |
| `FocusEntry` | What came of trying to enter a pane: Refused, Landed, or Arriving when it takes more turns |
| `FocusDirector` | One per window. Holds one request at a time, and one Return behind a Move. The only caller of "enter this pane" |
| `IFocusSurface` | Implemented by each window: where focus is, what is available, how to enter a pane. It never decides |

The three kinds of request, strongest first:

- **Move:** the user asked to go there. Opening a message is a Move.
- **Return:** something closed, or the window is active again.
- **Repair:** focus is nowhere.

### Three states that look like "nowhere"

A window reports `Pane.Nowhere` in three cases, and the director treats each differently:

| State | How the director knows | What happens |
|---|---|---|
| A menu or the palette has focus | `OverlayOpened` was called and `OverlayClosed` was not | Nothing enters any pane. Requests are held |
| An entry is on its way | `Enter` returned Arriving, and no report has come | Weaker requests and ones for the same pane don't disturb it |
| Nothing has focus | Neither of those | A Repair acts, and a Move that fails goes to a stand-in |

### Life of a request

- **Made** when the key is handled, before any `await`. For opening, that is `OpenMessageFromListAsync` (MW:7545), not after the page loads. Today the open loop takes focus even if the user arrowed on while the message loaded (*inferred*, from MW:5164).
- **Waiting** until what it waits for has happened (this render ready, or activation), the window is active, and no menu or palette is open. A request for the message also waits, without being told to, while the message can't take focus and its page is still on its way. That covers coming back to a message window during its first load, and Ctrl+4 while a message loads.
- **Being entered** from the call to `Enter` until focus lands or the entry fails. Only then has it finished. A failure goes on to the stand-ins.
- **Interrupted** when a menu or palette opens, another window becomes active, or its page is replaced. It waits again and is later entered from the start. Going on would take focus out of the menu, or bring the window to the front.
- **Superseded** by a newer Move, or by a user move: a key or click in that window, a key relayed by the page, or leaving QuickMail for another program. Modifier keys, Alt alone and F10 don't count.
- **Ended for good.** This is decided when the key or click happens. A request left behind never comes back, whatever focus does later.
- **Keys that go nowhere don't end it:** with focus nowhere (from #1413), in an open menu, or in the pane being entered. With focus nowhere or in the pane being entered, a key such as Tab can still move focus. The request ends when focus arrives in another pane.
- **Leaving for another program ends a Move, not a Return.** A Return says where the user was, and that is still true when they come back.
- **Moving between QuickMail's own windows is not a user move.** #1413 counted every activation, which would cancel Move to Main Window as its window closes (*inferred*). `Application.Deactivated` tells the two apart.
- **One Return can wait behind a Move,** whichever was made first. If focus moves for the Move, the Return never runs. If the Move is cancelled, fails or was there already, the Return runs.
- **Merged:** two Returns to one place become one. So does any request for the pane being entered.
- **A Return to a pane that already has focus does nothing,** because WPF may have put focus back in the right field by itself, and entering the pane would go to its first one. The message is the exception: its page has to report its focus again (#1408).
- **A Return to a place that has gone** goes to the list, on its nearest row. With no list on show, it goes to the message, then its header, then the toolbar. A Move that fails with no Return behind it leaves focus where it is, unless that is nowhere, and then it does the same.
- **A page that replaces the one with focus is entered,** whether or not anything asked. For another message, that is an open.
- **The same message rendered again is not an open.** After a change of theme, or Load Pictures, the director makes a Return, not a Move. Today focus is left alone (MW:5015). A Return can't restore a screen reader's reading position in a new page. The better answer, for the full rebuild, is not to load a new page: change the `--qm-*` style variables and the picture sources in the page by script. The styles already use those variables, so the theme half looks practical (*inferred*, not tried).

Alt alone during a load keeps the open, which runs when the menu closes. Alt and a letter ends it, because the letter is a key pressed in the list.

The director logs every request and its outcome. It also logs any change of pane that had neither a request nor a user key. That log is the work list for a full rebuild.

### The calls each window makes

**The user**

| Call | When |
|---|---|
| `UserPressedKey` | A key that `CountsAsMove`, before its command runs. Also for keys the page relays |
| `UserMoved` | A click in the window or page, not in an open menu |
| `FocusChanged(pane)` | Every time focus changes, including into the page. The director relies on it: it ends requests, and records that the user has been in the page |
| `LeftProgram` | `Application.Deactivated`. Unsubscribe when the window closes, or the window stays in memory |
| `WindowDeactivated` | `Deactivated` |

Two of these need work before they can be made:

- **Clicks on menu items must be filtered out.** They are expected to reach the window's `PreviewMouseDown` through the logical tree (*inferred*). Reported as `UserMoved`, they would end the menu's Return.
- **Nothing reports clicks in the page today.** The page script relays only keys, so it needs a mouse relay. That report always comes late, so it can't be relied on for a click that activates the window (see below).

**Activation**

1. At `Activated`, at once: `Request(where the user was, Return, reason, FocusWait.Activation)`. Leave this out when a click activated the window.
2. On a later turn, at Input priority: `WindowActivated()`. A click that WPF sees has been counted by then too, and has ended the Return.
3. After a click that was not in the page and gave no control focus, `Request(where the user was, Return, reason)`. Windows can have put focus back in the page by itself, and the page then has it without reporting it.
4. If focus is still nowhere after that: `Request(where the user was, Repair, reason)`.

**How to tell that a click activated the window:** WPF doesn't see clicks in the page. Take it from Windows' own message instead, in a window hook added in `SourceInitialized`:

1. On every `WM_ACTIVATE`, set `clickedContent` to true when the low word of `wParam` is `WA_CLICKACTIVE` and `WM_NCHITTEST` at `GetCursorPos` is `HTCLIENT`. Setting it every time keeps it from going stale.
2. In `Activated`, copy the flag into the work queued for the later turn. If it is true, don't ask for the Return.

This was tried in a small WPF app with a WebView2, in a VM with real mouse input and no screen reader running:

- `WM_ACTIVATE` came before `Activated` every time. `WA_CLICKACTIVE` was set for every click in the page, on a row and on the title bar, and never for Alt+Tab or the taskbar.
- With no check at all, returning focus on activation undid the click 20 of 20 times. With this rule, all 110 tries were right.
- Both parts are needed. Alt+Tab with the mouse over the page also gives `HTCLIENT`.
- Don't use `GetMessagePos`, which can hold an old position. Don't wait for `WM_MOUSEACTIVATE`, which the window never gets for a click in the page. Don't use `WM_PARENTNOTIFY` or the page's own click message, which can arrive late.

An entry still on its way when the window was left counts as where the user was. So does a message window's message while it is still loading.

In the main window (step 8):

- **There is one way back,** `OnActivated` and then `ComeBack`, for another program, another window of QuickMail's, a dialog, a closed message window and the notification area.
- **Only `Application.Deactivated` ends a pending Move.** Another window of QuickMail's opening does not, the tab list included. The message takes focus once the user is back.
- **Nothing works out who moved focus while the window was away.** A command that goes somewhere asks the director, so its Move takes the place of the Return. Whatever else focus is on when the window comes back is WPF's doing, and the Return stands.
- **The selected row can have changed meanwhile.** WPF gives focus back to the old row. The window notes the selection as it is left, and goes to the selected row only when that has changed. A focused row that is not selected is otherwise where the user was, as while they choose several with Ctrl.
- **A Return that has not finished says where the user was.** `ReturningTo` gives its pane, and leaving the window goes by that before it goes by focus.
- **A dialog over the message** puts focus on the Date field while it is up. Its Return is asked for as the dialog opens, so a user who leaves meanwhile still comes back to the message. After the tab list it waits a turn, so that a Move to the chosen tab's message goes first (#1515).
- **Focus that Windows has put back in the page is not sent in again.** An entry that starts as the window becomes active, with focus in the page already, goes only to the page's text (`FocusCameBackToThePage`, #1515). The director sets it from what it sees. The caller used to say so.
- **A dialog takes focus away before the window hears it has been left,** and so does minimizing. The window notes what had focus when it went to nothing, and that is where the user was. For a toolbar button, WPF's own answer is what had focus before the toolbar.

**Windows opened over the main window** have one way back, `ReturnWhenClosed`, asked for before the window opens:

- It notes the pane the user is in and the control in it. From a key, a menu or the palette, that is where they were before it.
- When the window closes, it asks for a Return to that pane, with the control as the request's `At`. When the control has gone, the pane is entered as usual. When the pane has gone, its stand-in is.
- Rows are not noted. A list makes them again as it scrolls and refills, and knows its selected one.
- A window that closes behind another asks for nothing. Focus in this window would bring it to the front.
- A Return for one place takes over from one for its pane, and not the other way round. The window is active, and has asked for its own Return, before the one over it says it has closed.
- Windows shown with `ShowDialog` need nothing: coming back to the window covers them.
- A closed message window goes to the list, unless it held an attached email, which goes back to the attachment.

Not covered by the input tests, because the test window has a thread of its own and the application another: `SafeModal` finding the window to park (they call the step after that), and `ReturnToOpener` on a message window. They stand in for `Application.Deactivated` with the same Windows message, and `LeavingTheProgramTests` checks that the window listens to it.

**A message window** (step 9) has a director of its own and follows the same pattern. The code is in `FocusDirectedWindow.cs`, and its page in `FocusDirectedWindow.Page.cs`. `MsgW` derives from it and says only what the window is made of, how its page is built, and what its commands do.

- **The main window does not derive from it yet.** Its own copy of the same code was being changed on another branch at the time. The names are the same on both sides, so that it can move over. Until it does, the two are duplicates.
- **A message that comes while a menu or the palette is open waits for it to close,** and for the command chosen from it to start. The command acts on the message the menu was opened on.
- **Alt and a letter that opens a menu is not the user moving on,** as Alt and then the letter is not. It is when a command has that key, or no menu does.
- **A message whose browser has stopped** is said once and focus goes to Subject. All message windows share one browser, so each loses its page at once: only the active one says so, and each of the others when the user comes to it. Show Message Again in the palette shows it again, and loads again one that did not load. A load that fails while the user is elsewhere waits for them in the same way.
- **The Rules window** activates the message window as it closes, and the message window's own return does the rest.
- **A command acts on the message on show** (`ShownMessage`). Alt+Left and Alt+Right choose a message at once, and the window shows the one before until the new one has loaded. Delete, Archive, Mark as Read, Reply, Save and the rest used to act on the new one, which the user had not been shown. With no message on show, as while the first one loads or after one failed to load, a command does nothing and says why.
- **From the moment the new one takes its place until its page is on show, there is none.** The page of the one before is still there and still takes keys. A command queued before either moment runs before it: the window lets what is waiting run first. An invitation button or Load Pictures counts only in the page of the message the window has, by its render token. The new page is on show when it has loaded, or, when that takes longer than its grace period, once it has replaced the one before.
- **A message is marked read when its page is on show,** and not when it could not be shown or was passed by.
- **Leaving while the first message loads** counts as being in the message, and it is read when the user is back.

**For the VM:** restoring from the notification area while reading was silent with NVDA 6 of 6 times. It is now the same Return as Alt+Tab. Listen for whether that is enough: the page may still count as hidden when the script runs.

**Menus and the palette**

Only menus and the palette are overlays. **The toolbar is not one: it is a pane.** Reported as an overlay, it would hold the next F6 and trap the user in it.

- `OverlayOpened(return to, reason)` as it opens. Keep the result. For one opened from another, pass where the user was before both. By the time focus is in a menu, `Where` is already Nowhere, so take where the user was from the old focus, as `TrackWhereFocusIs` does.
- **What the user was on is recorded as they go in, with where they were** (`CommandOrigin`, `UsersPlace`). One record says where focus goes back to and what the command acts on. There used to be two, and a message that arrived while a menu was open came between them: Delete took that message, and not the row the menu was opened on. The palette keeps what the menu it was opened from had.
- **What has gone by the time the command runs is left alone** (`StillThere`). A command never takes what has come in its place. Rows that a refill has replaced are found again.
- **A key acts on what is there as it is pressed.** So does one pressed on the toolbar, which stays open while its keys act on one row after another. The toolbar's own buttons do too: only a menu or the palette records what the user was on as it opens. A key that was waiting as a menu closed does not act on what the menu was about. A command chosen from the menu still does: it runs ahead of the key.
- **A group's own menu asks the same place as everything else.** Its mail commands were bound to the tree's selection, which can change while the menu is open. Only Expand and Collapse still go by it.
- **In a grouped view with nothing selected there is no target.** The groups are made again in the background, and for a moment none is selected. The message that was selected some time before is not what the user is on.
- **Alt with a menu's letter is not a move,** as Alt and then the letter isn't. A command that has been given that key counts as before.
- `OverlayClosed(that result)` when it has closed. Every overlay needs this, or `Cancel(that result)` if it did not open after all. `OpenByAccessKey` returns false when no menu has the letter (MW:2503).
- **While a menu is open, `Where` must be Nowhere,** a toolbar button's menu included. The director relies on this: a key pressed while `Where` is a pane means that every menu has closed, whether or not that was reported. So a missed close holds requests only until the next key in a pane, or the next click. Keys pressed with focus nowhere don't end that, because they look the same as keys in a menu.
- **A menu:** call `OverlayClosed` when focus leaves the menu, before the command runs, because commands read where focus is (MW:3236).
- **The main window tells menus by focus going in and out,** not by their opening, so one that never opened needs no report. A context menu, a toolbar button's included, has a window of its own, and `GotKeyboardFocus` in it never reaches the main window. `LostKeyboardFocus` on what had focus does, and names the menu item (*seen in the input tests*). `InputManager.LeaveMenuMode` covers a menu that closes with no change of focus to tell by.
- **A toolbar button's menu** is an overlay of its own, opened when the menu opens. It returns to where the user was before the toolbar.
- **When focus leaves the toolbar for the window itself** and no menu has opened, ask for a plain Return to where the user was before the toolbar.
- **The palette opened from the page:** call `OverlayClosed` at Input priority from `Closed`, behind the chosen command. A Move the command asked for is held until then, and wins.
- **The palette opened as a dialog** gives focus back before its command, as today. Either order works.
- A command that goes somewhere asks the director for it. Nothing checks whether one moved focus by itself.
- If a click closed it and focus is nowhere on a later turn, ask for a Repair. The director doesn't do this at the close: the click may be about to put focus somewhere.

**The message's page**

Opening asks for `Request(Body, Move, reason, FocusWait.Render)`. `RenderStarted(version, sameMessage)` is then called for every render:

- `sameMessage: false` for the page of a message being opened. It goes to whichever Move to the message is waiting for one, so the window doesn't have to say which request it is for.
- `sameMessage: true` when the message in the latest page is rendered again, for a change of theme or Load Pictures. A message still being fetched goes on waiting.

**Ctrl+4 while a message loads** is a plain `Request(Body, Move, reason)`. The key has ended the open, and the new request waits for the page by itself. It waits even when the message before it is still on show in the page: going there would count as arriving, and the new page would then come with focus on nothing in it. Pressed in a menu, it closes the menu, and focus goes back to where the user was until the message comes.

Every way out of a render must then report one of these:

| Way out | Report |
|---|---|
| Navigation completed, or the 4-second limit passed | `RenderReady(version)` |
| A newer render took over (MW:5114, 5130) | Nothing more. The newer one's `RenderStarted` covers it, and it has to be called |
| The browser could not start, or not within 30 seconds, or building or navigating threw | `RenderFailed(version)` |
| The browser, or the page's process, ended while a message was on show | `PageLost` for the page on show, after the message is unavailable |
| The message closed (`CloseReadingPane`, MW:5544) | `PageClosed()`, after the message is unavailable and before asking for the list. The window always asks for the list next, on the right row: the director doesn't do it |
| No render started: the load failed | `Cancel(the open's request)`, even if the user has moved on since. Something else may be waiting for the same message |

In the main window every render goes through one method, `RenderMessageAsync`, which makes these reports. A theme change waits for its navigation there too.

- **The load starts before the request is made.** It closes the message on show at once, and `PageClosed` would end a request made just before it.
- **A tab dropped while its message was loading** needs its own `PageClosed`: no message was open, so nothing changes to tell by.
- **Clearing a search selects the open message's row, and doesn't move focus.** The view model selects it in the flat list and raises `OpenMessagesRowSelected`. The grouped views are made again later, so the window keeps the row in `_openMessagesRow` until then, and drops it when the user clicks or presses a key in the list. Closing the message afterwards then lands on its row.
- **An arrow key in the list doesn't stop a load.** Like F6 and Ctrl+2, it only ends the open's claim on focus. In the reading pane the message opens, focus and the selection stay on the user's row, and commands there act on that row. Escape drops the load. So does the message leaving the list, and a second message opened takes over.
- **After a tab's message is shown, ask for a Repair.** It covers the list, so it can have taken the place focus was in after the user moved on. When they went on in the list, what they were on there is recorded as the message covers it, and commands act on that until focus goes into the message or a pane, because it is the last thing they heard. A page being ready doesn't end that: with a menu open, focus can't go in yet.
- **From a change of tab until the user moves on, commands act on the tab's message** (`TabAskedFor`). Focus can still be on a row of the list then, and a grouped tree's selection doesn't follow a tab, so what is selected there is what the user left behind. Going to another row or another pane ends it, and so does focus in the message. The tab strip, the toolbar, the status bar and a menu don't, and neither does focus that Windows gives back, or a row the list puts focus on as it is filled. A load that fails doesn't end it either, but from then on focus coming back to the row does, as after a menu or another program: the row is read again. In the flat list that row is selected again. A context menu acts on what it was opened on, so opening one on a row or a group, by key or by mouse, is a move to it and ends it too. The flat list selects the tab's message as it starts to load, so the row the menu opens on is selected again. The Delete key, the menu bar and the palette still act on the tab's message until the user has moved.
- **A message whose row has left the list by itself doesn't open, and that is said.** Not when the user has opened another folder.
- **A new page ends a Return into the old one** through `RenderStarted` and `PageClosed`. `NavigationStarting` no longer does.
- **Waiting for the browser is part of the render.** `RenderStarted` comes before the wait, so Ctrl+4 waits for the message too. After a start that failed, Ctrl+4 or opening a message tries again.
- **F6 passes by a message that is on its way** or could not be shown. Waiting for it, F6 left focus where it was, and every press after it came to the message again.
- **The browser has 30 seconds to start.** That is a limit on failure: nothing waits it out when the browser starts. One that is only late is used by the next open or Ctrl+4.
- **A browser that ends takes its control with it.** The window puts a new control in its place, and the next open or Ctrl+4 starts a browser in that. With a message on show, focus that was in it goes to that message's header fields, where a command still acts on it, and not to the list, whose selected row can be another message. The user is told, or told when they are back if they are in another program. The same is done when only the page's process ends. The window watches for both as soon as the browser is connected, so one that ends during the rest of the setup is replaced too.
- **A page that stops answering is left as it is.** WebView2 reports it as `RenderProcessUnresponsive`. It is not an exit, and the page can start again by itself.
- **An entry whose page never came has not landed.** It stays where it is, and is made again when the page is ready.
- **Focus on something hidden is nowhere.** WPF leaves it on a covered row for a moment, and a Repair made then found it "in the list".
- **The tab list is a window, but not a way out of this one.** A message chosen in it can still be loading when it closes, so its opening does not drop a pending Move. No other window of QuickMail's does either.

**`Enter`**

- Returns Landed only when focus is in the pane now, and Refused when it did not take focus.
- Returns Arriving for the page, and for the folder tree, whose row is focused on a later turn. The host has focus before it returns.
- Each later step checks `IsStillEntering(request)` with the request it was given, and stops without a report when that is false.
- It ends with `EntryLanded(request)` or `EntryFailed(request)`. Landed means the page has focus.
- **A Return into the page needs a message from the page.** `ExecuteScriptAsync` returns before the script's 50 ms step has run, and doesn't wait for promises. The script has to post a message when that step is done, carrying the entry's `Id` and `Attempt`. The window reports `EntryLanded` only when both match the entry it is waiting for.
- A second call for the same request starts again. The earlier entry has been interrupted.
- `RenderVersion` set means a message focus has not been in: enter it as an open, whatever the kind. Null means go back to the message as it was: GoTo for a Move, `ReturnFocus` for a Return.

**Lists, folders and tabs**

- **A request can say where in its pane to go** (`At`): a row, a folder, a control. The window tries that first, and enters the pane as usual when it has gone. A Return or Repair with an `At` acts even when its pane has focus, because focus can be on a row that has gone.
- **"Go to the list" is one request,** `GoToMessageList` for a command and `ReturnToTheList` for the way back. Either can wait for the list to be laid out or filled (`FocusWait.List`, ended by `ListReady`).
- **A refill asks for nothing when the user has gone elsewhere.** It keeps the row for someone who was in the list, and otherwise only changes the selection.
- **Before focused rows are removed (#667),** focus moves at once, through `MoveNow`. It takes the place of a waiting Return, and a pending Move still runs after it.
- **The view model reports, and the director decides.** Before messages leave the list, for whatever reason, `MessagesLeaving` says which they are and whether the open message is one. `LosesItsPlace` says whether focus has to move: it is on a row that goes, in the message that goes, or nowhere. Someone anywhere else stays there, as after a move that waited for the server. The view model asks nothing about focus. "Nothing selected" counts as losing a place only for someone on the list itself or on a row that goes. No row goes in the calendar.
- **The window answers `MessagesLeaving` with whether the next row is read** (`NextRow`), because only it knows. When it is not read, the view model says what became of the message.
- **The page closes only when the open message is leaving.** Deleting or moving another row leaves the one being read open.
- **In a grouped view, where to land is said before the groups are made again,** from the tree's own selection, so the Delete key, a context menu, a move and a removal on the server all land alike. It is used once, and a key or a click ends it, because where the user goes then is their place.
- **A folder's request for the list ends with its load,** rows or none. One that waited on after a load that failed could take focus from the folder tree at the next sync. The view model says when a folder's own load has ended (`FolderLoadEnded`). `IsBusy` going false doesn't say it: a delete that ends meanwhile clears that too.
- **A change of tab asks at the key press.** A Move to the message, or to the list, ends when the user goes elsewhere, so nothing has to compare panes afterwards.
- **Search, unread messages, the ends of a group, the attachment list, Shift+Tab to the folders and Go in Go To Date** are Moves.

- **A link of QuickMail's own in a page, such as Accept, acts only on the message whose page it was in.** The page sends its render's token with the link, and the window ignores one from a page that is not the open message's.

`IsStillWanted(request)` says whether a request may still move focus. False is no reason to stop loading the message.

### What this costs

The director is more complicated than the first version: it has more state, and about twice as many calls. It is only simpler if flags go.

**The test for going on.** Steps 6, 8 and 9 have to remove these five from the main window:

- `_barEnteredFromBody`
- `_checkFocusOnActivation`
- `_focusGoesToMovedMessage`
- `_openFocus`
- the `pageIsOpening` argument

If they don't, stop: the director isn't worth its size.

All five are gone from the main window. The review of step 8 found that this test is not enough: it passes while older code still moves focus beside the director.

**The second test for going on.** No code outside the director moves focus between panes. A source test enforces it, with a short list of exceptions, each with its reason:

- moves inside one pane: status bar regions, tab strip arrows, attachments, rows and folders
- the Shift+F10 repair and Shift+Tab into the page, which follow a key and need focus at once
- the move made before focused rows are removed from a list (#667), which has to happen first and tells the director

These had to move in first:

1. Windows that put focus back as they close. **Done.**
2. "Go to the list" after a command. **Done.** `ReturnFocusToMessageList`, `FocusActiveMessagePanel` and `FocusCalendarList` are gone.
3. Tab changes. **Done.** `MayMoveFocus`, `_paneToLeave`, `PutLostFocusBack`, `_tabList` and `_shownBeforeTheTabList` are gone.
4. List refills. **Done.**

`ComeBack` no longer works out whether something else moved focus, and neither does a menu or the palette as it closes. The source test is `FocusStopTest`. It has every direct focus call in the main window by method, with what the call goes to, against a list with a reason for each. A call changed to go somewhere else fails it. Selecting an item in a tree counts too, because that moves focus when the tree has it. So do calls to the window's own methods that move focus, so a command can't go round the director through those. What a request gives as its `At` is not counted. A second check fails when the main view model asks where focus is or asks for it to go anywhere.

**Still beside the director,** all after focus has arrived in a pane: the folder tree's own handler, which goes to the open folder (#1219), landing beside a folder that was removed, a list's first row being selected as focus comes in, and the page being given the keyboard when its control gets focus.

**Exceptions that weren't in the plan.** These also move focus between panes, or could, and are on the list:

- **Tab and Shift+Tab where WPF's own order is asked for:** Shift+Tab from the account list and from Clear search. The key has already ended any request.
- **Parking focus on the Date field while a dialog is open over the page.** The way back is a request, made at the same time.

A message window has a list of its own in the same test, with eight entries.

**What the test can't see:** focus that WPF moves by itself, and a focus call in a window opened over this one. It reads the source, so a call made through a new kind of helper needs the helper added to it. Another check fails when a new helper file moves focus.

Two more stop deciding focus but stay, because they also time speech (MW:6780, 6785): `_menuEnteredFromBody` and `_paletteRestoresFocus`. One tab version stays, to tell whether a tab's load has been overtaken by another.

The main risk is a missed call. A menu that is never reported closed holds requests until the next key in a pane or the next click. A render that is never reported leaves whatever waits for it waiting, until the user goes somewhere else. The log lines starting "held" show both.

### Entering the message

- `MessageBodyWebView` becomes the only way in, with Open, GoTo, Return and FromEnd, as #1247 suggests.
- F6 and Ctrl+4 use GoTo, which keeps today's F6 path. That path made the first message readable 6 times of 6.
- Return stays `ReturnFocus`.
- One "the director is entering" check (`IsEntering`) replaces the stand-aside tests at MW:5393-5401 and MsgW:1016. It is true until the entry lands or fails.
- `ReturnFocus` has to say when its script has finished, so that the entry can be reported. Today it returns nothing. The page posts a message for it, as described under `Enter`.

### What earlier fixes to opening must keep

The director changes who asks for a message to be opened, and when. How the page itself is opened stays as it is: `MessageBodyFocus.FocusScript`, its order with the host's focus step, and the readiness checks. They came out of these fixes, chosen by listening. Their tests stay as they are, and the script stays in one place.

- **#786:** no role or label on the body. With either one, Ctrl+A copies only the first paragraph.
- **#798:** focus goes to the first text, then to the body. Otherwise opening stops on the title.
- **#975:** focus goes in only once this render's own page has loaded. Pictures load lazily, so they don't hold it up.
- **#1246:** Tab and Shift+Tab at the edges of the message.
- **#1252:** Shift+Tab back into a message says its last link once.

### Timers

Nothing new is added.

- The 50 ms step in `ReturnScript` stays. #1527 measured about half of returns silent without it, and found no signal to use instead.
- The open loop's limits stay, as limits on failure.
- `FirstEntry` waits for the browser's own answer, about 20 to 60 ms. It gives the browser's window and then its page a second each to answer, as a limit on failure. A key or a click that goes elsewhere meanwhile ends the entry, as at any other time. A key pressed in the message itself does not, and the entry then goes on to the first text.
- The 600 ms second entry and the accessibility probe from #1413 are dropped. With the probe satisfied, NVDA still read nothing, 0 times of 5.

### The eight places where two mechanisms decide

| Mechanism | In the prototype |
|---|---|
| 1. Escape: MW:2875, 2883 and page relay 4851 | One `LeaveMessage()`. It does nothing if the message is already closed. In Tab mode it shows the list and keeps the tab. In Reading pane mode it closes the message |
| 2. Menu or toolbar: MW:2502, 2508, 3240; MsgW:976 | A menu is an overlay, opened and closed by name, and so is a toolbar button's menu. The toolbar itself is a pane, and leaving it for the window asks for a plain Return. The synchronous return at 3240 must stay synchronous, because the chosen command reads focus next |
| 3. Message window closed: MW:8158-8199 | One Return, to the row the window was opened from. `ReturnToOpener` is attached to the window (finding 18) |
| 4. Activation: MW:5685, MsgW:962 | Asks the director. `_paletteRestoresFocus`, `_checkFocusOnActivation` and `_focusGoesToMovedMessage` stop deciding focus. `_paletteRestoresFocus` also times speech (MW:6775-6790), so it stays for that |
| 5. List refill: MW:585-785, six "land on" methods | The director is asked for the row, or the refill leaves focus alone. In `MainWindow.ListRows.cs` |
| 6. Going to the list: MW:5607, 5776, 7844, 7852 | One request, `GoToMessageList`. The move before rows are removed (#667) is still made at once, through `MoveNow` |
| 7. Folder tree: MW:3292 | Waits for #1219 |
| 8. F6: MW:6160-6225, MsgW:1056 and `_f6FocusStop` | `FocusRing` |

Tab changes ask for a Move at the key press.

**Ctrl+F4** is Windows' Close Document key. It closes the tab or message that Ctrl+W closes, from the page too, as it closes a message window. A command the user has given that key comes first.

### Announcements

The announcement system doesn't change. The prototype must say less than build 5, and adds nothing that isn't in this list.

**Added, or newly audible:**

| Text | Category | What would be missed without it |
|---|---|---|
| "No more messages." (Alt+Left or Alt+Right at an end, message window) | Result | Whether the key worked. Focus doesn't move |
| "No message is open." (Ctrl+4) | Result | The same |
| "The message is still loading.": new. A message command in a message window with none on show yet, or a second one in the main window when a tab's message has covered the list and its page has not come, or when the message it would act on has gone since a change of tab | Result | Why the command did nothing |
| "No message is selected.": existing text, new here. The same as the row above, with nothing loading | Result | The same |
| "1 message deleted.", "1 message archived." and "1 message moved to {folder}.": existing text, said once when the next row is not read. The user is somewhere else by then, a message covers the list, or the calendar is on show. Silent as before when the next row is read, and while another window is active | MessageAction | That it finished |
| "No message is open.": new for the message commands in a message window whose message did not load | Result | The same |
| Main window load failure (VM:7015): existing text, Status becomes Result | Result | Why nothing opened, with Status turned off |
| "Message loaded.": now in a message window too, under the same conditions as in the main window (see below) | Status | That the message changed while the user was in the toolbar or the header fields |
| Message window load failure (MsgW:611): new there, with the main window's text ("Failed to load message: …" or "This message is not available offline."). Focus goes to Subject | Result | That the window is empty because of an error |
| "The message view stopped working. To show the message again, choose Show Message Again in the command palette.": new, in a message window | Result | Why the message has gone, and what to do |
| "The message can't be shown. QuickMail could not start its browser.": new | Result | Why the message has no text. Until now it was blank |
| "The message can't be shown. It is no longer in the list.": new. The message's row went while it was loading, and the user has gone on to another | Result | Why nothing opened. An IMAP server can already have marked it read |
| "The message view stopped working. Press Ctrl+4 to show the message again.": new. It names the key Focus Message has now, and leaves the second sentence out when it has none. The browser or the page was running and ended with a message on show. Like the one above, it waits until the user is back from another program | Result | Why the message has gone, and what to do |
| A load that timed out: the failure text above, where nothing was said | Result | Why nothing opened |

**Removed:**

- "Message body. {subject}" (MW:5196, MsgW:893).
- "Press Escape to return to message list." (MW:5197).
- "Message loaded." becomes Silent (VM:7001). The text stays in the status bar. It is still said, as Status, when a message arrives and focus isn't going into it, because the user has gone somewhere else since. Nothing else would tell them.
- "Status bar: …" (MW:5808).
- "Opened tab: …" (VM:1869). The message getting focus covers it.

**Kept as they are:**

- "Tab 1 of 2: …", because focus doesn't give the position.
- "Loading message…".
- The tab strip's Hint on arrival.
- "No attachments."
- "Search cleared."

Ordinary opening, F6 and moves between panes therefore say less. Only keys that can do nothing, and failures, say more.

**While focus is in the page:**

- "No more messages." goes through the existing `SayWhereFocusIs` (MW:6782, MsgW:1235). It writes to the page's live region, follows `WouldAnnounce`, and uses the window only if the page doesn't take the text.
- The other three are raised with focus outside the page, so the window's announcement is right. Load failures must check where focus is and use the same helper.

**Of the seven category problems in the rules:** the first four go in. Open Tabs' name, Assign Shortcut and `CLAUDE.md` wait, because none affects daily reading.

## 2. Scope

| Rule | In the prototype? |
|---|---|
| 6. Pane shows a message only on Enter | Already so. The Settings and guide text waits |
| 7. Escape | Yes |
| 8. Number keys | Yes, in the main window only. Ctrl+4 is a registered command, so it is in the palette and can be reassigned. Ctrl+5 to Ctrl+8 do nothing |
| 9. F6 | Yes, both windows |
| 10. Typed work | Waits. It is dialog work and doesn't depend on the director |
| 11. Keys that can't do anything | Only the two reading keys above |
| 12. Finished actions | Waits, for the same reason as 10 |
| 13. Arriving in a message | Yes |

Principles 1 to 5 apply to everything the prototype routes.

**Main window findings that go in:**

- 1 and 3 (#1556, #1554). Otherwise changing modes during the trial shows blank messages.
- 4, 6, 10, 13 to 16, 18, 21, 23, 26, 28 and 29.
- 11 mostly disappears, because Ctrl+number no longer picks tabs.
- 22 in part.
- 2. The invitation behind a calendar event opens as any message does, by the setting for opening messages.

**Waiting:**

- 5, 7, 8, 9, 17, 19, 20, 24, 27, the document findings, and all dialog findings.
- 24 matters if Report a Bug is used from a message during the trial.
- Shift+F10 (#1240).

## 3. How the rules are read

These points were open in the rules or conflicted with something, and are settled for the prototype.

- **Escape in the message list leaves an open message open.** It closes the message only from the message, its header fields or its attachments. In the search box it clears the search.
- **Escape elsewhere now reaches Close Search Results and Close Contact Mail Results** (MW:1737, 1763), even with a message open. That fits "one step back", but it is new. Not from the toolbar: Escape there goes back to where the user was, as it does with no results showing.
- **In Tab mode, Escape from the message shows the list and keeps the tab.** It is a documented exception to rule 4. So does Escape while the tab's message is loading, from the list or from nowhere, and the load is dropped.
- **In Reading pane mode, Escape while a message loads drops it** in the same way, and focus stays in the list. In the calendar that comes before Escape's own step to the folder tree. With nothing loading, Escape there is as it was.
- **Ctrl+3 in Tab mode** shows the list and keeps the tab.
- **Ctrl+4 while already in the message** does nothing, silently. Entering again would send some screen readers to the top. Having the page report its focus again, as a return to it does, was tried for 0.8.87 (#1571): NVDA kept the place 4 times in 4, and JAWS 9 in 19.
- **Ctrl+number stays out of message windows.** So showing a message again after its browser has stopped has no key there, only a palette command.
- **Escape in a message window's toolbar** does nothing. It closed the window. It still does from the message, the header fields, and from nowhere, as while the first message loads.
- **Closing a message window** returns to the row it was opened from, as today, even after Alt+Right.
- **"The same place in the text" (rule 3) can't be promised.** #1527 measured NVDA keeping the line in 63 of 64 returns, and JAWS in 14 of 61. Changing tabs renders the page again, so the place is lost there. The page can keep a focused link, not a screen reader's own reading position.
- **"Nowhere" (rule 2) needs its own check.** WPF reports nothing focused while the page has focus, so it must be tested against the browser's window.
- **The search bar is part of the list area** and is hidden with it when a message tab fills the pane. It is an F6 stop only while both the search and the list are showing.

## 4. Branches

All five of the held focus fixes are already in the base, so there is nothing to merge.

| Branch | Use |
|---|---|
| return-to-message-1408 | Build on it. `ReturnFocus` is the director's Return |
| message-window-silent-1481 | Keep `KeptBrowser` as it is |
| tab-close-focus-1489 | Keep the behavior and tests. Its version flags go in a full rebuild |
| menu-return-to-message-1473 | Keep. Only its last step goes through the director |
| list-first-row-1470 | Keep. `ListRowFocus` is how rows are entered |

From #1413, take only which keys count (`FocusIntent`), its tests and the input hooks. Its tickets aren't needed: the director ends a request when the key or click happens.

## 5. Build steps

Real-key tests join the existing input suites, which run in CI or a VM.

1. **Pure rules.** `Pane`, `FocusRing`, `EscapeRule`, `FocusIntent`.
   *Tests:* tables for every pane, both directions, all three modes, with and without a message, search and tabs. Unknown places too.
2. **Director with a fake surface.**
   *Tests:*
   - superseding, and holding while inactive
   - merging, and Move beating Return
   - leaving QuickMail, and changing between its windows
   - a request completing only once
   - menus and the palette during a load and during an entry
   - an entry that lands, fails, is interrupted, or is reported too late
   - every way a render can end
   - a click that activates the window
3. **Speech recorder.** It collects text and category from `AccessibilityHelper.AnnouncementObserver`, and watches the page's live region, which the observer doesn't see.
   *Tests:* it catches one of each. Today's announcements for the ordinary moves are recorded as the baseline. Category tests must restore the switches, because `AnnouncementSwitchGuard` checks them.
4. **Main window F6 and number keys.** Includes the page relays, Ctrl+4 and removing "Status bar: …".
   *Tests:*
   - real F6 and Shift+F6 all the way around, and from Date, an attachment and Clear search
   - each number key with the tab strip showing, and in the calendar
   - no announcement on any of these
   - "No message is open." once as Result, and not at all with Results off
5. **Escape.**
   *Tests:*
   - from every pane, in Reading pane and Tab modes
   - an open menu or link menu still gets its own Escape
   - pressing it twice does nothing extra
6. **Opening.** Move asked for at Enter, every render reported, one body entry reported as landed or failed, added words removed, load failures as Result.
   *Tests:*
   - Alt alone during a slow load, then Escape: the menu keeps focus, and the message has it afterwards
   - Escape during a slow load, and as the page is being entered
   - a theme change during a load, and while reading
   - Ctrl+4 during a slow load, and again when that load fails
   - leaving QuickMail during a slow load and coming back
   - Down, F6 or Ctrl+3 during a slow load leaves focus where the user went
   - an ordinary open raises nothing but "Loading message…"
   - a load failure is heard with Status off, and silent with Results off
   - replace the two tests that count the old label (`TabCloseInputTests.cs`:558, 610)
7. **Browser start on first need (#1554, #1556).** Rendering awaits one shared start task. `_webViewReady` is set before the page's handlers are attached (MW:4770), so it can't be that signal.
   *Tests:* Window to Reading pane and to Tab without a restart; Move to Main Window; two opens at once start one browser.
8. **Returns.** Activation, menu, palette and a closed message window.
   *Tests:*
   - existing `MessageReturnInputTests`, `MouseClickInputTests` and `TabCloseInputTests`
   - exactly one body entry for each return
   - a palette command that moves focus wins, also when the palette was opened from a menu
   - a click on a folder that activates the window does what it does at any other time (the folder opens, and focus goes to its list), and one on an empty part goes back to the message
   - Alt and a letter that no menu has, and then Ctrl+2 still works
   - nothing announced
9. **Message window.** Ring, opening, returns, and Alt+Left and Alt+Right at the ends.
   *Tests:*
   - F6 after Tab and after Alt+A
   - "No more messages." once, as Result, in the page
   - not at all with Results off
   - the unavailable menu item stays silent
10. **VM comparison with build 5,** with JAWS and NVDA and HTML mail, reading proved by pressing Down.
    - Opening, second message, Alt+Tab, menu, palette, reply, Ctrl+Tab and Ctrl+W, at least 15 tries each for tab changes.
    - Count the announcements QuickMail makes in both builds. The prototype must have fewer.
    - Check that every "unowned" focus change in the log is explained.

Steps 4 to 9 all edit the same two windows, so they are done in order.

## 6. Risks, and what only a person can judge

**Risks**

- **The first message will be quieter with NVDA when it is not read.** Today "Message body" and "Message loaded." are at least heard. After rule 13 there may be nothing at all. `FirstEntry` makes that rare in the reading pane, and not in message windows. This is the trade to judge first.
- **JAWS after a tab change:** one entry may help (*inferred*), but the cause isn't known, so there is no claim.
- **Menu timing** is the most fragile part. An early return sends the menu's Escape to the page, which closes the message.
- **The status bar line** was added for screen readers with slow updates. Step 10 must show that JAWS and NVDA read the bar without it.
- **Focus calls outside the director** remain in the other windows. In the main window and message windows, the ones left are on the lists in `FocusStopTest`.

**To judge by using it**

- Is silence on arrival right, including on that first message?
- Is one more F6 stop worth it, and is Subject the right landing?
- Does Escape doing nothing in the toolbar, tree and status bar feel right or broken?
- Is Ctrl+number for tabs missed, or "Opened tab"?
