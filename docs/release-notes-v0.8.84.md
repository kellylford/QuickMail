# QuickMail v0.8.84 Release Notes

## Changed

- Ctrl+N now starts a new message from a message window and from any message you are writing, including a reply or forward. It is also on their File menu. (#1350)
- When File, Exit stops because a message could not be saved, a message box now says so and gives the reason. QuickMail stays open with the message. (#1323)
- When File, Exit takes more than a second to remove discarded drafts, screen readers now hear "Removing discarded drafts". (#1349)

## Fixed

- Answering No at "Save Draft?" now removes the copy auto-save made. A draft you saved yourself, or opened from Drafts, stays as it was. (#1349)
- File, Exit with an unsaved message no longer shows an unexpected error after Yes, or asks twice. Yes saves and exits, No discards and exits, and Cancel stops the exit. Closing the main window with messages open works the same way. (#1323)
- In a new message, F6 and Shift+F6 now move between the address fields, the formatting toolbar, the message body and the buttons at the bottom. The formatting toolbar is in HTML mode only, so Plain Text and Markdown skip it. (#1304)
- On the Paragraph style box, Left and Right with Ctrl or Shift held now move to the next toolbar item, as they do without. Up and Down with Ctrl or Shift held no longer change the style. (#1302)
- Curly quotes, apostrophes, dashes and the euro sign now show in mail labeled Western European (iso-8859-1) or US-ASCII, as Outlook often sends it. They used to be missing or invisible. QuickMail now reads such mail as other mail programs and browsers do. On IMAP accounts, a message QuickMail already downloaded with these characters missing is downloaded again the next time you open it. On POP3 accounts, new mail reads correctly, but mail already collected still has the characters missing. (#1341)
- Switching a message you're writing between HTML and Markdown now keeps it as it was. Blank lines, underlining, picture sizes and line breaks you made with Shift+Enter all come back, and text that only looks like Markdown, such as a line starting "1. " or a word in asterisks, stays as you wrote it. Switching to Markdown and straight back, with no change in between, gives you exactly the message you left. In Markdown mode, each blank line beyond the one that separates two paragraphs is now sent as an empty line, and `++text++` underlines. Ctrl+U in Markdown mode types the `++` for you. (#1360)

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
| [**QuickMail-0.8.84-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.84/QuickMail-0.8.84-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.84-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.84/QuickMail-0.8.84-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.84/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.84/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
