# QuickMail v0.8.87 Release Notes

## Added

- QuickMail is now available in Dutch as well as English. The Dutch translation is by Robbert van der Starre. If Windows is in Dutch, QuickMail starts in Dutch. To choose a language yourself, press Ctrl+comma to open Settings and use the Language box on the General tab. The new language is used the next time QuickMail starts. (#1288, #1313)
  - Text added since the translation was made shows in English until it is translated.
  - The buttons in message boxes are in the Windows language. Dates, including the names of days and months in them, follow the Windows regional format.
  - The user guide is in English for now.
- With QuickMail in Dutch, date fields accept the Dutch names of the days and months as well as the English ones. Other words, such as "tomorrow" and "noon", are in English until they are translated. (#1313)

## Changed

- The lines QuickMail adds above the original message in a reply or a forward, such as "On (date), (sender) wrote:", follow QuickMail's language once they are translated. They are in English until then. "Re:" and "Fwd:" stay the same in every language. (#1313)
- A message sent as Markdown or HTML says which language it is in, which a screen reader can use to choose a voice. That is now the language you choose for QuickMail in Settings. It was always the Windows language, and still is with Same as Windows. (#1310)
- In lists of folders with their account, the inbox is now "Inbox" and not "INBOX". Save As suggests the name "No subject" for a message without one, in place of "(no subject)". (#1313)

## Fixed

- Typing a month and a day, such as "August 3", in a date field now gives that day whatever the Windows regional format is. Where the day is written first, as in the Netherlands and the UK, it gave August 1, 2003. (#1586)
- Pressing Tab from the Date field or the attachments into an open message now lets a screen reader read the message from there. It used to say nothing, and Down Arrow did not read either. (#1571)
- When Move to Main Window can't show the message because the message view stopped, QuickMail says that it stopped and that Ctrl+4 shows the message again. It sometimes said that it could not start its browser. (#1573)
- Check Spelling no longer stops at the "Fwd" that QuickMail puts before the subject of a forwarded message. (#1595)
- If a date, time or number field can't read what you typed, QuickMail now says so and says what the field holds. It used to put the old value back and say nothing. (#1596)
- Saving an appointment with Ctrl+Enter, Alt+S or the command palette now uses the date, time or number you are still typing. It used to save with the value from before and say nothing. If QuickMail can't read what you typed, it says so and does not save. Go to Date and Advanced Search do the same. (#1600)
- The text of a check box or radio button is no longer partly covered while it has focus. (#1597)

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
| [**QuickMail-0.8.87-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.87/QuickMail-0.8.87-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.87-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.87/QuickMail-0.8.87-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.87/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.87/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
