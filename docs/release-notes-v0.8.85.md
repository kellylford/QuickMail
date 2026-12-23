# QuickMail v0.8.85 Release Notes

## Added

- Mark as Unread. Press Ctrl+U to mark the selected messages as unread, or choose Mark as Unread from the Message menu, a message's context menu, or the Command Palette. It also works on a selected conversation or group, and in a message window. A message you are reading stays open, and stays unread until you open it again from the message list. Marking a message as read or unread needs a connection to the server; a change made offline is not sent later. When you are writing a message, Ctrl+U is still Underline.

## Changed

- Mark as Read is now on the main window's Message menu and a message's context menu. Its key is still Ctrl+Q.
- On the main window's Message menu, the access key for Create Rule from Message is now L. U is now Mark as Unread.
- Mark as Read says its outcome each time you use it, and says why when there is nothing to mark. In a message window, that window says it.
- Ctrl+F4 closes a message window, as Ctrl+W and Escape do. It works from the message body too.

## Fixed

- With several messages selected, Ctrl+Q marks all of them as read. It marked only one.
- Ctrl+Q while you are reading a message marks that message as read. With a conversation or group selected in the message list, it marked the whole group.
- While you are reading a message, commands act on that message. Delete, Move to Archive, Move to Folder, Reply, Forward, Save, Print, Pick Flag, Watch Conversation and others used to act on what was selected in the message list, which could be a different message or a whole conversation. From the menu bar, the toolbar and the command palette, they go by where you were before you opened it. After you delete, archive or move the message you are reading in the reading pane, another message you had selected in the list stays selected. In the message list, Delete and Move to Archive on the menu bar, the toolbar and the command palette now act on every selected message, as the keys do.
- With a message open in a tab and the Drafts folder open, Open in New Window opens the message to read. It used to open it as a draft. Sending that draft moved the original message to Trash. Saving it could delete the original message or, on an IMAP account, one of your drafts.
- If you open a message from the list while the Drafts folder is still loading, it opens to read. It used to open as a draft, with the same risk to the original message.
- Delete in the search box deletes a character of what you typed. It used to delete the message selected in the list. Backspace and the other keys that type, delete or move in text also stay in the search box, even if you have given one to a command.
- When you delete, archive or move a message, its tab closes. The tab used to stay after the message was gone, and Delete there could say that a message was deleted when nothing was.
- When you delete or archive the only message in a folder while reading it, focus goes to the empty message list. It used to stay in a blank page.
- If you move a message you have open in a tab and go to the folder tree or another pane before the move finishes, focus stays there.
- Marking a message as read on an IMAP account no longer fails when the connection to the server had just dropped. QuickMail reconnects and tries again.
- In a message window, Move to Main Window moves the message you are reading. After Previous Message or Next Message, it moved the one the window was opened with.
- Opening a message in a tab always shows that message. If a message from another folder with the same number on the server was open in a tab, QuickMail showed that one instead.
- Empty Trash in the folder tree empties the Trash of the account whose folder you are on. It used to empty the Trash of the account whose folder was open, which could be a different one. The question names the account before anything is deleted. This is the same from Ctrl+Shift+E, the menu, the toolbar and the command palette. Anywhere else, Empty Trash still goes by the open folder. With more than one account, QuickMail always asks first if no folder is open, or if the folder tree and the folder you have open are for different accounts, even with **Confirm before emptying trash** turned off in Settings.
- Using a toolbar button from the folder tree keeps you on the folder you were on. The button used to move you to the open folder before it acted.
- When you have more than one account, the message after Empty Trash names the account, including when it fails or times out.
- If an account's Trash folder changes while Empty Trash is asking, or the server can't say which folder it is, QuickMail deletes nothing from that account and tells you in a message box.
- If you empty the Trash you have open from the folder tree, focus stays in the folder tree.
- If you open another folder while Empty Trash is asking or working, that folder's messages are no longer taken off the list.
- In Go to Folder, typing a folder's whole name as the list shows it, such as "Work - Receipts", now lands on that folder. It used to end on a different one. Typing only the folder's own name still works, and it now works for a folder inside another one too, such as "Old Mail" for "Clients/Old Mail".
- In the folder tree, and where you pick a folder from a tree, such as Move to Folder, you can type a folder name that has spaces in it, such as "Old Mail". Spaces used to be ignored, so nothing matched after the first word. A folder with exactly the name you typed is chosen before one with a longer name. Names that start with the same letter twice, such as "LLC", can be typed too, and Backspace takes back the last letter you typed.
- In the message list, the preview of a message laid out with tables has a space between table cells, such as "Total $88.10" instead of "Total$88.10". The same goes for rows, list items and headings. This applies to new mail; messages already in QuickMail can keep their old preview. Some mail servers write the preview themselves, and QuickMail shows theirs as it is. Rules that check the message body on this computer read the preview, so a rule looking for "Total$88.10" needs the space now.
- Text copied from a message no longer has extra blank lines between paragraphs when you paste it into a new message or another app.
- Lines that were sent close together, such as a name under "Thanks,", are now shown that way when you read an HTML message. Before, each one had a gap after it. Saved and printed messages match.
- In Settings, the group headings no longer have access keys. On the General tab, pressing a letter that a heading shared, such as Alt+A, could stop at one setting and never reach the others. On the Advanced tab, Alt+S and Alt+C now reach Save and Cancel, and Alt+L and Alt+D reach every setting with those letters. No setting in Settings shares a letter with Save or Cancel now, so some settings on the General tab have new letters: Initial fetch count, Announce loading and sync status, Announce spelling errors while navigating, Announce spelling suggestions, and Show field labels in the calendar event list. The General tab has more settings than letters, so some letters are shared. Press the letter again to move to the next setting with it.
- In the calendar, Shift+Tab no longer gets stuck going back and forth between the account list and the event list. Tab also reaches the event list when it is empty.
- The calendar's Agenda, Day, Week and Month views are now radio buttons, so screen readers report which view is chosen. They are one Tab stop, and the arrow keys choose a view.
- An empty calendar view shows "No appointments" instead of "No messages". Screen readers no longer say "No messages" when the calendar opens.
- Typing quickly in the Command Palette's filter box no longer loses letters when a screen reader is running. The list of commands now updates once you pause typing. Enter, the arrow keys and Escape still act on everything you have typed.
- Tab now reaches a list when it is empty. Before, it skipped most empty lists. The arrow keys stay in an empty list instead of moving to another control.
- Right after you add your first account, Tab reaches the message list. Before, it did not until QuickMail was restarted.
- With a mail search open, Tab from the search box goes on to the account list and the folder tree. Before, it went round only the results, Clear search and the search box. Press Down Arrow to go from the search box straight to the results.
- In Save View, Tab goes from the name to the keyboard shortcut and the day limit, and then to Save View and Cancel. Before, it reached the buttons first. The name is now at the top. Editing a view in Manage Views works the same way.
- In Add Account and Manage Accounts, Alt+V opens Advanced settings and moves to it the first time you press it. Before, the first press could seem to do nothing, or close the section when it was already open, and focus stayed where it was.
- In the calendar, Alt+Y chooses the Day view and Alt+O chooses the Month view. Their old keys, Alt+D and Alt+M, opened the Folder and Message menus instead.
- In Add Account, when QuickMail finds that your address signs in with Microsoft, it now says that no password is needed. If you are in the Password box at the time, the box stays until you leave it. Before, it disappeared and focus was lost.
- In the Address Book, Shift+Tab goes all the way around the window. Before, it got stuck on the Contacts or Groups tab.
- In IMAP accounts, a folder's newest message no longer shows for a moment and then disappears from All Mail, an account's own All Mail or a saved view that covers several folders. This could happen when QuickMail started, when you opened one of these views, or when you pressed F5. It could hide more than one message. The messages were still on the server and in their own folders. Messages you delete in another mail program leave these views the next time QuickMail checks the folder they were in.
- Moving messages could, in rare cases, act on a different message. If All Mail or another view of several folders was refreshed during the move, a move to another account could put an unrelated message in Trash, and a move of messages from several folders at once could move an unrelated message along with them. The first could happen in 0.8.69 and later.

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
| [**QuickMail-0.8.85-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.85/QuickMail-0.8.85-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.85-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.85/QuickMail-0.8.85-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.85/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.85/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
