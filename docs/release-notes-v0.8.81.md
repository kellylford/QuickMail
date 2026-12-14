# QuickMail v0.8.81 Release Notes

## New

- **Recent folders on the Move and Copy menus.** Move to Folder and Copy to Folder are now submenus that list the folders you recently moved or copied messages to, newest first. Choose one to file the messages there right away, or choose **Other Folder…** to open the folder picker as before. Each folder shows its account, such as "Inbox in Work", so folders with the same name in different accounts can be told apart. The submenus are on the Message menu and on the context menus for messages, conversations, and sender and recipient groups. To change how many folders are listed, or turn the submenus off, go to Settings, General, Mail Actions, **Recent folders on Move and Copy menus**. To empty the list, choose **Clear Recent Folders…** there. (#1233)

## Changed

- An email link now opens a new message in QuickMail with its address and subject, from the account of the message it's in, or from the account you're writing from in the compose preview (F8). It used to open your default mail program with everything the link asked for, such as copies to other people or a file to attach. A link QuickMail can't open now says so. (#1196, #1225, #1231)
- On an email link, Copy Address in the link menu now copies just the addresses, not the whole link. (#1241)

## Fixed

- Copying messages to a folder says the result once. With status announcements on, "1 message copied to …" was said twice. "Those messages are already in …" is said once too. (#1233)
- The first Shift+F10 after switching to the Conversations, From or To view opens QuickMail's context menu. It used to open the window's system menu (Restore, Move, Size and so on), and only a second press opened the right menu. (#1233)
- Typing a name in the folder picker, the folder tree or the message list stays on the first item that matches while you keep typing. It used to jump to the next match on every letter, so typing "Receipts" with two accounts could land on the other account's Receipts. Pressing the same letter again still moves to the next match. (#1233)
- The new name box in Rename Folder, and in the folder picker's rename, is read with its label, such as "New name for Projects". (#1233)
- Shift+F10 on a link in the reading pane opens the link menu when you reached the link with Tab from the header fields. It used to open no menu and move focus to the message list. (#1244)
- Coming back to the main window while reading a message returns focus to where you were in the message, such as the link you were on: after a new message opened from a link closes, or when you switch back with Alt+Tab. Focus used to go to the message list. (#1237)
- Shift+Tab in a message body moves to the previous link, in the reading pane, a message window and the compose preview. It used to leave the message for the header fields from any link, or close the preview. Shift+Tab from the first link still does that. (#1245)
- In the main window with a message open, Shift+Tab from the account list moves back into the message. It used to skip the reading pane and go to the message list. (#1245)

## Thank You to Contributors

Thanks to Doug (@douglawlor) for the email link work in this release: email links in a message now open a new message in QuickMail from the right account (#1196). His reports also led to the email link fixes in the compose preview and everywhere else QuickMail opens a link (#1225, #1231). Thank you, too, to everyone who reports bugs and suggests features.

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
| [**QuickMail-0.8.81-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.81/QuickMail-0.8.81-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.81-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.81/QuickMail-0.8.81-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.81/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.81/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
