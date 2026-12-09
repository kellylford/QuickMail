# QuickMail v0.8.80 Release Notes

## Fixed

- When the Microsoft Edge WebView2 Runtime, which QuickMail uses to show messages, is missing from a PC, QuickMail now says so as it starts and offers to open Microsoft's download page. It used to open and then stop with "An unexpected error occurred", which didn't say what was wrong. (#1213)
- Dates follow your Windows regional format. The message list always showed dates month first, such as 11/26/2026, even where Windows is set to show 26/11/2026. It now uses the short date and time from your Windows region settings, including any you have changed yourself. Today's messages show the time the way your region writes it, such as 2:04 PM or 14:04, instead of 2:04P. The calendar, meeting invitations, the address book, watched conversations, connection diagnostics and the time rules last ran follow your region too, and a meeting's time no longer reads as "at P". (#1110)
- Report a Bug now says, at the top of the window, that reports are filed as public issues on GitHub that anyone can read, and asks you not to include email addresses, names or message content. The Summary box and the Preview carry the same notice, and Alt+P moves to the Preview. (#1108)
- **Deleting a saved view from the folder tree deletes the view.** Choosing Delete Folder on a view under **Views**, or pressing **Delete** on it, said the account was not connected and named an account of all zeros. It now asks whether to delete the view, and deletes only the view: its folders and their mail stay where they are. On a view, the context menu item reads **Delete View**. **Delete** on All Inboxes, an account or a heading now says why it can't be deleted instead of trying or doing nothing, and so do Set as Archive Folder and Use Automatic Archive Folder on a view. Deleting a folder from where it's listed under a view also takes it out from under its account right away. (#1102)
- **Edit and Save work in the View Manager.** In **View → Views → Manage Views…**, **Edit** stayed unavailable after you selected a view, so Tab went past it and there was no way to change a view or add a folder to it. Edit and Save now work, so the steps in the User Guide for adding a folder to a view work too. After Save, you're back at the view's details, which list its folders, and focus is on Edit. In the edit panel, Save is now **Alt+V** and Cancel **Alt+N**; **Alt+S** stays with Set…, the keyboard shortcut button. **Delete** in the View Manager now asks first, the same question as the folder tree; after it, focus is on the next view in the list. Deleting the view you're in now also leaves it, as Clear View does. For a view made from a combined folder such as All Inboxes, which can't have a folder added, Save now says so and offers to replace the combined folder or save a new view, instead of offering to add the folder and then replacing the combined folder anyway. A view of search results can't be replaced by a folder at all, so for one of those Save offers only a new view. A new view saved this way keeps the name and day limit you typed. The View Manager's buttons are read by the labels they show, such as "Edit" rather than "Edit selected view". (#1102)
- A menu opened from the keyboard stays on its first item. Pressing Alt+H could open the Help menu on its first item and then jump to another one, such as About QuickMail, when the mouse pointer happened to rest where the menu opened. The same could happen in the other menus and in menus opened with Shift+F10. A mouse pointer that has not moved no longer chooses a menu item; move the mouse and it works as before. (#1121)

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
