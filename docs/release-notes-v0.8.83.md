# QuickMail v0.8.83 Release Notes

## Fixed

- Delete on a message that is already in Trash now asks first: "Permanently delete this message? It can't be recovered." For several messages, it says how many. When only some of the selected messages are in Trash, such as in search results, it says how many will be deleted permanently and that the rest will be moved to Trash. **No** is the default answer, and it leaves the messages, the selection and focus where they were. Delete in Trash used to delete messages permanently without asking. (#1282)
- Delete moves messages to the Trash folder on Outlook.com and Hotmail accounts that use IMAP. QuickMail used to say these accounts had no Trash folder and offer to delete permanently, even though the folder tree showed their "Deleted" folder as Trash. Empty Trash and Delete Folder use that folder now too. (#1211)
- Delete, Empty Trash, Delete Folder and saving a draft now use the folder the folder tree shows as Trash or Drafts. For example, a Drafts folder in another language is used for drafts when the mail server marks it as Drafts. (#1211)
- Delete Folder no longer deletes the Trash folder itself, which lost its messages for good. Before asking anything, a message says the folder is the account's Trash. (#1211)
- Delete Folder no longer moves all of an account's Inbox to Trash and then fails. Before asking anything, a message says "'Inbox' is this account's Inbox, so it cannot be deleted." and nothing is moved. (#1274)
- Delete Folder no longer deletes an account's Sent, Drafts, Junk or Archive folder, or Gmail's All Mail, Important and Starred. It used to offer to, and Yes moved the folder's mail to Trash and deleted the folder. Before asking anything, a message now says, for example, "'Sent' is a standard folder, so it cannot be deleted." (#1281)
- Delete Folder and Rename now refuse only the folders an account actually uses as its standard folders. A folder that only has a standard folder's name, such as an Archive folder inside another folder or a Gmail label called Spam, can be deleted and renamed like any other. Rename used to refuse it. Archive now files into the account's own Archive folder rather than one that only has the name. (#1281)
- When Delete Folder can't delete what you chose, such as the Inbox, the Trash folder, an account or a heading, the reason now appears in a message box titled Delete Folder. After you press OK, focus is back on the item in the folder tree. The reason used to be spoken just before focus moved, so screen readers could cut it off, and it wasn't said at all when result announcements were off.
- In the folder tree, focus and selection stay on the folder you opened the context menu on when the menu, or a question or message from it, closes. They used to jump back to the open folder, so choosing Delete Folder a second time acted on a different folder. The same goes for the Folder menu and the Command Palette. (#1273)
- When an account's Trash folder is inside another folder, such as "Clients/Trash", the Empty Trash question names it. (#1211)
- Empty Trash with an account's own All Mail, or a saved view of one account, open now empties only that account's Trash. It used to empty the Trash of every account, as from All Inboxes. From All Inboxes and the other All folders it no longer empties shared mailboxes, which those folders don't show. From search results, a contact's mail, the Outbox or the Calendar, it says to open a folder of the account first. With a search typed in the folder you have open, it says to clear the search first. The question names each account whose Trash it empties, with the number of messages in each when it's known, and leaves out an account that has no Trash folder; it used to say only how many messages were in "your trash". (#1289)
- The Delete Folder and Empty Trash questions now have No as the default button, like the question Delete asks on an account with no Trash. Press Y, or move to Yes, to confirm. (#1211)
- A folder whose name only contains a word like Trash, such as "Projects.Trash", is no longer shown as Trash in the folder tree. (#1211)
- An account whose mail server marks some folders but not its Trash folder is no longer told it has no Trash folder when it has one named Trash. (#1211)
- A folder named "Sent Messages", as on iCloud, shows as Sent in the folder tree and is no longer part of All Mail. (#1211)
- Ctrl+Home and Ctrl+End in the message list select the first and last message, as Home and End do. They used to move to that message without selecting it, so Enter opened the message selected before. In Conversations, From and To, they now go to the first and last row too, instead of only scrolling. (#1258)
- Delete Folder on an account with no Trash folder now says any messages in the folder will be deleted permanently. It used to say they would be moved to Trash, and then delete them for good. (#1263)
- A new message on an account with a signature now starts with two empty lines, then a "-- " line and the signature, with the cursor on the first empty line. What you typed used to run straight into the signature. This works in Plain Text, Markdown and HTML, and after switching between them before you type. (#1173)
- Closing Manage Accounts with unsaved changes now asks whether to save them. Before, pressing Escape or Close after typing a signature or changing an account's settings closed the window and lost the change. Yes saves and closes, No closes without saving, and Cancel goes back to the window. (#1132)
- When Manage Accounts can't save an account because the email address isn't one, a message box now says why. After you press OK, focus moves to the field to fix. This happens after Save and after Yes to the save question. The reason used to be spoken just before focus moved, so screen readers could cut it off. (#1132)
- Buttons in the new message window are now named by the text they show, so screen readers say what's on the button: Send, Insert Template…, Save as Template, Save Draft, Cancel, Add Files…, and Link, Image and Clear on the formatting toolbar. Some names used to be different phrases, such as "Save as draft" and "Add file attachments", so voice control didn't match what the button shows. (#1284)
- On the new message window's formatting toolbar, Left and Right now move past the **Paragraph style** box to the next or previous item. They used to stop on the box and change its style instead, so Bullet list, Numbered list, Link, Image and Clear couldn't be reached with the arrow keys. Up and Down still choose a style, and Alt+Down opens the list. (#1293)
- The Rename Folder window is now read as a dialog, like New Folder and Move to Folder. Screen readers used to call it a window. (#1294)
- Six controls in Settings are now named by the text they show: the check boxes **Confirm before emptying trash**, **Automatically save drafts while composing**, **Announce formatting while navigating in HTML compose** and **Keep a QuickMail shortcut on the desktop**, and the **Choose Folder…** and **Cancel** buttons. Their names used to be different phrases, such as "Desktop shortcut" and "Cancel and close without saving", so voice control didn't match what the control shows. The formatting check box's description says what it announces. (#1342)
- The tabs in Settings no longer have access keys. Move between them with Ctrl+Tab and Ctrl+Shift+Tab. Alt with a letter now reaches only Save, Cancel and the controls on the tab you are on. Alt+G, Alt+A, Alt+K, Alt+U, Alt+W and Alt+P no longer switch tabs; on some tabs they now go straight to a control that shared the letter, such as Alt+P for **Read messages as plain text** on the General tab.
- Closing a new message with an email address still being typed in To, Cc or Bcc now asks whether to save it as a draft. Pressing Escape used to close the window without asking, and the address was lost. If you choose Cancel, what you typed is still there as you typed it. Switching to another window no longer turns what you are typing into an address; moving to another field does. (#1305)
- Save Draft (Ctrl+S, the button, the menu and the Command Palette) and Check Addresses (Ctrl+K) now include an email address still being typed in To, Cc or Bcc. Save Draft used to save the draft without it, and Check Addresses skipped it. Auto-save still leaves what you are typing alone. (#1314)
- Closing a new message, a reply or a forward now returns you to the QuickMail window you opened it from, or to the main window if that one has closed. This happens after Send, Cancel, Escape or Alt+F4, including after answering the Save Draft question. If you had switched to another program and back while writing, closing it used to bring that program forward, so the next key you pressed went there. A message opened from an email file in File Explorer still returns you to File Explorer. (#1352)
- Mail written in an older character set now reads correctly:
  - In ordinary English mail labeled windows-1252, as Outlook and other Windows programs send it, curly quotes, apostrophes, dashes and the euro sign used to be dropped or replaced by invisible characters.
  - In Arabic, Hebrew, Russian, Central European, Thai, Japanese, Chinese and Korean mail in those older character sets, every letter used to come out as the wrong letter.
  - On IMAP accounts, a message QuickMail already downloaded with the wrong letters is downloaded again the next time you open it, or the next time offline reading downloads it. Its preview line in the message list may stay blank or wrong for now. Until it downloads again, it isn't available offline.
  - Much mail in Western languages, including English mail with a symbol such as © or £, is downloaded again once as well, since QuickMail can't tell it apart. Until then it isn't available offline, and its preview line may be blank. It reads the same afterward.
  - The subject, sender and preview line of a message QuickMail listed but never downloaded before this version can still show the wrong letters. So can a calendar invite received before this version.
  - Mail already collected on POP3 accounts keeps the wrong letters. (#1280)

## Known Issues

- After you close a new message, reply or forward that you started from inside a message's text, screen readers can read nothing in that message, in the reading pane or a message window. Press Escape to go to the message list, then move back into the message. (#1175)

## Thank You to Contributors

Thanks to @sandersmale1-glitch for finding why Delete couldn't find the Trash folder on Outlook.com and Hotmail accounts, and for the fix (#1211). Thanks to @Shaima-Almarzooqi for a report on Arabic mail that found the cause and came with a test message (#1280). Thank you, too, to everyone who reports bugs and suggests features.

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
| [**QuickMail-0.8.83-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.83/QuickMail-0.8.83-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.83-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.83/QuickMail-0.8.83-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.83/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.83/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
