# Focus rules, and how other programs compare

Issue #1555. Rules 6 to 13 were agreed on 2026-12-28. Rules 1 to 5 are the principles behind them.

The findings are in `focus-map-main-window.md` ("main") and `focus-map-dialogs.md` ("dialogs"). Many of them come from reading the code and are still being checked in the running app.

## What other programs do

These points come from published pages. "Not stated" means the pages don't say, not that the program doesn't do it.

| Question | Classic Outlook | New Outlook | Thunderbird | Windows guidance | QuickMail now |
|---|---|---|---|---|---|
| Moving between parts | F6 and Shift+F6: message list, status bar, ribbon tabs, navigation bar, folder pane [2]. The shortcut page also lists the reading pane as a stop [1] | F6: ribbon tabs, left rail, navigation pane, message list [2] | F6: folder pane, message list, message pane, Spaces toolbar [4] | F6 moves between panes or important sections. Shift+F6 goes backward [5] | F6 through up to eight stops. Header fields aren't one |
| Ctrl+number | Mail, Calendar and so on [1] | Same [1] | Not checked | Not stated | Goes to a pane, or to a tab when the tab strip shows |
| Key straight to the message | Not stated | Not stated | Not stated | Not stated | None |
| Enter on a message | Opens it. In its own window, focus is at the start of the body [2] | Opens it in the content pane when the reading pane is off [3] | Not stated | Not stated | Opens it, focus at the start of the body |
| Escape while reading | Closes the message, back to the message list [2] | Same [3] | Not stated | In the newer guide, Escape only cancels temporary UI [5]. In the older one, it cancels or closes the window [6] | Closes the message. In Tab mode the tab stays |
| Escape in search | Clears the results [3] | Cancels the search [1] | Not stated | Not stated | Clears the search, but closes the message instead if one is open |
| Where a dialog starts | Not stated | Not stated | Not stated | The control people are most likely to use first [6] | 13 different ways |
| Where focus goes when a window closes | The message list, after a message [2] | The message list, after a message [3] | Not stated | Not stated | 13 different ways |

The pages don't say whether arrowing through the list changes the reading pane, where focus goes after a delete, or what happens to focus when the reading pane is turned on.

Sources:

