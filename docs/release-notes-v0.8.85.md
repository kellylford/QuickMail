# QuickMail v0.8.85 Release Notes

## Changed

- Ctrl+F4 closes a message window, as Ctrl+W and Escape do. It works from the message body too.

## Fixed

- All Mail, an account's own All Mail and saved views that cover several folders no longer drop messages that are still on the server. This could happen on IMAP accounts when the last message to reach a folder was not the newest by date, such as one moved in from another folder. A folder's newest message could show for a moment when QuickMail started and then disappear. When you refresh with F5, messages deleted in another mail program now also leave these views, including older ones. This check covers IMAP and Microsoft 365 accounts. It does not cover Sent, Drafts, Trash or Junk folders, or POP3 accounts.
- Messages you delete or archive no longer come back to the list for a moment when new mail arrives, when you refresh with F5, or when you open another view before the server has finished. Mail that arrives during a refresh stays in the list.
- A saved view no longer leaves out a new message that arrives while the view is loading.
- New mail that these views fetch is no longer lost from the list after you clear a search or change the filter.
- In Gmail accounts, when a message you have open is archived in another mail program, it now stays open and selected in All Mail.
- In All Mail, an account's own All Mail and saved views, F5 now also shows messages as read when you read them in another mail program. In Microsoft 365 accounts, it also shows messages as unread when you marked them unread there. Also, the "Synced" time is updated by a periodic check that finds nothing new.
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
