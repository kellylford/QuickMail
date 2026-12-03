# QuickMail v0.8.79 Release Notes

## Changed

- **Email links in a message open a new message in QuickMail.** Activating an email link, or choosing **Open** on it from the link's context menu, used to hand it to whichever mail program Windows has registered. That program also received anything else the link asked for: copies to other people, message text, and in some mail programs a file from your computer to attach. QuickMail now opens its own new message, with the address filled in and the subject if the link gives one, so unsubscribe links still work. Everything else in the link is ignored, and nothing is sent until you press Send. (#1196)

## Fixed

- **Forwarding a message with an attachment no longer locks up QuickMail.** With a screen reader running, pressing Forward while reading the message could open the Include Attachments dialog with nothing in it responding to the keyboard, not even Escape. The dialog now opens on the first attachment and its keys work. From a message in its own window, the dialog also belongs to that window rather than the main one. (#1188)
- **Include Attachments reads its attachments by name.** A screen reader could read an internal name for each attachment. The list is now named Attachments, and each item is its file name and size. (#1188)
- **Links in plain-text messages open the right address.** A link written inside angle brackets, the usual way in plain-text mail (`<https://example.com/page>`), took the closing bracket with it, so your browser was sent the address with `%3E` on the end and often showed an error page. Links inside quotation marks broke the same way. They now stop where the address ends, in the plain-text view, in a message shown as plain text, and in a message saved as a web page. (#1184) Contributed by [douglawlor](https://github.com/douglawlor).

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
| [**QuickMail-0.8.79-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.79/QuickMail-0.8.79-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.79-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.79/QuickMail-0.8.79-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.79/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.79/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