1. [Keyboard shortcuts for Outlook](https://support.microsoft.com/en-us/office/keyboard-shortcuts-for-outlook-3cdeb221-7ae5-4c1d-8c1d-9e63216c1efd)
2. [Use a screen reader to explore and navigate Outlook Mail](https://support.microsoft.com/en-us/accessibility/outlook/use-a-screen-reader-to-explore-and-navigate-outlook-mail). The page doesn't label where its classic Outlook part starts, so that split is a reading of it.
3. [Basic tasks using a screen reader with email in Outlook](https://support.microsoft.com/en-us/office/basic-tasks-using-a-screen-reader-with-email-in-outlook-3fe74ea4-b512-490f-bb42-95fdeb722b9e)
4. [Thunderbird keyboard shortcuts](https://support.mozilla.org/en-US/kb/keyboard-shortcuts-thunderbird). Read from a search summary only; the page itself didn't load.
5. [Keyboard interactions, Windows apps](https://learn.microsoft.com/en-us/windows/apps/design/input/keyboard-interactions)
6. [Keyboard, Win32 guide](https://learn.microsoft.com/en-us/windows/win32/uxguide/inter-keyboard). Written for Windows 7.

## The rules

### Rules that hold everywhere

1. **Focus moves only because of something the user did.** New mail, a refresh or a slow load never moves it. If the user has moved on before a load finishes, focus stays where they are.
2. **Focus is always on something.** It is never on an empty window, a hidden control or a button that has just become unavailable.
3. **Closing anything goes back to where the user was,** however it was opened: key, menu, toolbar or palette. For a message, that means the same place in the text. If that place is gone, focus goes to the nearest row, then to the list.
4. **The same key does the same thing in every mode.** Where a mode has to differ, the user guide says so.
5. **The control that gets focus does the talking.** Opening a menu, moving to a list or landing on a row is already read, so QuickMail says nothing. It adds speech only when the user would otherwise not know what happened, and says it once. When in doubt, it says nothing.

### Rules for particular keys and places

6. **When the reading pane shows a message.** **Agreed 2026-12-28:** only when a message is opened with Enter, as now. Settings and the user guide say so plainly. (main 5, 30, 32)
7. **Escape goes back one step from where you are.** **Agreed 2026-12-28:** Escape closes the message only from the message, its header fields or its attachments. In the search box it clears the search. In the folder tree, account list, toolbar and status bar it leaves the message open. (main 13)
8. **Number keys for panes.** **Agreed 2026-12-28:** Ctrl+1 accounts, Ctrl+2 folders, Ctrl+3 message list, Ctrl+4 message, Ctrl+9 status bar, always. Tabs are reached with Ctrl+Tab, the tab strip and the tab list. (main 6, 10, 11, 22, 31)
9. **F6 stops.** **Agreed 2026-12-28:** F6 goes to the next part from wherever focus is, and the header fields are a stop just before the message, in the main window and in message windows. (main 6, 14, 15, 33)
10. **Escape with typed work.** **Agreed 2026-12-28:** a window with unsaved typing asks whether to save, discard or keep editing. If nothing has changed, it just closes. If only one item is being edited, Escape leaves the edit first. (dialogs 17, 20)
11. **A key that can't do anything,** such as next message at the last one. **Agreed 2026-12-28:** QuickMail says why in a few words, for its own commands. Arrow keys at the end of a list stay as Windows has them. Unavailable menu items stay silent, as in Windows. (main 21, 22; dialogs 18, 33)
12. **Finished actions that say nothing,** such as saving to the address book. **Agreed 2026-12-28:** QuickMail says the result once, when moving focus doesn't already make it clear. (main 20, 22; dialogs 29 to 35)
13. **Arriving in a message.** **Agreed 2026-12-28:** QuickMail adds nothing, and the screen reader reads the message. The Escape hint goes in the user guide. (main 16, 25, 28)

## Which announcement category each rule uses

Everything QuickMail says itself goes through `AccessibilityHelper.Announce` with a category, so the choices in Settings, General, Screen Reader Announcements decide whether it is spoken. That system stays as it is. The redesign uses it and doesn't add to it.

First ask whether focus or the control already tells the user. In most cases it does, and there is no announcement. A new announcement needs a reason: what the user would miss without it.

| What is said | Category |
|---|---|
| Why a key did nothing (rule 11): "No more messages", "Enter a folder name", "No attachments." | Result |
| A finished action that focus doesn't show (rule 12): "Saved to address book", "Moved up" when the row keeps focus, other tabs closed while reading | Result |
| A finished action that focus does show: the next row after a delete or after closing a tab in Open Tabs, a window that opens, a choice made in Settings | Nothing |
| Delete, archive or move finished | MessageAction. Silent when the next row being read already makes it clear |
| Any failure, including a failed delete or a message that won't load | Result, so it is heard with Status or MessageAction turned off |
| Loading, syncing, connecting | Status |
| How to use the place focus has landed | Hint, said on arrival only, never in a control's name |
| Status bar text the user already has another way | Silent |

- `force` is only for turning announcements themselves on or off.
- While focus is in the message page, announcements raised on the window can be lost. The page's own live region has to be used there, and it must follow the same settings (`WouldAnnounce`).

What doesn't follow this today, from reading the code:

- **A message that fails to load in the main window** is plain status text, so it goes out as Status. With Status turned off, nothing is said (`MainViewModel.cs`:7015). It should be Result. In a message window it is only logged.
- **"Message loaded."** is Status, though the message itself tells the user (`MainViewModel.cs`:7001). It should be Silent.
- **"Message body. {subject}"** is Result, but it describes where focus is, which the page already reports (`MainWindow.xaml.cs`:5196). Rule 13 removes it.
- **"Status bar: ..."** is Result, and repeats what the status bar reports on focus (`MainWindow.xaml.cs`:5808). It should go.
- **Open Tabs** has its instructions in the list's name (`TabListWindow.xaml`:46). They should be a Hint.
- **Assign Shortcut** announces with no category (`KeyCaptureDialog.xaml.cs`:109). It should name one.
- **`CLAUDE.md`** lists only Hint, Status and Result. MessageAction and Silent are missing.

## How the rules get built

One piece of code decides where focus goes, starting from the coordinator in draft #1413. It covers only the message body today. It needs to cover panes, tabs, menus and dialogs too. A prototype comes first, and nothing is rebuilt until that has been tried.
