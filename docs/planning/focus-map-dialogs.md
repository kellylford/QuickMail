# Focus map, part 2: windows and dialogs

First step of #1555. Part 1, `focus-map-main-window.md`, covers the main window and the message window. This part covers every other window.

This is an examination. It changes no code and proposes no fixes.

**How it was made.** By reading the code on this branch: 0.8.85 plus the fixes held for 0.8.86. Nothing was run. Two labels mark what reading can't settle:

- **Inferred**: worked out from how WPF or Windows normally behaves, not stated in the code.
- **Walk**: needs real keys in a VM before it is relied on.

File names without a folder are in `QuickMail/Views`. "cs" means the window's `.xaml.cs` file. Line numbers are for this branch.

**Scope.** 46 windows. `TutorialOverlay` is a control inside the main window, so it isn't counted. Message boxes, Windows file and folder dialogs, and the Print dialog aren't rows either; [System boxes](#system-boxes) covers them.

## Where focus goes on closing

The table uses these codes. The main window adds a rule of its own under all of them. Each time it is activated, if the message list was the last pane with focus, it puts focus on the list; if the message body was, it puts focus back in the message (`MainWindow.xaml.cs`, `OnActivated`; `Helpers/ActivationFocusPolicy.cs`). A message window does the same for its body only (`MessageWindow.xaml.cs:962`). So a window that does nothing on closing often looks right from the list or the message, and not from anywhere else.

| Code | What the code does on closing | From the message list | From the message body | From a message window | From another dialog |
|---|---|---|---|---|---|
| **W** | Nothing of its own. A modal window closes and WPF restores the owner's focused control. Opened through `SafeModal`, focus is parked out of the body first and put back after. | The row | The message | The message, when that window owns the dialog | The control that opened it |
| **L** | The opener calls `FocusActiveMessagePanel` after the dialog. | The list | The list, or the message on show (part 1) | Not opened from there | Not opened from there |
| **F** | `FocusReturnAfterWindow` (`MainWindow.xaml.cs:7775`), new since 0.8.85: what had focus, else the list; for someone reading, the message. | The row | The message | Rules only; see its row | Not opened from there |
| **P** | The opener's Closed handler focuses what had focus when the window opened, if anything did. | The row | Nothing explicit: WPF reported no focus. The main window's own rule puts focus back. | Not opened from there | Not opened from there |
| **T** | The same as P, but the window holds the target (`SetFocusRestoreTarget`) and focuses it in `OnClosed`. | The row | As P | Not opened from there | Not opened from there |
| **X** | The opener names a fixed place to land. | See the row | See the row | See the row | See the row |
| **O** | The place depends on the outcome. | See the row | See the row | See the row | See the row |
| **N** | Nothing. The window is modeless and nobody handles its closing. | The list, by the main window's rule | The message, by the same rule | The message, by that window's rule | Not opened from there |

For P, T and F, "what had focus" is read when the command runs. After a choice from the menu bar that may be the menu item, which is gone by the time the window closes. See finding 1.

## The table

Access keys are listed where they matter to getting around. "Palette" means the window has its own command palette (Ctrl+Shift+P). "All ways" means Escape, its Close or Cancel button, and Alt+F4.

### Compose and the windows it opens

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Compose** | Ctrl+N, Reply, Reply All, Forward, a draft, a template, an email link; from the main window, a message window, another compose window, the address book | Modeless, no owner | To, when To is empty; otherwise the body, at the top (cs:192-222) | Addresses already in a field, on reaching it | From, To, Cc, Bcc, Subject, Add Files, attachments, body, then the bottom row. F6: header, toolbar (HTML only), body, bottom row. Alt+U, M, Y, A. Palette. | Escape unless a menu, drop-down or suggestions are open (cs:906); buttons; Alt+F4. Asks "Save Draft?" when there is something unsaved. | `ReturnToOpener` (`MainWindow.xaml.cs:1021`): activates the window it was opened from, or the main window if that has gone. The window then places focus by its own rule. |
| **Insert Link** | Ctrl+K in the body, Ctrl+L, Insert menu, toolbar | Modal, compose | Web address box (cs:23) | Nothing extra | Address, display text, OK, Cancel. No F6 or palette. | All ways | X: the editor (`ComposeWindow.xaml.cs:2912`) |
| **Formatting** | Ctrl+Shift+T, Format menu | Modal, compose | First row, own code (cs:22-27) | Nothing extra | List, Close | All ways, and Enter | X: the editor (`ComposeWindow.xaml.cs:3053`) |
| **Spelling** | F7, Tools menu | Modeless, compose | First suggestion's row, or the Change to box when there are none (cs:63-78) | "Not in dictionary" and the word, a Result | Context, suggestions, Change to, buttons, most with access keys. F6: context, input, buttons. Palette. | All ways | O: a finished check shows a box, then the editor or Subject, whichever was checked last (`ComposeWindow.xaml.cs:1806-1822`) |
| **Image Description** | Ctrl+Shift+I after choosing a file, a pasted picture, Alt+Enter on a picture | Modeless, compose | Description box (cs:55-59) | Nothing extra | Description, Decorative, Shrink, Remove, OK, Cancel. No F6 or palette. | All ways | X: the editor when cancelled or when changing a picture. A new picture goes through `PlaceImageAsync`. |
| **Insert Template** | Palette, File menu | Modal, compose | Search box, after the templates load (cs:21-25) | The match count, a Result, each time the list changes | Search, list, Insert, Cancel | Escape clears the search first; from the list it goes back to the search. Buttons; Alt+F4. | W: no code after it closes |
| **Preview** | F8, View menu | Modeless, compose | The page's first text, by WebView2 calls and a script (cs:226-271) | Nothing extra | The page only. F6 stays in the page. Palette. | Escape, Ctrl+W, Shift+Tab from the first link, F8 in compose, Alt+F4 | X: activates compose (cs:355), then the editor (`ComposeWindow.xaml.cs:1736`) |

### Contacts

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Address Book** | Ctrl+Shift+B or Tools menu, in the main window and in compose | Modal; the window it was opened from | Search box, after contacts and sent-to addresses load (cs:63-65) | Nothing extra | Three tabs: Contacts, Groups, People I've Sent To. Ctrl+G, Ctrl+Shift+N, Ctrl+Shift+M, F2, Alt+T, C, B. No F6. Palette. | Escape leaves a group name, then a contact edit, then closes; button; Alt+F4 | W. O after Find Mail: the message list. |
| **Group Manager** | Address Book: Ctrl+Shift+M or Manage | Modal, Address Book | First group's row, after loading (cs:35-37) | Nothing extra | Groups, buttons, name box, members, candidate search, candidates, Close. No F6 or palette. | Escape leaves a rename first; button; Alt+F4 | W, while the Address Book reloads all its contacts (`AddressBookWindow.xaml.cs:304-307`) |
| **Add to Address Book** (Grab Addresses) | Ctrl+Shift+G or Message menu, in the main window and a message window | Modeless; the window it was opened from | First address's check box (cs:26) | Nothing extra | Addresses (one stop), Add to group, group, new name, Save, Cancel. No F6 or palette. | Escape unless the drop-down is open; buttons; Alt+F4 | N (`MainWindow.xaml.cs:8107`, `9808`) |

### Folders, views, flags and searches

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Folder picker** (Go to Folder, Search Folders, Move, Copy, startup folder, rule folder) | View menu, Ctrl+Shift+Y, Message menu, folder context menu, Settings, the rule editor | Modal; the window it was opened from | List form: the current folder's row (cs:197-203). Tree form: the opening folder's node (cs:236-278). | Nothing extra | Search box, list or tree, buttons. / goes to the search. F2 renames. Alt+N, O, C work but aren't exposed as access keys. No F6 or palette. | Escape clears a search or closes the rename box first; buttons; Alt+F4, refused while renaming, which it says | W when cancelled. Go to Folder: the message list. Move and Copy: part 1. |
| **New Folder** | Folder menu, folder context menu, the folder picker | Modal; the window it was opened from | Name box (cs:27) | Nothing extra | Name, OK, Cancel | All ways | W |
| **Rename Folder** | F2 in the tree, Folder menu | Modeless, no owner | Name box, text selected (cs:52, 69-74) | Nothing extra | Name, buttons. F6 goes between the name and Rename. Palette. | All ways; refused while renaming, which it says | O: activates the main window, then the renamed folder in the tree, else what had focus (`MainWindow.xaml.cs:8741-8776`) |
| **View Manager**, and **Save View** | View menu, Views | Modal, no owner, handled by hand (`MainWindow.xaml.cs:10170-10216`) | Manage: first view's row (cs:78). Save View: name box (cs:113-123). | Nothing extra | Views, details, buttons with access keys. No F6 or palette. | Escape always closes the whole window; button; Alt+F4 | W. Apply View and deleting the view on show then change the main window. |
| **Advanced Search** | Ctrl+/, View menu, Change Search | Modeless, main | Words box (cs:44) | Nothing extra | Fields, Look in, accounts, buttons. F6: the same four. Many access keys. Palette. | Escape unless a drop-down is open; button; Alt+F4; all refused silently while searching (cs:195-199) | O: results go to the list with a count; otherwise what had focus, unless that was a menu item or the folder changed, then the list (`MainWindow.xaml.cs:9584-9618`) |
| **Select Flag** | Ctrl+Shift+K | Modal, main | First flag's row, after loading (cs:32-42) | Nothing extra | Flags, Clear Flag, Cancel. F6: the same three. Palette. | All ways, Enter on a flag | F |
| **Flag Manager** | Main palette, Manage Flags | Modal, main | First flag's row, after loading (cs:31-37) | Nothing extra | Toolbar, flags, name and color panel, Close. F6: toolbar, flags, panel. No access keys. Palette. | Escape leaves a rename first; button; Alt+F4 | F |
| **Watched Conversations** | Tools menu, palette | Modeless, main | Selected row, own code; the list itself if the row isn't made yet (cs:54, 219-233) | "Renaming changes the label only…", a Hint | List, rename panel, buttons. Alt+G, R, S, C work but aren't exposed. F6: the same. Palette. | Escape leaves a rename first; button; Alt+F4 | F. Go to Conversation: the watched folder. |
| **Message List Fields** | View menu, palette | Modeless, main | First field's row (cs:47-55) | How to reorder, a Hint | Row type, fields, options, preview, buttons. F6: the same five. Palette. | Escape unless a drop-down is open; button; Alt+F4 | F |
| **Open Tabs** | Ctrl+Shift+` | Modal, main | Active tab's row (cs:20-23) | Nothing extra; the list's name includes instructions | The list only. No F6 or palette. | Escape; Enter goes to a tab; closes itself after the last tab | O: the tab now active, by code of its own (`MainWindow.xaml.cs:7868-7900`) |

### Rules

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Rules Manager** | Ctrl+Shift+L, Tools menu, Ctrl+Shift+T, status bar; main and message windows | Modeless, no owner | After loading: the Account list with several accounts, else the first rule (cs:63-70, 119-130) | The rule count, a Status | Account, rules, detail, buttons. F6: account, rules, detail, status text. No access keys. Ctrl+N. Palette. | Escape unless the drop-down is open; button; Alt+F4 | F, or the message window it was opened from (`MainWindow.xaml.cs:10409-10440`) |
| **Rule editor** | New, Edit, or a rule from a message | Modeless, Rules Manager | Name box (cs:60-64) | Nothing extra | Every field, Save, Cancel. No F6, palette or access keys. | Escape unless a drop-down is open; buttons; Alt+F4. Changes are dropped without asking. | X: activates the Rules Manager (cs:136); after a save, the saved rule's row |

### Calendar

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Appointment editor** | N or E in the calendar, toolbar | Modeless, main | Title, text selected (cs:56-68) | Instructions, a long Hint; for a repeating event, the choice to make first | Change (repeating only) comes before Title. F6: title, start date, invite, notes, Save. Ctrl+Enter. Palette. | Escape unless a drop-down or suggestions are open; buttons; Alt+F4. Changes are dropped without asking. | X: the calendar list (`MainWindow.xaml.cs:3851`) |
| **Go to Date** | Ctrl+G, toolbar | Modeless, main | Date field (cs:33-40) | Instructions, a Hint | Date, Go, Cancel. F6: date and Go. Palette. | All ways | X: the calendar list (`MainWindow.xaml.cs:3882`) |

### Accounts

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Manage Accounts** | File menu, toolbar, palette, an account's Account Settings | Modal, main | Selected account's row, or New with no accounts (cs:210-239) | Field help as you reach each field | Accounts, buttons, the account's settings. No F6 or palette. | Escape asks about unsaved changes; buttons; Alt+F4 | W. O after Done in Add Account: the new account's row. |
| **Add Account** | New, or by itself on first run | Modal, Manage Accounts or main | Provider list (cs:332-337). At the end, Done. | First run on a new install: a Hint about Import Settings | Fields, Advanced settings, buttons. No F6 or palette. | All ways | W, or O: Done lands on the new account; cancelled with no accounts lands on the Accounts toolbar button, and says so |
| **Add shared mailbox** | Manage Accounts | Modeless, Manage Accounts | Address box (cs:34-37) | A Hint for Microsoft 365 accounts | Address, buttons. No F6 or palette. | Escape unless a drop-down is open; buttons; Alt+F4 | X: the button that opened it (`AccountManagerDialog.xaml.cs:93-100`) |
| **Grant admin consent** | Help menu, palette | Modeless, main | **Nothing** (cs:44-82) | The status text, a Hint | The web page, Close. No F6 or palette. | Escape only while focus is outside the page (cs:131-137); button; Alt+F4 | P |

### Settings and what it opens

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Settings** | Ctrl+comma, File menu | Modal, main | Preview lines, the first field on General, not the tab (cs:241-244) | Nothing extra | Tab headers, the page's fields, Save, Cancel. No F6 or palette. | All ways. Escape drops changes without asking. | W, plus a check for lost focus after Save (`MainWindow.xaml.cs:9740`) |
| **Assign Shortcut** | Set Shortcut in Settings and in View Manager | Modal; the window it was opened from | **An unnamed grid** (cs:38-39; xaml:21) | Nothing; the instruction is text only | While listening, Cancel is in the Tab order. Then OK, Change, Cancel. | All ways | W |
| **Sound Scheme Gallery** | Settings, Sounds | Modal, Settings | The list itself, then the first row once loaded, or Reload if empty (cs:34-42) | Loading and results | List, details, buttons. F6: the same three. Palette. | All ways | X: Browse, or the selected event after adding a scheme (`SettingsDialog.xaml.cs:135-154`) |
| **Sound scheme name** (New, Copy, Rename) | Settings, Sounds | Modeless, Settings | Name box (cs:26-30) | Nothing extra | Name, OK, Cancel | All ways | O: activates Settings, then the button that opened it, or a named place after OK (`SettingsDialog.xaml.cs:199-232`) |
| **Update Sound Scheme** | Settings, Sounds, for older schemes | Modal, Settings | First choice (cs:23) | The question, as the button's help text | Three buttons | All ways | W |
| **Theme Manager** | View menu, palette | Modeless, main | The list itself, then the selected row (cs:85-104) | "Press Tab for actions", a Hint | Themes, buttons, name panel, description. F6 skips the name panel. Palette. | Escape leaves a name first; button; Alt+F4 | P |
| **Export Settings** | File menu, palette | Modeless, main | First category's check box (cs:31) | Nothing extra | Categories, summary, buttons. F6: the same three. Palette. | Escape, ignored silently while exporting (cs:78); button; Alt+F4 | T |
| **Import Settings** | File menu, Add Account | Modeless, main | Summary text (cs:36) | Nothing extra | Summary, items, accounts, buttons. F6: the same. Palette. | All ways | T. Backing out of the new-install offer reopens Add Account. |
| **Settings Imported** | By itself after an import | Modeless, main | Report text (cs:35) | Nothing extra | Report, accounts, buttons. F6: the same. Palette. | All ways | T |

### Everything else

| Window | Opens from | Modal, owner | Starts on, and how | Said on opening | Tab stops, F6, keys | Closes by | Return |
|---|---|---|---|---|---|---|---|
| **Command Palette** | Ctrl+Shift+P in 23 windows, Tools menu | Modal; modeless when opened from a message body or the preview | Filter box, which keeps focus throughout (cs:182-185) | Nothing extra, on purpose | The filter box only. Tab does nothing. | Escape clears the filter first; Alt+F4; the modeless form also closes when another window becomes active | Each opener has its own code, or none. See finding 6. |
| **Properties** | Alt+Enter on a message, folder, group, attachment or contact | Modal; the window it was opened from | First row, own code (cs:133-163) | "Press Enter or Ctrl+C to copy the selected row.", a Hint | List, buttons with access keys. No F6 or palette. | All ways | W |
| **Include Attachments** | Forward, when the message has attachments | Modal; the window Forward was pressed in | First attachment, by `MoveFocus` (`ForwardAttachmentDialogWindow.xaml.cs`, constructor) | Nothing extra | Attachments, Forward, Cancel. F6: list and Forward. Alt+Enter for properties. | All ways | W, then compose opens |
| **Connection Diagnostics** | Help menu, palette, when switched on | Modeless, main | First account's row (cs:70) | A Hint on first reaching the list | Accounts, filter, events, buttons. F6: accounts, events, buttons, each announced. Palette. | Escape unless the drop-down is open; button; Alt+F4 | T |
| **Report a Bug** | Help menu, palette | Modeless, main | Summary box (cs:38) | A notice, as the box's help text | Four fields, preview, buttons. F6: summary and preview only. Ctrl+Enter. Palette. | All ways. A typed report is dropped without asking. | P |
| **Sound Tutorial** | Help menu, palette | Modeless, main | Selected row, once everything else has settled (cs:32-60) | What the window is for, a Hint | List, Close. F6: the same. Palette. | All ways | P |
| **About** | Help menu, palette | Modal, main | License link (cs:20) | Nothing extra | Link, Close. The version and contributors aren't stops. | All ways | W |
| **QuickMail Update** | Help menu, or by itself | Modal, main | Restart (cs:31) | Nothing extra | Restart, Exit, What's new | All ways | L |
| **QuickMail Update Installed** | By itself after an update | Modal, main | Exit (cs:18) | Nothing extra | Exit, What's new | All ways | L |

### System boxes

About 65 calls show a message box or a Windows dialog, in 20 files. Most in the main window go through `SafeModal`. Those in dialogs call `MessageBox.Show` directly, which the code allows because those windows hold no message body. Three comments say Windows' file dialog gives focus back "only some of the time" (`SettingsDialog.xaml.cs:78`, `131`; `ServerRuleEditorWindow.xaml.cs:80`), and those callers place focus themselves.

## The mechanisms, counted

### Where focus starts: 13 ways

| Way | Count | Windows |
|---|---|---|
| Focus a fixed control on Loaded | 19 | About, Update, Update Installed, New Folder, Insert Link, Image Description, Sound scheme name, Update Sound Scheme, Add shared mailbox, Go to Date, Rename Folder, Advanced Search, Appointment editor, Import Settings, Settings Imported, Report a Bug, Rule editor, Add Account, Command Palette |
| `ListRowFocus.OpenOnRow`, the shared rule for lists | 7 | Open Tabs, Connection Diagnostics, View Manager, Flag Manager, Select Flag, Group Manager, Sound Scheme Gallery |
| Row-finding code written in the window | 7 | Properties, Formatting, Sound Tutorial, Theme Manager, Watched Conversations, Manage Accounts, Spelling |
| `FieldCheckList.FocusRow` | 3 | Add to Address Book, Export Settings, Message List Fields |
| Focus a fixed control only after data has loaded | 2 | Address Book, Insert Template |
| Depends on what is in the window, one of two | 1 | Rules Manager |
| Depends on the kind of message | 1 | Compose |
| List rule or tree node, by form | 1 | Folder picker |
| Fixed control, queued | 1 | Settings |
| `MoveFocus` to the first stop | 1 | Include Attachments |
| WebView2 calls and a script | 1 | Preview |
| A container | 1 | Assign Shortcut |
| **Nothing** | 1 | Grant admin consent |

So 18 windows open on a list row, by four different pieces of code. Save View, the second form of View Manager, starts on its name box.

### Where focus goes on closing: 13 ways

| Way | Count | Windows |
|---|---|---|
| **Nothing explicit**: WPF's own restore for a modal window (W) | 13 | About, New Folder, Properties, Include Attachments, Folder picker, Address Book, Group Manager, Assign Shortcut, Update Sound Scheme, Insert Template, Manage Accounts, Add Account, View Manager |
| The opener focuses a fixed place (X) | 8 | Appointment editor, Go to Date, Preview, Image Description, Insert Link, Formatting, Add shared mailbox, Sound Scheme Gallery |
| `FocusReturnAfterWindow` (F) | 5 | Select Flag, Flag Manager, Message List Fields, Watched Conversations, Rules Manager |
| Closed handler, what had focus (P) | 4 | Report a Bug, Grant admin consent, Sound Tutorial, Theme Manager |
| `SetFocusRestoreTarget` (T) | 4 | Connection Diagnostics, Export Settings, Import Settings, Settings Imported |
| By outcome, code of its own (O) | 4 | Advanced Search, Rename Folder, Sound scheme name, Spelling |
| The opener goes to the message panel (L) | 2 | Update, Update Installed |
| Tab code (O) | 1 | Open Tabs |
| `ReturnToOpener` | 1 | Compose |
| The window activates its owner | 1 | Rule editor |
| WPF, then a check for lost focus | 1 | Settings |
| Each opener has its own | 1 | Command Palette |
| **Nothing at all** (N) | 1 | Add to Address Book |

Each window is counted once, by its main way.

### Other counts

- 22 windows are modal and 23 are modeless. The Command Palette is both.
- 21 have F6. 25 don't, including Settings, Address Book, Manage Accounts, View Manager, Group Manager and the rule editor.
- 21 have their own command palette. 24 don't.
- `HostedWindowFocus` and `CommandOrigin` are used only by the main and message windows.

## Findings

Every finding comes from reading. Those marked **Walk** aren't confirmed.

### Return depends on how the window was opened

1. **Opening from the menu bar may lose the return point.** Eight openers record what has focus as the command runs: Report a Bug (`MainWindow.xaml.cs:6033`), Connection Diagnostics (`6049`), admin consent (`6093`), Theme Manager (`9771`), Export and Import Settings (`MainWindow.SettingsTransfer.cs:42`, `85`), the palette (`MainWindow.xaml.cs:2937`), and everything using `FocusReturnAfterWindow` (`7779`). Two others guard against that being the menu item. Sound Tutorial waits for the menu to close first (`6078-6081`). Advanced Search refuses a menu item as a return point (`9605`). Whether the item still has focus at that moment can't be settled by reading. **Walk.**
2. **From the message body, P and T windows record nothing.** WPF reports no focus there, so the return is left to the main window's rule. Flags, fields, watches and rules were moved to `FocusReturnAfterWindow` since 0.8.85; these eight weren't: Report a Bug, admin consent, Sound Tutorial, Theme Manager, Connection Diagnostics, Export Settings, Import Settings, Settings Imported. **Walk.**
3. **Add to Address Book has no return code at all** (`MainWindow.xaml.cs:8107`, `9808`). It relies on Windows activating the owner. From the reading pane's header fields or attachment list, no rule covers it. **Walk.**
4. **Three modeless windows return to their opener without activating it**: Add shared mailbox (`AccountManagerDialog.xaml.cs:99`), Advanced Search and Image Description. If Windows activates another window first, focus is set in a window that isn't in front. The preview and the rule editor activate their owners because this happened to them (`MarkdownPreviewWindow.xaml.cs:351-355`; `ServerRuleEditorWindow.xaml.cs:132-136`). **Walk.**
5. **Group Manager returns while the list behind it refills.** The Address Book starts a full reload as Group Manager closes (`AddressBookWindow.xaml.cs:304-307`), so a contact row that had focus can go just after focus returns to it. Related: #1509. **Walk.**
6. **The palette returns focus differently in each window.** 14 of the 21 windows restore focus themselves, and 7 don't: Connection Diagnostics (cs:207), Appointment editor (cs:99), Export Settings (cs:83), Go to Date (cs:64), Import Settings (cs:83), Rename Folder (cs:94), Settings Imported (cs:82). WPF probably covers those (inferred). In Message List Fields, Reset from the palette leaves the saved row detached, which its own comment says (cs:223-226). **Walk.**

### Windows that don't start somewhere useful

7. **Grant admin consent starts on nothing** (`AdminConsentWindow.xaml.cs:44-82`). Only a Hint is spoken, and Hints can be turned off. The page then loads with no focus placed in it.
8. **Assign Shortcut starts on an unnamed grid** (`KeyCaptureDialog.xaml.cs:38-39`; `xaml:21`). "Press your desired key combination" is plain text and isn't announced. The window's accessible name, "Assign keyboard shortcut dialog", also differs from its title, "Assign Shortcut". What is heard needs a **walk**.
9. **Five windows wait for data before placing focus**: Address Book (cs:63-65), Insert Template (cs:23-24), Rules Manager (cs:65-66), Flag Manager and Select Flag. The flag windows are quicker (inferred). Until then focus is on the window. If the user has moved meanwhile, Address Book, Insert Template and Rules pull focus back. Sound Scheme Gallery is the one that checks first (cs:38-41). **Walk** with a large address book and a slow server.
10. **Insert Template's Down key goes to the list, not a row** (cs:42-47). It focuses the list and then selects the first row, so the first thing read is likely "Templates". **Walk.**
11. **Theme Manager and Sound Scheme Gallery focus the list, then the row** (`ThemeManagerWindow.xaml.cs:87-88`; `SoundGalleryWindow.xaml.cs:36-40`), so the list may be read first. Watched Conversations falls back to the list if its row isn't made yet, without forcing layout (cs:227-231). **Walk.**
12. **Connection Diagnostics' F6 goes to the events list itself, not a row** (cs:230-234). Select Flag's F6 also focuses its list (cs:102), but the shared rule then moves on to the row.
13. **Rules Manager's start depends on the number of accounts** (cs:119-130). This is deliberate and in the user guide. It is the only list window that opens on a filter.
14. **Appointment editor: the first choice is behind the starting point.** For a repeating event, "Change" (this event or all events) comes before Title in the Tab order, and focus starts on Title (cs:56-68). The Hint is the only thing that says so.
15. **The preview can open with focus on nothing.** If WebView2 fails, the error is logged, nothing is said and focus isn't placed (cs:153-156). #1203 also reported it opening on its window; the current code has a new focus step for that. **Walk.**

### Names

16. **Open Tabs puts instructions in the list's name**: "Open tabs. Arrow keys to navigate, Enter to activate, Delete to close, Escape to cancel." (`TabListWindow.xaml:46`).

### Escape

17. **View Manager's Escape closes the window in the middle of an edit** and drops the edit (`ViewManagerWindow.xaml:273`; no other Escape handling). Flag Manager, Group Manager, Theme Manager, Watched Conversations, Address Book and the folder picker all leave the edit first.
18. **Two windows ignore Escape without saying why.** Advanced Search, while searching, also ignores Close and Alt+F4 (cs:195-199). Export Settings ignores Escape while exporting (cs:78). Rename Folder and the folder picker refuse in the same way but say so.
19. **Escape in the admin consent page does nothing**, and there is no F6 out of the page (`AdminConsentWindow.xaml.cs:131-137`).
20. **Four windows drop typed work without asking**: the rule editor (cs:117-121), the appointment editor (cs:77-80), Report a Bug (cs:62-65) and Settings. Compose and Manage Accounts ask.

### Actions that can lose focus

21. **Flag Manager, saving or cancelling a rename.** Escape puts focus back on the list. Enter (cs:107-112), the Save button and the Cancel button don't, and the box or button with focus is hidden at that moment. **Walk.**
22. **Flag Manager, Delete button.** If the next flag is the built-in one, Delete becomes unavailable while it has focus. No code handles this. Group Manager has code for the same case (cs:100-109). **Walk.**
23. **Rules Manager, deleting the last rule.** Focus returns only if a rule is selected (`UnifiedRulesViewModel.cs:739`; cs:207-209), and none is left. **Walk.**
24. **Watched Conversations, Stop Watching.** The next row is selected but not focused (`WatchedConversationsViewModel.cs:201-206`). The list doesn't use the shared rule, so nothing moves focus from the list to the row. The Stop Watching button also becomes unavailable after the last one. **Walk.**
25. **Group Manager, members and candidates.** Delete on a member and Enter on a candidate reload the groups, and no code puts focus back on a row (cs:168-186; `GroupManagerViewModel.cs:242-278`). Pressing Enter on several people in turn depends on it. **Walk.**
26. **Address Book, Save and Cancel buttons on a contact.** Starting an edit moves focus to the name box (cs:104-108). Ending one moves it nowhere, and the button pressed goes away. With Enter, focus stays in the name box, which is now read-only. **Walk.** Related: #1508.
27. **Compose, removing an attachment.** The item is removed with no focus code and nothing said (cs:822-829; `ComposeViewModel.cs:1771-1775`). After the last one the list is hidden. **Walk.**
28. **Buttons that disable themselves while they have focus**: Search in Advanced Search (cs:84; a search that fails outright doesn't place focus afterward, cs:102-106), Restart in the update window (cs:42), Restore Default in Settings (cs:488-493), and the sign-in buttons in Add Account (#1253). Add Account does restore focus to Test Connection (cs:358-377). **Walk.**

### Results that say nothing

29. **Add to Address Book closes on Save without saying anything was saved** (`GrabAddressesDialog.xaml.cs:104`). Its failures are announced.
30. **Delete Logs says nothing when it finishes** (`SettingsDialog.xaml.cs:278-292`). Its question box also has no owner (cs:270).
31. **Restore Default says nothing unless another command lost the key** (`SettingsDialog.xaml.cs:482-485`), which is the less common case.
32. **Address Book, one contact to To, Cc or Bcc: nothing is said** (`AddressBookViewModel.cs:614-620`; `Controls/TokenizedAddressBox.xaml.cs:166`), and the window stays open. Adding a group says how many were added.
33. **Refusals shown only as text.** Flag Manager's rename errors (`FlagManagerViewModel.cs:189-203`) and Address Book's "Email address required" (`AddressBookViewModel.cs:551-555`) are on screen but not announced. New Folder with an empty name does nothing at all (cs:43), and neither does Enter in Insert Template with nothing selected (cs:81-87).
34. **Open Tabs, Delete.** The tab closes and the next row is selected, with nothing announced (cs:63-84). The shared list rule should move focus to that row, so its title may be the only thing heard. **Walk.**
35. **Flag Manager, Move Up and Move Down say nothing** (`FlagManagerViewModel.cs:218-248`). Rules Manager says "Moved up."

### Disagreements with the documents

36. `docs/KEYBOARD-SHORTCUTS.md:342` says Watched Conversations opens from the Message menu. It is on **Tools** (`MainWindow.xaml:929`), as the user guide says.
37. `docs/KEYBOARD-SHORTCUTS.md:253-261` lists the windows with their own palette and leaves out Rename Folder, which has one (`RenameFolderWindow.xaml.cs:94`).
38. The user guide says Escape in Connection Diagnostics "returns focus to where you were" (line 2818), and that Export Settings "returns you to where you were" (line 2576). By findings 1 and 2, that isn't certain from a menu or the message body. **Walk.**
39. The user guide says Watched Conversations' Escape "closes it" (line 667). During a rename it leaves the rename first, as `KEYBOARD-SHORTCUTS.md:357` says.
40. The user guide's View Manager section (from line 2100) doesn't say that Escape during an edit closes the window and drops the edit (finding 17).

## What changed in these windows since 0.8.85

- Six windows moved to `ListRowFocus.OpenOnRow`: Connection Diagnostics, Flag Manager, Select Flag, Open Tabs, View Manager and Sound Scheme Gallery. The folder picker's list form did too. In 0.8.85 most of these focused the list itself.
- Group Manager and the Address Book's groups gained code for focus after a rename or a delete.
- Five windows moved to `FocusReturnAfterWindow`: Select Flag, Flag Manager, Message List Fields, Watched Conversations and Rules Manager.
- Add to Address Book's list became one Tab stop.
- `SafeModal` now returns to the same place in the message, not to its start.

The other windows' own code is unchanged. They still feel the changes to the main and message windows.

## Walk in the VM, in this order

Use real keys. Prove focus by pressing a key and hearing or seeing its effect, not by a focus report. Don't bring windows to the front between keys. Use formatted HTML mail. Do each step with JAWS and NVDA.

1. **Menu return.** With focus on a message row, then in the reading pane's text, then in the folder tree, open Report a Bug from the Help menu and press Escape. Press Down. Repeat from the palette. Then do the same with Theme Manager, Connection Diagnostics, Export Settings and Message List Fields. (1, 2, 38)
2. **Add to Address Book.** Ctrl+Shift+G from the list, the reading pane text, the header fields and a message window. Save, then press Down. Repeat with Escape. (3, 29)
3. **First focus.** Open Grant admin consent, Assign Shortcut, Insert Template, Theme Manager, Watched Conversations and Sound Scheme Gallery. Write down the first thing said. Then press Down or type. (7, 8, 10, 11)
4. **Slow opening.** With several thousand contacts, open the Address Book and press Tab at once. See whether focus is pulled back. Do the same in Rules Manager with a Microsoft 365 account. (9)
5. **Flag Manager.** Rename a flag and finish with Enter, then Save, then Cancel. Press Down after each. Delete the last flag you made with the Delete button, then press Tab. (21, 22)
6. **Deleting the last one.** Delete the only rule, stop watching the only conversation, remove the only attachment in compose, and close tabs from Open Tabs. Press a key after each. (23, 24, 27, 34)
7. **Group Manager.** Add three people in a row with Enter and Down, then remove two with Delete. Close it and press Down in the Address Book. (5, 25)
8. **Contact edit.** Edit a contact and finish with Enter, Save, Cancel and Escape. Press Down after each. (26)
9. **Escape.** In View Manager, start an edit and press Escape. Press Escape during a long Advanced Search and during an export. Press Escape inside the consent page. (17, 18, 19)
10. **Disabled buttons.** Press Search with a search that finds nothing, and Restore Default on a changed key. Press Tab after each. (28, 31)
11. **Palette in each window.** In the seven windows that don't restore focus, open the palette and press Escape, then type or press Down. (6)
12. **Children of dialogs.** Add shared mailbox from Manage Accounts, Image Description and the preview from compose, and the rule editor from Rules Manager. Before closing each, Alt+Tab away and back. Close it, then type. (4, 15)
13. **From a message window.** Open Rules, Properties on an attachment, Include Attachments and a reply. Close each and press Down in the message. (the W and `ReturnToOpener` rows)
14. **Address Book opened from the main window.** Press Alt+T on a contact. A new message opens while the Address Book is still up and modal. Find out which window has the keys, and where focus goes as each is closed. (32; the code doesn't settle the first part)

## Not settled by reading

- Whether a menu item still has focus when its command runs (finding 1). Two comments in the code say it does. Everything else assumes it doesn't.
- Where WPF puts focus when the focused control is hidden or disabled. Findings 21 to 28 depend on it.
- Which window Windows activates when a modeless window with an owner closes, once another window has been in front. Comments in the preview and the rule editor say it isn't always the owner.
- What each screen reader says when focus starts on a grid, a list or nothing.
- What happens when the Address Book, modal over the main window, opens a new message.
