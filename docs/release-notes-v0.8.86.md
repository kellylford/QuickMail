# QuickMail v0.8.86 Release Notes

## Changed

- **Help → About QuickMail** now lists everyone who has contributed to QuickMail, under a Contributors heading. (#1543)

## Fixed

- Paste Messages from the Message menu or the command palette goes to the folder you were in when you chose it. After you moved in the folder tree and then clicked in a message, it could move or copy the messages to the folder you had left in the tree. (#1511)
- If another program is using the clipboard when you paste messages, QuickMail keeps the messages you cut or copied and asks you to try again. It used to say there was nothing to paste, and forget them. (#1511)
- If another program is using the clipboard when QuickMail finishes copying messages, it says they can be pasted into a folder but not as files. It used to say nothing. (#1511)
- When QuickMail can't check whether a mail server's certificate has been revoked, it now says so in plain words. Antivirus mail scanning, or a network that blocks the check, may be the cause, and the message says what to try. It used to show a technical error, or say only that you were offline. QuickMail still does not connect in this case. With more than one account, Send and Receive names the accounts that have this problem. The user guide has a new entry about it. (#1503)
- A group of radio buttons is now entered at the chosen button, by Tab, Shift+Tab, Ctrl+Tab to the group's tab and the group's access key. Before, Ctrl+Tab to the group's tab put focus on the first button, and Tab or the group's access key then came back to it, so an arrow key there could change a saved choice by accident. Message Open Mode in Settings was one such group. (#1531)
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
