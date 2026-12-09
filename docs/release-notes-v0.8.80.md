# QuickMail v0.8.80 Release Notes

## Fixed

- If the Microsoft Edge WebView2 Runtime is missing, QuickMail now says so when it starts and offers to open Microsoft's download page, instead of failing with "An unexpected error occurred". (#1213)
- Dates and times follow your Windows region settings. Messages used to show dates month first everywhere, and today's messages now show times such as 2:04 PM or 14:04 instead of 2:04P. (#1110)
- Report a Bug now says that reports become public issues on GitHub, and asks you not to include email addresses, names or message content. (#1108)
- Deleting a saved view from the folder tree now deletes the view. It used to say an account wasn't connected. (#1102)
- In Manage Views, Edit and Save work again, so you can change a view or add a folder to it. Delete now asks first. In the edit panel, Save is now Alt+V and Cancel is Alt+N. (#1102)
- A menu opened from the keyboard now stays on its first item. A mouse pointer resting where the menu opened could move it to another item. (#1121)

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
| [**QuickMail-0.8.80-win.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.80/QuickMail-0.8.80-win.msi) — Windows installer | Recommended for most users. A standard setup wizard with license agreement; installs per-user with no elevation required, adds the WebView2 Runtime if missing, and enables automatic updates. |
| [**QuickMail-0.8.80-win-arm64.msi**](https://github.com/kellylford/QuickMail/releases/download/v0.8.80/QuickMail-0.8.80-win-arm64.msi) — Windows installer, ARM | The same installer for PCs with an ARM processor, such as the Snapdragon X models of Surface Laptop and Surface Pro. |
| [**QuickMail.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.80/QuickMail.exe) — standalone portable executable | No installation required. Copy it anywhere and run. |
| [**QuickMail-arm64.exe**](https://github.com/kellylford/QuickMail/releases/download/v0.8.80/QuickMail-arm64.exe) — standalone portable executable, ARM | The portable version for PCs with an ARM processor. |

The regular downloads run on every supported PC, ARM ones included — just not as quickly there. The ARM downloads will not start at all on a non-ARM PC, so if you are unsure, the regular one is the safe guess.

All downloads include the .NET 10 runtime — you do not need to install .NET separately.

You can also install QuickMail with the Windows Package Manager: `winget install quickmail`. It picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and QuickMail keeps itself up to date from then on.

Note: a new release can take a while to appear in winget, because a volunteer moderator approves each one. If you installed QuickMail with winget, its automatic updates, built in and on by default, keep you current. Winget is meant for installing QuickMail the first time, or for scripts that need an unattended install.
