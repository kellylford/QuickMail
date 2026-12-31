# QuickMail v0.8.86 Release Notes

## Changed

- Ctrl+1 to Ctrl+4 and Ctrl+9 now go to the same place in every Message Open Mode, with tabs open or not: Ctrl+1 the account list, Ctrl+2 the folder tree, Ctrl+3 the message list, Ctrl+4 the open message, and Ctrl+9 the status bar. Ctrl+4 is new. If no message is open, it says so. These keys, and Ctrl+5 to Ctrl+8, no longer choose tabs. To change tabs, use Ctrl+Tab and Ctrl+Shift+Tab, the tab strip, or the tab list (Ctrl+Shift+\`). (#1555)
- Escape closes the open message only when you are in the message, its header fields or its attachments. In Tab mode it still goes back to the list and leaves the tab open. In the search box, Escape clears the search and the message stays open. In the folder tree, account list, message list, tab strip and status bar, the message stays open. In the toolbar, Escape goes back to where you were, and no longer closes search results or a contact's mail. (#1555)
- F6 and Shift+F6 in the main window now stop at the open message's header fields too, just before the message, starting at Subject. (#1555)
- In a message window, Escape closes the window from the message and its header fields, and no longer from the toolbar. (#1555)
- When there is no next or previous message in a message window, Alt+Right and Alt+Left say "No more messages." (#1555)
- QuickMail says less of its own when you open a message or go to the status bar. It no longer adds "Message body" and the subject, "Press Escape to return to message list", or "Status bar" and its text. (#1555)
- Manage Views, Group Manager, Manage Flags, Pick Flag, Connection Diagnostics, the tab list and the sound gallery open with an item in their list already selected, usually the first. So does the Groups tab of the Address Book. (#1470)
- In Group Manager, Enter in the New group name box creates a group. It renames the selected group only after you press F2 or choose Rename. Rename with nothing typed puts the group's name in the box for you to edit, and Escape cancels the edit. (#1470)
- On the tab strip, the message about Ctrl+Tab and Ctrl+W is spoken when you arrive, and not again at every arrow key. (#1489)
- Ctrl+F4, the Windows key for closing a document, closes a message's tab in the main window, or the message in the reading pane, as Ctrl+W does. It works from the message body too. If you have given Ctrl+F4 to another command, it runs that command. (#1555)
- In the Message menu, items you can't use right now are reported as unavailable to screen readers. The arrow keys still reach them, and Enter on one does nothing. (#1478)
- **Go** in Go To Date puts you in the calendar's list on that date. Escape leaves you where you opened it from. (#1555)
- **Help → About QuickMail** now lists everyone who has contributed to QuickMail, under a Contributors heading. (#1543)

## Fixed

- When you clear a search while a message is open, that message is now the selected one in the list, so closing it puts you on its row. The first message in the list used to be selected instead. If the open message isn't in the list, the first one is still selected. (#1555)
- While a folder loads, "messages loaded so far" is spoken only when the number has changed. It used to be repeated every 10 seconds. (#1555)
- When a message can't be loaded, QuickMail says why even if **Announce loading and sync status** is off. (#1555)
- When you change Message Open Mode from Window to Reading pane or Tab, messages show right away. They used to be blank until you restarted QuickMail. (#1556)
- With messages set to open in their own windows, Move to Main Window now shows the message in its tab. The tab used to be blank. With some screen readers, the message view sometimes stops working during the move, and you are in the message list. QuickMail tells you, and Ctrl+4 shows the message. (#1554)
- If the part of QuickMail that shows messages stops working, QuickMail says so. Press Ctrl+4 to show the message again, or in a message window, choose Show Message Again in the command palette. (#1555)
- In a message window, commands act on the message the window is showing. After Alt+Left or Alt+Right, that is the message you were reading until the next one has loaded. (#1555)
- Closing a message's tab with Ctrl+W or its close button now puts you in the message that shows next, or on the closed message in the list if no message tab is left. It used to show no message and leave you in an empty page, where most keys did nothing. (#1489)
- When you close the tab you are reading from the tab list (Ctrl+Shift+\`) and press Escape, you are now in the message that shows next, or in the message list. The keyboard used to do nothing there. (#1515)
- In reading-pane mode, Ctrl+W closes the message you are reading. If you had opened it from the list while another message was open in a tab, Ctrl+W used to close that tab instead, and take away the message you were reading. Closing that tab from the tab list now leaves the message open too. (#1489)
- If you arrow to another tab in the tab strip and go back to the message without pressing Enter, commands such as Ctrl+W act on the message you are reading. They used to act on the tab you had arrowed to. (#1523)
- Ctrl+Alt+3 now goes to the message list when a message's tab is showing in Tab mode, and leaves the tab open. It used to do nothing. (#1517)
- Close Other Tabs, chosen from the command palette while you are on the tab strip, now puts you in the message that is left. It used to leave you on the strip but not on a tab, and the arrow keys did nothing. (#1489)
- Enter and Space on a tab's close button now close the tab. They used to show its message instead. (#1489)
- If you close a tab or go back to the message list while a message is still loading, the message no longer opens over the list as an empty page. (#1489)
- When you come back to the message you were reading, from a reply you closed or from another program, your screen reader now reads again, and so does Down Arrow. It used to stay silent. This also works in a message window. JAWS often starts again from the top of the message. (#1408)
- When you close a window that you opened while reading a message, such as Create Rule from Message, Rules, Watched Conversations, Message List Fields, Pick Flag or Manage Flags, you are now back in the message. You used to end up in the message list. (#1408)
- Paste Messages from the Message menu or the command palette goes to the folder you were in when you chose it. After you moved in the folder tree and then clicked in a message, it could move or copy the messages to the folder you had left in the tree. (#1511)
- If another program is using the clipboard when you paste messages, QuickMail keeps the messages you cut or copied and asks you to try again. It used to say there was nothing to paste, and forget them. (#1511)
- If another program is using the clipboard when QuickMail finishes copying messages, it says they can be pasted into a folder but not as files. It used to say nothing. (#1511)
- In the Address Book, New Group (Ctrl+Shift+N) always goes to the box for the group's name when you use it on another tab. So does Rename Group in the command palette. If you had already been to the Groups tab, it could leave you outside the box. The letters you typed then acted as commands, and one of them asked to delete a group. (#1508)
- In the lists of groups in the Address Book and Group Manager, F2, Delete, Alt+R and Alt+D act on the group you are on. After Ctrl+Up or Ctrl+Down, they could act on the selected group, which could be a different one. (#1470)
- In Group Manager, you are on the next group after you delete one, and back on the group after you rename it. (#1470)
- If the groups in the Address Book reload while you are in another window, you are still on your group when you come back. The arrow keys could stop working. (#1470)
- If you type a group name that is already in use in the Address Book, the box stays open so you can change it. (#1470)
- In the tab list, each row is read as the title of its tab. (#1470)
- When you cut one message and paste it while you are in a message or in the message list, QuickMail now says that it moved, and to which folder. Copy Messages and Cut Messages, chosen from the Message menu while you are in a message, are confirmed there too. (#1518)
- In the message list, QuickMail says the result of a copy, cut or paste even when it is the same as the last one. When you copied one message and then another, it said "Message copied." for the first and nothing for the second. (#1526)
- In Add to Address Book, screen readers no longer read a name from QuickMail's code before each address, and an address with an underscore in it is shown and read in full. (#1516)
- When QuickMail can't check whether a mail server's certificate has been revoked, it now says so in plain words. Antivirus mail scanning, or a network that blocks the check, may be the cause, and the message says what to try. It used to show a technical error, or say only that you were offline. QuickMail still does not connect in this case. With more than one account, Send and Receive names the accounts that have this problem. The user guide has a new entry about it. (#1503)
- The context menu of a conversation, or of a group in the From or To view, now acts only on the messages it was opened on. If new mail joined the group while the menu was open, a command such as Delete Conversation took the new message too. (#1555)
- When you press Alt+A in an open message that has attachments, the next key you press now goes to the attachments. If you pressed Alt and A at almost the same moment, the window's system menu could open without being seen and take that key. (#1577)
- A message you have moved to another folder no longer comes back to the list when you change the filter. (#1555)
- When you click in an open message and then use a menu or the toolbar, or back out of a menu with Escape, you go back to the message, unless the command takes you somewhere else. You could end up in the folder tree or the message list instead, and the next command could act on something other than the open message. (#1473)
- A group of radio buttons is now entered at the chosen button, by Tab, Shift+Tab, Ctrl+Tab to the group's tab and the group's access key. Before, Ctrl+Tab to the group's tab put focus on the first button, and Tab or the group's access key then came back to it, so an arrow key there could change a saved choice by accident. Message Open Mode in Settings was one such group. (#1531)
- With messages set to open in the reading pane, NVDA now reads the first message you open after starting QuickMail much more often. It can still be silent at times. If it is, press F6 until you are back in the message. (#1481)
- With messages set to open in their own windows, screen readers now read messages much more reliably. A message window often opened without being read, and the arrow keys said nothing in it. The first message you open after starting QuickMail can still be silent. If it is, press Escape and open it again. (#1481)

## Thank You to Contributors

Thanks to everyone who has contributed to QuickMail: André Polykanine, douglawlor, Muntazir Fadhel, serrebidev, Timothy Spaulding and valiant8086 for their code, and Robbert van der Starre for the Dutch translation (#1288). Thank you, too, to everyone who reports bugs and suggests features.

## Reporting Issues

Found a problem or have a suggestion? There are three ways to reach us — pick the one that fits:

1. **Report a Bug → Send** (Help menu, inside QuickMail). Files the report for you anonymously — it includes no email address or other identifying information, so there is no way to follow up with you. **Best when you don't want any follow-up.**
2. **Report a Bug → Copy report and open GitHub** (Help menu). Opens a pre-filled issue that you submit under your own GitHub account, so your GitHub contact information is attached. **Best when you have a GitHub account and want automatic filing plus direct contact.**
3. **Email** [support@theideaplace.net](mailto:support@theideaplace.net). **Best when you don't mind sending email and want a personal follow-up.**

Full details, including exactly what a report contains (and what it never contains), are in the [Reporting Issues section of the User Guide](https://kellylford.github.io/QuickMail/reporting-issues.html).


---

## Download

There are four downloads. Take a regular one unless you know your PC has an ARM processor — to check, open **Settings → System → About** and read **System type**.

| Download | When to use |
|----------|-------------|
| [**QuickMail-0.8.86-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.86/QuickMail-0.8.86-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.86-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.86/QuickMail-0.8.86-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.86/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.86/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
