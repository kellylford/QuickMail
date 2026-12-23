# QuickMail v0.8.85 Release Notes

## Changed

- Ctrl+F4 closes a message window, as Ctrl+W and Escape do. It works from the message body too.

## Fixed

- Empty Trash in the folder tree empties the Trash of the account whose folder you are on. It used to empty the Trash of the account whose folder was open, which could be a different one. The question names the account before anything is deleted. This is the same from Ctrl+Shift+E, the menu, the toolbar and the command palette. Anywhere else, Empty Trash still goes by the open folder.
- Using a toolbar button from the folder tree keeps you on the folder you were on. The button used to move you to the open folder before it acted.
- After you use a menu or a toolbar button while reading a message, or back out of a menu with Escape, focus goes back to the message. If you had clicked in the message, focus could go to the folder tree or another place you had left earlier, and the next Empty Trash could ask about a different account. A command that moves you somewhere, such as Go to Folder, still does.
- When you have more than one account, the message after Empty Trash names the account, including when it fails or times out.
- If an account's Trash folder changes while Empty Trash is asking, or the server can't say which folder it is, QuickMail deletes nothing from that account and tells you in a message box.
- If you empty the Trash you have open from the folder tree, focus stays in the folder tree.
- If you open another folder while Empty Trash is asking or working, that folder's messages are no longer taken off the list.
- In Go to Folder, typing a folder's whole name as the list shows it, such as "Work - Receipts", now lands on that folder. It used to end on a different one. Typing only the folder's own name still works, and it now works for a folder inside another one too, such as "Old Mail" for "Clients/Old Mail".
- In the folder tree, and where you pick a folder from a tree, such as Move to Folder, you can type a folder name that has spaces in it, such as "Old Mail". Spaces used to be ignored, so nothing matched after the first word. A folder with exactly the name you typed is chosen before one with a longer name. Names that start with the same letter twice, such as "LLC", can be typed too, and Backspace takes back the last letter you typed.
- In the message list, the preview of a message laid out with tables has a space between table cells, such as "Total $88.10" instead of "Total$88.10". The same goes for rows, list items and headings. This applies to new mail; messages already in QuickMail can keep their old preview. Some mail servers write the preview themselves, and QuickMail shows theirs as it is. Rules that check the message body on this computer read the preview, so a rule looking for "Total$88.10" needs the space now.
- In Settings, the group headings no longer have access keys. On the General tab, pressing a letter that a heading shared, such as Alt+A, could stop at one setting and never reach the others. On the Advanced tab, Alt+S and Alt+C now reach Save and Cancel, and Alt+L and Alt+D reach every setting with those letters. No setting in Settings shares a letter with Save or Cancel now, so some settings on the General tab have new letters: Initial fetch count, Announce loading and sync status, Announce spelling errors while navigating, Announce spelling suggestions, and Show field labels in the calendar event list. The General tab has more settings than letters, so some letters are shared. Press the letter again to move to the next setting with it.
- In the calendar, Shift+Tab no longer gets stuck going back and forth between the account list and the event list. Tab also reaches the event list when it is empty.
- The calendar's Agenda, Day, Week and Month views are now radio buttons, so screen readers report which view is chosen. They are one Tab stop, and the arrow keys choose a view.
- An empty calendar view shows "No appointments" instead of "No messages". Screen readers no longer say "No messages" when the calendar opens.
- Typing quickly in the Command Palette's filter box no longer loses letters when a screen reader is running. The list of commands now updates once you pause typing. Enter, the arrow keys and Escape still act on everything you have typed.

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
