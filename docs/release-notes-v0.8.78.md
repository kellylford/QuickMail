# QuickMail v0.8.78 Release Notes

## Added

- **Unsent email messages (.eml files) open as a new message you can send.** Some programs email a document by saving it as an unsent email message, an .eml file (the format QuickMail saves a message in by default when you ask it to), and opening it in your mail program. QuickMail now opens such a file in a new message window with the recipients, subject, text and attachments filled in, instead of read-only. That works whether a program opens it or you open it from File Explorer. Nothing is sent until you press Send, and the file isn't changed. An unsent message attached to an email you receive still opens to read. **Edit as New Message** on the Message menu starts a new message from any message the same way. (#1151)
- **See a message's full headers in Properties.** Press **Alt+Enter** on a message, then **Full headers** (**Alt+H**) to list every header it arrived with, or **Copy raw headers** (**Alt+R**) to copy them exactly as the server holds them, for a mail administrator or a spam report. Fetching them doesn't mark the message read. (#1155) Contributed by [douglawlor](https://github.com/douglawlor).

## Fixed

- **The message header shows your local time.** The date in the reading pane and in an opened message showed the time the message was sent in the sender's time zone, often UTC, so it could differ from the time in the message list by several hours. It now shows your own local time, the same as the list. (#1129)
- **A new message, reply or forward window that can't open now says so.** If one failed to open, nothing happened at all; QuickMail now shows an error and writes the details to the log. (#1123)
- **Lines and empty lines stay the same when you switch between Plain Text and HTML.** Switching a message from Plain Text to HTML dropped its empty lines, and switching back added an empty line between lines. Now every line stays one line and every empty line stays one empty line, in both directions. What you send matches what you wrote: in an HTML message each line is one line high, the plain-text copy sent with it has the same lines, and your empty lines arrive as blank lines. Empty lines at the very end of a message are left off when you send it, in every mode. Replies and forwards in HTML now start with two empty lines above the quoted or forwarded message, as they do in Plain Text. Markdown is unchanged: there an empty line still separates paragraphs. (#1130)
- **An account shows as connected again after Refresh or Send and Receive reaches it.** If an account had lost its connection, the Accounts list could keep saying "disconnected" after F5 or F9 worked, until its folders changed or QuickMail restarted. A POP3 account that lost its connection now reconnects on Send and Receive and at the next scheduled check for new mail; one whose password was refused waits for Send and Receive, Reconnect or a change to its settings. (#1137)
- **Closing the command palette in a message window returns you to the message.** Pressing Ctrl+Shift+P in an opened message and then Escape left you in the main window's message list. You now go back to the message. (#1148)
- **Escape in a menu closes only the menu.** Pressing Escape with a menu open in a message window closed the whole window. In the main window it could close the open message. (#1159)
- **Reopening a draft keeps its Bcc.** A draft saved with Bcc recipients lost them when you opened it again. (#1153)
- **An email file you open from File Explorer comes to the front and keeps focus.** Its window opened behind File Explorer if QuickMail was already running, and if QuickMail was closed, the main window took focus back once it had loaded. (#1160)
- **An email file QuickMail can't open now says why, in a message box.** Before, the reason appeared only in the status bar, where it was easy to miss. (#1164)
- **One Undo removes a paste in an HTML message.** After pasting formatted text, the first Ctrl+Z could undo only a spacing change, so it seemed to do nothing. (#1149)
- **Properties opens on a row.** A Properties window put you on the list rather than on a row in it, so no row was read and the first Tab only moved into the list. It now opens on the first row, the list is one Tab stop, and pressing **Full headers** (**Alt+H**) straight away takes you to the new Full headers section. (#1177)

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
| [**QuickMail-0.8.78-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.78/QuickMail-0.8.78-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.78-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.78/QuickMail-0.8.78-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.78/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.78/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
