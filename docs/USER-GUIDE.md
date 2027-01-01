# QuickMail User Guide

QuickMail is a keyboard and screen reader friendly email program for Windows. Gmail, iCloud, Outlook.com, Microsoft 365, and IMAP/SMTP providers in general are all supported.

---

## Contents

- [System Requirements](#system-requirements)
- [Installing and Updating QuickMail](#installing-and-updating-quickmail)
- [Release History](#release-history)
- [Accounts](#accounts)
- [For Microsoft 365 Administrators and Tenant Owners](#for-microsoft-365-administrators-and-tenant-owners)
- [Main Window](#main-window)
- [Reading Mail](#reading-mail)
- [Composing Mail](#composing-mail)
- [Pictures](#pictures)
- [Address Book](#address-book)
- [Grab Addresses from a Message](#grab-addresses-from-a-message)
- [Flags](#flags)
- [Mail Rules](#mail-rules)
- [Saved Views](#saved-views)
- [Startup](#startup)
- [Calendar](#calendar)
- [What Syncs and What Doesn't](#what-syncs-and-what-doesnt)
- [Working Offline](#working-offline)
- [Moving Your Settings to Another Computer](#moving-your-settings-to-another-computer)
- [Notifications](#notifications)
- [Sounds](#sounds)
- [Tools Menu](#tools-menu)
- [Connection Diagnostics](#connection-diagnostics)
- [Data Folder and Command-Line Options](#data-folder-and-command-line-options)
- [Reporting Issues](#reporting-issues)
- [Settings](#settings)
- [Themes](#themes)
- [Message List Fields](#message-list-fields)
- [Screen Reader Announcements](#screen-reader-announcements)
- [Keyboard Shortcuts](#keyboard-shortcuts)

---

## System Requirements

- Windows 10 (1703 or later) or Windows 11
- Microsoft Edge WebView2 Runtime (the installer adds this automatically when missing; included with Windows 11 and current Windows 10). If it is missing, QuickMail says so when it starts, offers to open Microsoft's download page, and then closes. On that page, choose **Download WebView2**, run the file it downloads, and start QuickMail again. To check whether it is installed, look for **Microsoft Edge WebView2 Runtime** in Settings, Apps, Installed apps.
- An email account. QuickMail supports Microsoft 365 / Exchange Online and Outlook.com (through Microsoft 365 directly), Gmail, iCloud, and any standard IMAP/SMTP provider. Work or school Microsoft 365 accounts may first need approval from an organization administrator — see [For Microsoft 365 Administrators and Tenant Owners](#for-microsoft-365-administrators-and-tenant-owners).

---

## Installing and Updating QuickMail

QuickMail installs with a standard setup wizard and then keeps itself up to date. The guiding principle is that **you are in control**: the defaults are designed to keep you current with no effort, you are told when a new version has been installed, and every part of the automatic behavior can be turned off — QuickMail never stops you from updating manually instead.

### Which download do you want?

Most people want **QuickMail-win.msi**. Choose it unless you know your PC has an ARM processor.

If your PC has a Snapdragon processor — the Surface Laptop and Surface Pro models sold with Snapdragon X chips, and similar machines from other manufacturers — choose **QuickMail-win-arm64.msi** instead. It is built specifically for those processors and runs noticeably faster on them.

To check which you have: open **Settings → System → About** and read **System type**. "ARM-based processor" means the ARM64 download; anything else means the regular one.

If you are unsure, take the regular **QuickMail-win.msi**. It works on every supported PC, including ARM ones — just not as quickly on those. The ARM64 download will not start at all on a non-ARM PC, so that is the guess worth avoiding.

The two versions are otherwise identical: same features, same settings, same data.

### Installing for the first time

1. Download **QuickMail-win.msi** — or **QuickMail-win-arm64.msi** for a Snapdragon PC, as described above — from the [releases page](https://github.com/kellylford/QuickMail/releases) and run it.
2. The setup wizard walks through a welcome page, the license agreement, and installation. QuickMail installs for the current user only — no administrator permission is needed. If the WebView2 component QuickMail uses to display mail is missing from your PC, setup adds it automatically.
3. A Start Menu entry is created. The first time QuickMail starts, it asks whether to also add a desktop shortcut — either answer is remembered, and you can change your mind anytime in **Settings → General** under **Desktop Shortcut**.

### Installing with winget

QuickMail is also in the Windows Package Manager, usually called **winget**. winget is a program built into Windows 10 and 11 that installs other programs from a single typed command: no web page to find, no file to download, and no setup wizard to step through. It downloads the same installer as the releases page, picks the right version for your computer, whether it has an Intel, AMD or ARM processor, and installs it for your account with no administrator permission needed.

If you have never used winget, here is the whole process, start to finish.

1. **Open a command window.** Press the Windows key, type `terminal`, and press Enter. That opens Windows Terminal, and focus is on a line waiting for a command. (Typing `cmd` or `powershell` instead works just as well. So does pressing Windows+X and then I.) You do not need to run it as administrator.
2. **Type the command and press Enter:**

   ```
   winget install quickmail
   ```

   You can also copy the command from here and paste it with Ctrl+V. `winget install KellyLford.QuickMail` is the package's full name and does the same thing.
3. **Agree to the terms, the first time only.** The first time you use winget, it shows a few lines about the Microsoft Store's terms and then waits at `Do you agree to all the source agreements terms?`, on a line reading `[Y] Yes  [N] No:`. Type `Y` and press Enter. winget remembers your answer and never asks again. To skip the question, run `winget install quickmail --accept-source-agreements` instead.
4. **Wait for it to finish.** winget says it found QuickMail, notes that the program is licensed to you by its owner, then downloads and installs it, which takes a minute or so. A small installer progress window, titled **Windows Installer** and then **QuickMail**, appears briefly and closes on its own; it needs nothing from you. It is done when the last line says `Successfully installed` and the command prompt returns. A screen reader may not read the progress as it changes; reading the window's text once the prompt is back shows the result.
5. **Start QuickMail** from the Start menu, like any other program, and close the command window with Alt+F4 or by typing `exit`.

If Windows says `winget` is not recognized, your copy of Windows is missing it. Install **App Installer** from the Microsoft Store, which is the program that provides winget, and try again. If winget says it found no package, check the spelling of `quickmail`.

You only need winget once. After that, QuickMail updates itself exactly as described in [How updating works](#how-updating-works), so the version winget lists can be older than the one you are running. That is expected, and `winget upgrade --all` leaves QuickMail alone for that reason. To remove it, use **Settings → Apps** or `winget uninstall quickmail`; either way you are asked about your data as described in [Uninstalling](#uninstalling).

### If you already have QuickMail installed

Versions before 0.8.0 used a different installer, so moving onto the self-updating track takes one manual step:

1. Uninstall your current QuickMail from **Settings → Apps**. When the uninstaller offers to delete your data, choose **No**.
2. Download and run **QuickMail-win.msi** as described above.
3. Start QuickMail. All of your accounts, settings, contacts, rules, templates, saved views, and cached mail are exactly as you left them — your data lives in a separate location the installer never touches, and passwords stay safely in Windows Credential Manager.

### Moving to the ARM version on a Snapdragon PC

If you have been running the regular QuickMail on a Snapdragon PC, you can switch to the ARM version to get better speed and battery life. QuickMail will not make this switch for you — automatic updates stay on the version you installed — so it is a one-time manual change.

QuickMail mentions this once when it notices it is running on an ARM PC, and the **Help** menu then keeps a **Get the ARM Version** entry that brings you back to this section, where step 2 links to the download. That entry appears only on ARM PCs running the regular build; you can also reach it from the command palette. To switch:

1. Uninstall QuickMail from **Settings → Apps**. When the uninstaller offers to delete your data, choose **No**.
2. Download and run **QuickMail-win-arm64.msi** from the [releases page](https://github.com/kellylford/QuickMail/releases).
3. Start QuickMail. Everything is as you left it, for the same reason as above — your accounts, settings, and mail are stored separately from the program itself.

**Do not skip step 1.** Running the ARM installer on top of a regular QuickMail of the same version does not replace it — Windows treats the two as separate programs, leaves the regular one in place, and reports success. QuickMail keeps starting exactly as before, so nothing tells you the switch did not happen. Uninstalling first is what makes it work.

To confirm the switch worked, open the **Help** menu after restarting. **Get the ARM Version** is gone once you are on the ARM version, so if it is still listed, you are still running the regular build.

If it is still listed, the ARM installer did not replace anything. Uninstall QuickMail from **Settings → Apps** — choosing **No** again when asked about your data — and then start over from step 1. Do not try to judge this from **Settings → Apps** itself: both builds report the same name and the same version number there, and only one QuickMail entry is ever listed, so it looks identical whichever one you have. The **Help** menu is the reliable check.

From then on, automatic updates keep you on the ARM version. This is a one-time step — there is nothing further to do, and no need to repeat it for future releases.

### How updating works

Each time QuickMail starts, it quietly checks for a newer release in the background. The top entry of the **Help** menu always shows the result — **"No updates available — running version X.Y.Z"** or **"Update available: vX.Y.Z"** — so you can confirm where you stand at any moment.

When an update is found, QuickMail announces it once, downloads it quietly in the background, and installs it automatically the next time you exit and reopen the app. There is no download page, no installer to run, and no security warning — and nothing interrupts what you are doing.

If you would rather not wait for your next restart, activate the Help menu update entry. The **QuickMail Update** dialog offers three choices:

- **Restart to Update** — applies the update immediately and reopens QuickMail.
- **See what's new** — opens that version's release notes in your browser.
- **Exit** (or Escape) — closes the dialog; the update still installs on your next normal restart.

So you always know when a version change has happened, the first start after an update shows a **QuickMail Update Installed** dialog confirming the new version, with the same **See what's new** link. Press **Exit** or Escape to dismiss it; it appears only once per update.

An update never touches your mail, accounts, or settings.

### Staying in control

Two settings in **Settings → Advanced**, under **Updates**, put the whole mechanism under your control:

- **Download and install updates automatically** — on by default. Turn it off and QuickMail returns to notification-only behavior: the Help menu still tells you when a new version exists and takes you to the download page, but nothing is downloaded or installed unless you do it yourself. The change takes effect the next time QuickMail starts, and you can turn it back on whenever you like.
- **Show a message after an update has been installed** — on by default. Turn it off to skip the QuickMail Update Installed dialog; the Help menu entry still reflects your current version.

### The portable version

`QuickMail.exe` on the same releases page — or `QuickMail-arm64.exe` for a Snapdragon PC — is a single-file version that runs from anywhere with no installation — nothing is written to Program Files or the registry, and it never updates itself. The Help menu tells you when a new version is available; updating is a manual download of the new exe, replacing the old one. Your data is shared with an installed copy, so you can move between the two freely.

### Uninstalling

Remove QuickMail from **Settings → Apps** as usual. About ten seconds after the app is removed, or longer if Windows is busy with another installation, QuickMail asks whether to also delete your data — accounts, settings, contacts, rules, templates, saved views, cached mail, and saved passwords. Choose **No** (the default) to keep everything, so reinstalling later picks up exactly where you left off; choose **Yes** to remove it all.

Running a newer installer over the QuickMail you have is an upgrade, not an uninstall, so nothing is asked and your settings, including start at sign-in, stay as they were. (Updates QuickMail installs by itself never involve this.) That holds from version 0.8.53 on; if you run the 0.8.53 installer over an older copy and it asks about your data, choose **No**, and if **Start QuickMail automatically when I sign in to Windows** is off afterwards, turn it back on in **File → Settings → Startup**.

---

## Release History

Every version of QuickMail has release notes saying what was added, changed and fixed in it. They are all on the web, newest first, at [QuickMail Release History](https://kellylford.github.io/QuickMail/releases.html).

Each version has its own page there, and every page links to the versions either side of it, so you can read back as far as you like. The list starts with version 0.5.0 in May 2026.

To find out which version you are running, open **Help → About QuickMail**. The same window lists the people who have contributed to QuickMail. If you installed QuickMail with the installer, it updates itself, so you are normally on the newest version already.

The same notes are on each version's own page on GitHub, alongside that version's downloads, at [github.com/kellylford/QuickMail/releases](https://github.com/kellylford/QuickMail/releases).

---

## Accounts

Adding an account, changing one, testing it, and removing it all happen in **Manage Accounts**. Open it from **File → Manage Accounts…**, from the **Accounts** button on the toolbar, or from the Command Palette (**Ctrl+Shift+P**) by choosing **Manage Accounts**. It has no keyboard shortcut of its own to begin with; you can give it one under **File → Settings → Keyboard Shortcuts**.

Manage Accounts opens with the first account in the **Accounts** list selected and focused — or, when you open it from an account's **Account Settings…**, that account — so **Delete** and **Set Default** act on the account you hear, and you can arrow through the others right away. **New**, **Delete**, and **Set Default** sit below the list; the settings for whichever account is selected fill the rest of the window; **Save**, **Test Connection**, and **Close** are at the bottom, and Tab reaches them in that order, so **Close** is the last stop in the window. **Enter** in a text field saves, and **Escape** closes the window. If you have changed the selected account's settings or signature without saving, **Escape**, **Close** and the window's close box first ask whether to save the changes: **Yes** saves them and closes, **No** closes without saving, and **Cancel** goes back to the window. The **Sync contacts**, **Sync calendar** and shared-mailbox notification check boxes take effect as you change them, so they never need saving. Removing an account with **Delete** (**Alt+D**) always asks first, and afterwards the next account in the list is selected. If you delete your last account, there is nothing left to land on, so focus goes to **New** (**Alt+N**). While you have no accounts, the **Accounts** toolbar button, **File → Manage Accounts…** and the Command Palette open Add Account directly instead of this window; on a new install, that is also where **Import Settings…** (**Alt+I**) is, for bringing your settings from another computer (see *Moving Your Settings to Another Computer*).

For most accounts you need three things: your provider, your email address, and your password. QuickMail knows the server settings for the providers it lists, and looks them up for the ones it does not.

### Choosing a provider

**Provider** is the first field in the Add Account dialog, because what you choose there fills in everything below it. The list holds:

- **Other (enter settings manually)** — where the list starts, and what you use for any provider QuickMail has no entry for
- **Gmail**
- **Gmail (sign in with Google)** — only when you have turned Google sign-in on; see [Gmail (Google Account)](#gmail-google-account)
- **Outlook.com / Microsoft 365**
- **Yahoo Mail**
- **iCloud Mail**

**Other** comes first rather than last so that Down arrow reaches the rest from where the dialog puts you. Choosing a provider announces what it did — "Gmail settings applied", or the app-password requirement where the provider has one. Choosing **Other** tells you to enter your server settings under Advanced settings, and opens that section for you.

Often you need not touch the list at all: typing an address at one of these providers selects it for you. Correcting the address afterwards drops the provider again, so an address you have retyped is never saved against the previous provider's servers.

A provider is fixed when the account is created. Manage Accounts shows it as text at the top of the account's settings rather than as a list you can change — to move an account to a different provider, remove it and add it again.

### Adding an account

The first time QuickMail starts, with no accounts yet, the Add Account dialog opens by itself. After that, press **New** in Manage Accounts. Add Account opens with focus on the **Provider** list. On a new install it also has an **Import Settings…** button (**Alt+I**), just above the buttons at the bottom, for bringing your accounts from another computer instead; QuickMail mentions it when the dialog opens. If you close Add Account without adding anything, focus goes to the **Accounts** button on the toolbar (read as "Manage email accounts") — press Enter there when you are ready. Until you have an account, the toolbar button, **File → Manage Accounts…** and the Command Palette all open Add Account rather than Manage Accounts.

1. Choose your **Provider** — or skip to step 2 and let your address choose it.
2. Tab to **Email address** and type it. Leaving this field is also what starts the settings lookup for an address QuickMail does not already know; see [Automatic settings lookup](#automatic-settings-lookup).
3. Tab to **Password** and enter it. Gmail, Yahoo Mail, and iCloud Mail all need an **app password** rather than your ordinary account password; QuickMail says so above the box and links to the page where you create one. Microsoft accounts have no password box at all — a **Sign in with Microsoft** button stands in its place.
4. **Account name** and **Sender display name** are both optional. Leave the account name blank and the account is labelled with your email address, which is what most people want; give it a name when you have two accounts at the same provider. The sender display name is the name recipients see on messages you send.
5. **Sync contacts from this account** and **Sync calendar from this account** appear for iCloud accounts and for accounts that sign in — Microsoft, and Gmail when you choose Google sign-in. Check them *before* signing in, so the permission can be part of the same sign-in. (A Gmail account using an app password has no contact or calendar sync, so the boxes do not appear.)
6. Press **Add Account**.

The account is saved, and the dialog says so — "*account name* added.", using your email address when you left the name blank — with two buttons in place of the form:

- **Add another account** (**Alt+N**) opens an empty form for the next one.
- **Done** (**Alt+D**) closes Add Account and Manage Accounts together, and puts you on the new account in the **Accounts** list, where QuickMail is already connecting to it. Focus starts on **Done**, so Enter finishes; Escape, or closing the window, does the same, since the account is already saved. If contact or calendar sync could not be turned on for the new account, QuickMail says so once it has finished trying.

Either way you are not taken back through the settings you just typed. To change them later, open Manage Accounts and choose the account.

Whether that permission really is part of the same sign-in depends on the account. Google sign-in folds it in, and so does a personal Outlook.com account set to connect over **Microsoft 365 (Graph)** — one screen lists mail, contacts, and calendar together. A work or school Microsoft account asks separately once the account is added, on purpose: organizations that restrict what their users may approve would turn one over-asking screen into a failed sign-in, and no account at all.

Server names, ports, and SSL settings are behind **Advanced settings**, an expander that stays closed unless you need it. Tab reaches its header before its contents, so one keystroke moves past the whole thing. **Alt+V** goes to the header from any field and opens the section if it is closed. Press **Alt+V** or **Space** on the header to open or close it. Once you open the section, it stays open when QuickMail finds the settings for your address. **Sign in with Microsoft** and **Sign in with Google** come last in the form, after Advanced settings and everything inside it — signing in is the last thing you do, so it is the last field you tab to. The same is true in Manage Accounts.

The buttons at the bottom follow the form in the order you see them: **Add Account**, **Test Connection**, then **Cancel** as the last stop in the dialog. **Enter** in a text field adds the account, and **Escape** cancels.

If something required is missing, **Add Account** does not close the dialog. It says what is missing and moves focus to the field that needs attention — the email address, the password, or, when there are no server settings at all, the **IMAP host** with Advanced settings opened for you.

### Automatic settings lookup

If you type an address QuickMail does not recognize — a work or university address, for example — it looks the settings up when you leave the Email field. You hear "Looking up settings for *yourdomain*" while it runs, then one sentence when it finishes: the servers QuickMail settled on and where they came from, or that nothing was found.

QuickMail tries, in order:

1. Its built-in list of providers. Instant, offline, and nothing leaves your computer.
2. Mozilla's public autoconfig database — the one Thunderbird uses. Only the **domain** is sent, never your address.
3. Your domain's own **Autodiscover** service, the same one Outlook uses. Your address is sent to your own mail provider's server.
4. Your domain's public DNS records — its MX record and its autodiscover entry — which say where its mail is actually delivered. Only the **domain** is sent.

Step 4 matters for business mail. Most Microsoft 365 and Google Workspace customers use their own domain — `you@yourcompany.com` — and publish nothing that steps 2 and 3 can read. Without it, a perfectly ordinary work account ends at "enter your IMAP host", for an account that has no IMAP host to enter: the way in is a sign-in. When your domain's mail is delivered to Microsoft, QuickMail selects **Outlook.com / Microsoft 365** and offers **Sign in with Microsoft**; when it is delivered to Google, it selects **Gmail**.

When the address signs in with Microsoft, QuickMail also says that no password is needed. If you are in **Password** by then, the box stays until you leave it, and nothing you typed in it is kept.

This step reads where your mail *goes*, rather than who your organisation is with. That distinction matters: a domain keeps its Microsoft account long after its mail has moved elsewhere, and plenty of companies run their own mail while using Microsoft 365 for everything else. Asking the first question would put Microsoft's servers on an account that is not on Microsoft's mail, and your password would be rejected. If QuickMail still gets it wrong, change the **Provider**, or open **Advanced settings** and enter your own servers.

Settings that arrive over the network are never accepted unless they are encrypted, so a lookup can never quietly hand your password to a server that would take it in the clear. Servers you type yourself are your own business and are left alone.

When nothing is found, **Advanced settings** opens automatically so you can type the settings yourself, and you hear why. Focus stays where you are: the lookup finishes a moment after you have moved on, usually into **Password**, and moving you then would send whatever you were typing into the wrong field. **Add Account** takes you to the **IMAP host** field if you press it with no server settings. The message also names the way out for a work or school Microsoft 365 account, which has no IMAP host to type: choose **Outlook.com / Microsoft 365** as the provider and sign in.

To turn off steps 2, 3, and 4, set `AutoDiscoverOnline = off` in `config.ini`. The built-in provider list keeps working either way.

### Entering settings yourself

Choose **Other**, or open **Advanced settings** for any provider, to enter:

- **Login username** — leave this blank unless your mail server logs in under a different name than your email address. See [When your login is not your email address](#when-your-login-is-not-your-email-address).
- **Connection method** — Standard IMAP/SMTP, Microsoft 365 (Graph) for Microsoft accounts, and POP3/SMTP when you have turned POP3 on. The incoming fields below follow whichever you choose; see [POP3 accounts](#pop3-accounts).
- **IMAP host**, port, **Use SSL** (port 993), and whether to accept invalid certificates — or **POP3 host**, port and **Use SSL** (port 995) for a POP3 account
- **SMTP host**, port, implicit SSL on connect (port 465 — leave it unchecked for STARTTLS on port 587), and whether to accept invalid certificates
- **Authentication** — Password or Microsoft, plus Google when you have turned Google sign-in on (or when the account already uses it)
- Your **Signature**, which is added to the end of new messages, replies, and forwards, below a line reading "-- ". A new message starts with two empty lines above that line, and the cursor is on the first of them, so what you type stays apart from the signature.

Advanced settings opens by itself in the two cases where you have no choice but to use it: when you choose **Other**, and when a settings lookup finds nothing.

Anything you enter here is yours to keep. Once you have changed a server field — a host, a port, or an SSL setting — no provider match and no later lookup overwrites it.

There is one exception, and it applies only to accounts you have never saved in Manage Accounts. At startup, if such an account points at a server QuickMail ships settings for, on the exact port QuickMail publishes for that server, and the encryption setting disagrees with the published one, the encryption setting is corrected. That pairing cannot work — implicit SSL against a STARTTLS port fails every send about a second after you press the button — so leaving it alone would only preserve a broken account. One of those servers on any other port is left exactly as you set it, and once you have saved an account yourself nothing touches it again.

### When your login is not your email address

For almost every account these are the same thing, and the **Login username** box under **Advanced settings** stays empty.

They come apart when your mail provider keeps a separate account name. An iCloud mailbox that receives mail at your own domain still signs in under the Apple ID; some hosted servers want a bare user name rather than a full address. In that case:

- **Email address** is your real address — `you@yourdomain.com`. This is what recipients see in the From line of everything you send, so it has to be an address that works.
- **Login username** is what the server wants at sign-in — the Apple ID, the bare name, whatever your provider told you.

Putting the login name in the **Email address** box instead sends mail with a From line that is not an address, and servers reject it. QuickMail will not save an account whose email address is missing its domain; the message points you at the **Login username** box.

If you already had an account set up that way, QuickMail copies the login name into **Login username** for you the first time it starts after the update — so when you correct the **Email address**, the login that was working goes on working. You only need to enter the address.

### Testing a connection

**Test Connection** is on both the Add Account dialog and Manage Accounts, so it is as useful on an account that has stopped working as on one you are still setting up. In Manage Accounts it appears as soon as an account is selected.

QuickMail checks **incoming and outgoing mail separately** and reports both — "IMAP: OK. SMTP: OK." A failure names its own side and gives the reason, so a working inbox with a misconfigured send server is caught here rather than the first time you try to send. Neither check waits longer than 30 seconds; one that runs out of time reports that it timed out rather than leaving you waiting.

Microsoft 365 accounts are tested too, by asking Microsoft for the signed-in mailbox: "Microsoft 365 connection successful." Sign in first, so there is an account to test.

The result is announced and stays on screen as status text near the buttons. In the Add Account dialog the button disables itself while the test runs, and focus returns to it when the result arrives.

### If the server's certificate could not be checked

"QuickMail did not connect because it could not check whether the server's certificate has been revoked" means that the certificate had no other problem, but QuickMail could not find out whether it had been withdrawn. QuickMail does not connect without that check.

The cause may be on your computer or network rather than at your mail provider:

- **Antivirus mail scanning.** Some antivirus programs read encrypted mail by putting their own certificate in place of the server's, and that certificate may give no way to check it. Look in the antivirus program's settings for mail scanning or a mail shield, turn off scanning of encrypted (SSL or TLS) connections, and use **Test Connection** again. If it makes no difference, turn it back on.
- **A network that blocks the check.** A firewall, or a work, school or hotel network, can stop it. Try another network, such as your phone's hotspot.

Mail you send in the meantime waits in the Outbox, and goes out once QuickMail can connect.

### Microsoft 365 / Outlook.com

QuickMail signs in to Microsoft mailboxes rather than asking for a password — work or school **Microsoft 365 / Exchange Online** accounts and personal **Outlook.com / Hotmail / Live.com** accounts alike.

1. In the Add Account dialog, set **Provider** to **Outlook.com / Microsoft 365** — or just type your address, which selects it for you. The password box disappears; Microsoft accounts sign in instead.
2. Activate **Sign in with Microsoft** — the last field in the dialog, after Advanced settings. A Microsoft sign-in window opens inside QuickMail. Sign in and approve the permissions QuickMail requests; the window closes itself and returns you to the dialog.
3. Activate **Add Account**.

Sign in as **the same address you typed** into the account. If the account you sign in with does not match, QuickMail warns you and keeps the address you entered rather than silently switching to a different mailbox — this matters most in organizations where an administrator signs in at the approval screen.

**Work or school accounts connect through Microsoft 365 directly** (the Microsoft Graph service), so there are no server names or ports to enter. QuickMail arranges that for you: an address on your organization's own domain — anything other than outlook.com, hotmail.com, live.com, msn.com, or passport.com — moves onto that connection method as you type it. The reason is that most organizations have never approved the separate IMAP and SMTP permissions, and many switch IMAP off altogether, so a work account left on IMAP ends its sign-in at "your administrator needs to make a change" for a mailbox that signs in perfectly well the other way.

**Personal Outlook.com, Hotmail, and Live.com accounts** connect over IMAP with the same Microsoft sign-in. There is no organization involved and nothing to approve, so this route needs no change.

You can also choose for yourself. Open **Advanced settings** and use the **Connection method** list to pick **Standard IMAP/SMTP** or **Microsoft 365 (Graph)**; choosing Graph announces that IMAP and SMTP settings are not required, and choosing IMAP fills the Outlook server settings back in. This choice is fixed when the account is created — to change it later, remove the account and add it again.

> **Work or school accounts may need your administrator's approval first.** Many organizations require an administrator to approve a new app for the whole organization before anyone can sign in. If your sign-in ends at a **"needs admin approval"** message with no way to continue, QuickMail is working correctly — your organization has not yet approved it. Send your IT administrator to [For Microsoft 365 Administrators and Tenant Owners](#for-microsoft-365-administrators-and-tenant-owners); once they approve QuickMail, sign-in works normally. Personal Outlook.com accounts are not affected and need no approval.
>
> If an administrator signs in at that approval screen, they can approve QuickMail for the whole organization there (there is a "consent on behalf of your organization" option). Because the administrator's account is not the one you were adding, QuickMail leaves your account unchanged and **offers to sign you in again as yourself** — choose **Yes** to finish connecting. An administrator can also approve QuickMail ahead of time without this back-and-forth via **Help → Grant Admin Consent for Your Organization** or the administrators section above.

To bring this account's contacts into your address book, check **Sync contacts from this account** before signing in. See [Syncing Contacts from Your Accounts](#syncing-contacts-from-your-accounts).

To show this account's calendar in the Calendar view, check **Sync calendar from this account**. See the [Calendar](#calendar) section for details.

### Gmail (Google Account)

**Use a Gmail app password.** Google sign-in is currently blocked for new QuickMail accounts, so an app password is what works today, and it is what QuickMail selects when you choose Gmail or type a Gmail address.

1. Turn on 2-Step Verification for your Google account at **myaccount.google.com/security** — app passwords are not offered until you do.
2. Create an app password at **myaccount.google.com/apppasswords**. Google gives you a 16-character password. The Add Account dialog links straight to this page.
3. In QuickMail, choose **Gmail** (or type your Gmail address), enter the 16-character app password, and activate **Add Account**.

Enter the app password, not your regular Google password. Gmail's server settings fill in automatically.

App passwords are not offered if your account is enrolled in Google's Advanced Protection Program. This route gives you full mail — send, receive, folders, search — but not Google calendar or contact sync, which need the Google sign-in described below and available only to accounts authorized before Google closed it.

#### Google sign-in, for accounts authorized before it closed

Google stopped granting QuickMail new authorizations, so for most people the sign-in route can only end in a refusal — which is why QuickMail no longer offers it by default. If your Google account was authorized before that happened, it still works, and you can turn the option back on:

1. Open **File → Settings**, go to the **Advanced** tab, and check **Sign in with Google for Gmail accounts**. Select **Save**.
2. Restart QuickMail. The setting is read at startup.

You now have a **Gmail (sign in with Google)** entry in the **Provider** list, sitting directly below plain **Gmail**, and a **Google OAuth (Gmail)** choice under **Advanced settings** → **Authentication**.

Choose **Gmail (sign in with Google)** and there is no password box at all — Gmail's servers fill in as usual and a **Sign in with Google** button takes the password's place. Activate it; your browser opens to a Google sign-in page. Complete the sign-in, grant QuickMail permission to read and send mail, then close the browser window and activate **Add Account**.

If you would rather not use the Settings dialog, the same switch is `GoogleAuth = true` under `[features]` in `config.ini`, or `--feature GoogleAuth` on the command line.

**Accounts you already have are not affected by this setting.** A Gmail account that already signs in with Google keeps working whether the setting is on or off, keeps syncing mail, contacts, and calendar, and still shows **Google OAuth (Gmail)** as its authentication in Manage Accounts. The setting governs only whether the option is *offered* when you set an account up.

To bring this account's contacts into your address book, check **Sync contacts from this account** before signing in — for Google this is folded into the same sign-in consent. See [Syncing Contacts from Your Accounts](#syncing-contacts-from-your-accounts).

To show this account's calendar in the Calendar view, check **Sync calendar from this account** — Google's calendar permission is part of the same sign-in. See the [Calendar](#calendar) section for details.

With Google sign-in you may see a message that no password was saved for the account. This is expected — Gmail signs in through your Google account rather than a stored password, so there is no password to save. The sign-in itself is stored securely in Windows Credential Manager and refreshes automatically.

Google also shows a warning that QuickMail is an unverified app, and may end the sign-in with **"This app has been blocked."** That message means your account is not one of the ones authorized earlier, and no setting in QuickMail can change it — Google's app-verification process can take several weeks and may require an expensive third-party security assessment. The app password route above is the reliable path.

### Yahoo Mail

Choose **Yahoo Mail** or type your Yahoo address (`@yahoo.com`, `@ymail.com`, `@rocketmail.com`, and the regional variants).

**App password required.** Yahoo does not accept your regular account password from third-party mail apps. Generate one at **login.yahoo.com/account/security** under App passwords, and enter it in the Password field. QuickMail links to that page when Yahoo is selected.

### iCloud

Choose **iCloud Mail** or type your iCloud address (`@icloud.com`, `@me.com`, or `@mac.com`) — QuickMail fills in Apple's server settings automatically.

**App-specific password required.** Apple does not allow third-party apps to use your Apple ID password directly. Generate an app-specific password at **appleid.apple.com** (Sign-In & Security → App-Specific Passwords) and enter it in the Password field. QuickMail shows a reminder above the password box, with a link to that page.

To bring in your iCloud data, check **Sync contacts from this account** and/or **Sync calendar from this account** — QuickMail uses the same app-specific password for both, so there's nothing else to set up. iCloud **contacts** are read-only; iCloud **calendars** you can also add, edit, and delete single (non-repeating) appointments on. See [Syncing Contacts from Your Accounts](#syncing-contacts-from-your-accounts) and the [Calendar](#calendar) section for details.

### POP3 accounts

Some mail services offer POP3 and nothing else. QuickMail can collect mail over POP3 and send over
SMTP as usual — but POP3 works differently enough from IMAP that it is worth reading this section
before you choose it.

**Turning it on.** POP3 is off until you ask for it. In **File → Settings** (Ctrl+comma), open the
**Advanced** tab, and under **Account Types** check **Offer POP3 when adding an account**. It takes
effect the next time QuickMail starts. (Equivalently, `Pop3Backend = true` under `[features]` in
`config.ini`, or `--feature Pop3Backend` at launch — they are the same switch, so there is no need to
set more than one.)

**Adding the account.** Add it as you would any other: **New** in Manage Accounts, then open
**Advanced settings** and choose **POP3/SMTP** under **Connection method**. The **Incoming Mail
(POP3)** fields replace the IMAP ones. Gmail, Outlook.com and Yahoo Mail fill in their POP3 server
for you; for anything else, type the server, port and security yourself. iCloud is not offered a POP3
server because Apple does not run one — iCloud is IMAP only.

Two things most services require before POP3 will answer at all: POP3 switched on in the service's
own web settings, and — for Gmail and Yahoo — an app password rather than your account password.

**What is different from IMAP:**

- **Messages are downloaded whole and kept on this computer.** Reading a message, opening its
  attachments, searching, and saving the original message all work with no network.
- **Every folder shows all the mail it holds.** The [Sync Range](#sync-range) doesn't hide older
  mail in a POP3 account's folders, since this computer is where that mail is kept.
- **Inbox, Sent, Drafts and Trash belong to QuickMail, and so do any folders you add.** A POP3
  server has no folders to show, so these are QuickMail's own. You can create folders of your own
  — to file a mailing list, say — and move, copy and delete them, and point rules at them,
  exactly as on an IMAP account (see [Creating Folders](#creating-folders)). They exist only on this
  computer. Deleting one moves its mail, and the mail in any folders inside it, to Trash. The four
  built-in folders cannot be moved or deleted; QuickMail says so if you try.
- **Read and unread, flags, and moves between folders stay on this computer.** POP3 has nowhere
  on the server to record them, so another mail program reading the same mailbox will not see them.
- **New mail arrives on the sync interval**, not the moment it lands. POP3 has no equivalent of the
  live connection QuickMail holds open for IMAP, so there is no instant notification.
- **Sending is unchanged.** A POP3 account sends over SMTP exactly like an IMAP one, and a copy of
  each sent message is filed in QuickMail's own Sent folder.

**Keep mail on the server after downloading.** This is checked by default, and while it is checked
QuickMail never deletes anything from your mail service: collect mail here and it is still there for
your phone, webmail, or anything else you use.

Clear it and QuickMail removes each message from the server once it is safely stored here — the
classic POP3 behaviour, and the reason POP3 has the reputation it has. **This computer then holds the
only copy**, so think about backups before choosing it. You can change the setting later in Manage
Accounts. Clearing it also applies to mail collected earlier, as POP3 programs have traditionally
worked: on the next collection QuickMail removes the server copies of messages it already downloaded
— every one of them is already stored here, so nothing is lost, but if your phone or another program
has not collected that mailbox yet, leave the setting checked until it has.

Either way, deleting a message in QuickMail is two steps, as it is everywhere else: to Trash, then
permanently. Only the permanent delete can reach the server, and only for an account set to remove
collected mail. QuickMail confirms it is deleting the right message first — a message some other
program has already collected is left alone rather than deleted by position.

With **keep mail on the server** checked, a permanent delete (including emptying the Trash) is local
and final: the message is gone from QuickMail for good, the server copy stays where it is for
whatever else reads that mailbox, and QuickMail remembers the deletion so the message is never
downloaded again.

**Where your POP3 mail lives.** In QuickMail's data folder for that profile (`%APPDATA%\QuickMail` by
default), in `mail.db`. For an IMAP account that file is a cache and can be deleted safely; for a
POP3 account with "keep mail on the server" cleared, it is your mail. Back it up accordingly, and see
[Moving to a new computer](#moving-to-a-new-computer).

### Editing an account

Select an account in the **Accounts** list and its settings appear beside it. You can change:

- **Account name** and **Sender display name**
- **Email address**, and for password accounts the **Password**. The box is filled from Windows Credential Manager, so you only need to touch it when the password itself has changed.
- **Sync contacts from this account** and **Sync calendar from this account**, on iCloud accounts and on accounts that sign in (Microsoft, or Gmail with Google sign-in)
- Under **Advanced settings**: **Login username**, **Authentication**, the IMAP and SMTP servers, and your **Signature**

Press **Save** — the default button, so Enter is enough — to keep the changes. The two sync checkboxes are the exception: they apply the moment you change them, with no Save step. Switching one on asks for the permission it needs and pulls the first batch immediately; switching it off removes what had been synced. iCloud prompts for nothing, because it uses the app-specific password you already entered.

**Sign in with Microsoft** and **Sign in with Google** are here too, for when a sign-in needs renewing.

**Set Default** marks the selected account as your default — the account new messages are sent from unless you choose another, and the one the Rules Manager opens on when you are not in a particular account (in **All Inboxes**, for example). The default account is announced as "default" alongside its name in the list.

Server settings sit behind the same **Advanced settings** expander as in Add Account, so an account that is working needs no scrolling past hosts and ports to reach the settings people actually change. The **Provider** at the top is fixed when the account is created; to change it, remove the account and add it again.

### Reconnecting an account

An account that shows as disconnected can be reconnected where you are. Move to the
**Accounts** list in the main window, select the account, open the context menu (**Shift+F10** or
the Applications key), and choose **Reconnect**. You can also open the Command Palette
(**Ctrl+Shift+P**) and choose **Reconnect Account**, which acts on the account selected in the
**Accounts** list. It has no keyboard shortcut to begin with; you can give it one under **File → Settings → Keyboard Shortcuts**.

- If the account's sign-in has expired, the Microsoft sign-in window opens, or for a Google account a
  sign-in page in your browser. Finish a Google sign-in within five minutes. Connecting at
  startup opens neither, so an account whose sign-in has expired stays disconnected until you
  reconnect it here or sign in again from **Manage Accounts**.
- A shared mailbox reads its mail through the account it belongs to, so reconnecting a shared mailbox
  signs that account in and connects it first.
- Sign in as the account itself. If you sign in as someone else, for example an administrator
  approving permissions, the account is not connected, and QuickMail tells you who you signed in as.

The status bar says how it went: "Work reconnected.", or "Could not reconnect Work." followed by the
reason, such as no saved password, no network connection, or a server that could not be reached. A
reconnect you ask for tries once and reports right away.

### Changing the order of your accounts

Accounts appear in the order you added them, and you can rearrange them. Move to the **Accounts**
list in the main window, select an account, and either press a key or use the context menu
(**Shift+F10**, the Applications key, or right-click):

| Key | Action |
|---|---|
| `Alt+Up` | Move Up |
| `Alt+Down` | Move Down |
| `Alt+Home` | Move to Start |
| `Alt+End` | Move to End |

Each move says where the account landed — "Moved above Work" — and leaves you on the account you
moved, so you can press the key again. At either end of the list QuickMail tells you that too,
rather than doing nothing.

The order is not just the account list. It is the order the accounts appear in the folder tree, and
the order of the **From** list when you compose a message, so putting the account you use most at the
top puts it first everywhere. The four moves are also in the Command Palette (**Ctrl+Shift+P**), and
you can give them different keys in **File → Settings → Keyboard Shortcuts**.

The same keys arrange the folder tree too; see [Arranging the folder tree](#arranging-the-folder-tree).

### Arranging the folder tree

The top of the folder tree is one list: **Calendar**, **Favorites**, **Views**, **All Mail**, and each
of your accounts. You can put them in any order. In the folder tree, move to one of them and press a
key, or open the context menu (**Shift+F10**, the Applications key, or right-click) and choose
**Reorder**:

| Key | Action |
|---|---|
| `Alt+Up` | Move Up |
| `Alt+Down` | Move Down |
| `Alt+Home` | Move to Start |
| `Alt+End` | Move to End |

Each item moves past whatever is beside it, section or account, so an account can sit above
Calendar, or below All Mail, wherever you put it. Each move says where the item landed — "Moved above
Views" — and leaves you on it, so you can press the key again. At the top or bottom, QuickMail says
so. A section that is not showing (Favorites with no favorites, Views with no saved views) is passed
over and keeps its place for when it comes back.

- **Accounts:** moving an account past another account also changes the order of your accounts in
  the Accounts list and the compose **From** list. Moving it past a section only changes where it
  sits in the folder tree.
- **Favorites:** inside Favorites, the same keys move a favorite up and down the list.
- **What stays put:** the folders inside an account (Inbox, Drafts, Sent, Deleted and Junk come
  first, then the rest alphabetically), the saved views inside Views, and what is inside All Mail and
  Calendar. Pressing the keys on one of those says it cannot be moved.

The order is remembered, and it goes with your settings when you export them to another computer.

In the Accounts list (**Ctrl+1**) and in the message list the keys keep doing what they did before:
moving an account there, and moving to the previous or next unread message here.

### Removing an account

Select the account and press **Delete**. QuickMail always asks first: "Remove the account '…'? This only removes it from QuickMail — your mail on the server is not affected." Choose **Yes** to remove it. QuickMail then forgets the account's password from Windows Credential Manager, deletes the mail it had cached, removes any contacts synced from it, and for Microsoft and Google accounts signs out as well. You hear "Account deleted. Cleaning up…", then "Account deleted." when the tidying has finished. Deleting an account that a shared mailbox reads through removes the shared mailbox too, and the question names it. See [Shared mailboxes](#shared-mailboxes).

**Nothing is deleted from the mail server.** Removing an account removes it from QuickMail only — add it again and your mail is still there.

### Shared mailboxes

A shared mailbox is a mailbox several people read and send from — a `support@`, `info@`, or `sales@` address that belongs to a team rather than a person. If your organization has given you access to one, you can add it to QuickMail and it appears as its own mailbox in the folder tree, alongside your own accounts.

Shared mailboxes are a **Microsoft 365 work or school** feature. You add one through an account you already have: QuickMail reads and sends the shared mailbox using your existing sign-in, so there is no separate password and no separate sign-in for it. Personal Outlook.com accounts and non-Microsoft (IMAP) accounts do not have shared mailboxes, so the option is offered only when you have a work or school Microsoft 365 account to read it through.

**To add a shared mailbox:** open **Account Manager** (**File → Manage Accounts…**), activate **Add shared mailbox**, choose the work or school account that has access to it if you are asked, and type the shared mailbox's email address. Press **Add**. The mailbox connects using that account and its folders load. You do not need access to a password — access comes from your own account's permission to the mailbox, which your organization grants.

**Reading and sending.** A shared mailbox reads like any other: select it in the folder tree and open its folders. To send from it, choose the shared address in the **From** list when composing — the message goes out as the shared mailbox, not as you.

**Sending while it is disconnected.** A shared mailbox sends through the sign-in of the account it belongs to, so while that account is signed out the shared mailbox is disconnected and cannot send. A message you send from it then waits in the **Outbox** instead of failing: you hear "Message queued. It will be sent when Support is connected again." (with your shared mailbox's name), the window closes, and the message goes out once the account it belongs to is signed in again. To do that now, reconnect the shared mailbox from the **Accounts** list.

**Freshness.** A shared mailbox updates on a timer rather than the instant new mail arrives: **shared mailboxes update every few minutes, not instantly.** Your own mailboxes still update live; only the shared one waits for the next check.

**New-mail notifications are off for a shared mailbox by default.** A shared mailbox is often a busy team address, so QuickMail does not pop a notification for every message that lands in it. If you do want notifications for a particular shared mailbox, select it in Account Manager and turn on **Notify me of new mail in this shared mailbox**. The main **Show a Notification When New Mail Arrives** setting still has to be on for any notification to appear.

**Rules.** A shared mailbox's rules are managed in Outlook, not in QuickMail, so a shared mailbox is not in the Rules Manager's **Account** list. QuickMail cannot reach a shared mailbox's server-side rules, and a client-side rule would act, from your computer only, on mail everyone else reads. **Create Rule from Message** is not in the context menu for a shared mailbox's messages, and **Ctrl+Shift+T** and the command palette say so on the status bar instead of making a rule from one. In the mailbox's folders, the rule summary on the status bar says its rules are managed in Outlook. A client-side rule saved on a shared mailbox by an earlier version is kept but no longer runs.

**Removing.** Removing the account that a shared mailbox reads through also removes the shared mailbox — you are told which shared mailboxes will go when you delete their parent account. Removing a shared mailbox on its own leaves the account it read through untouched.

---

## For Microsoft 365 Administrators and Tenant Owners

This section is for whoever **owns or administers** a Microsoft 365 organization whose users want to use QuickMail — a tenant owner can make these changes; a dedicated IT administrator is not required. **Personal Outlook.com / Hotmail / Live.com users do not need any of this** — it applies only to work or school (Microsoft 365 / Exchange Online) accounts.

**The short version:** QuickMail is a Microsoft-registered desktop application that signs each user in to their own mailbox with their own credentials. Many organizations require an administrator to approve a new application once, for the whole organization, before users can sign in. Until you do, your users will hit a **"needs admin approval"** wall and cannot proceed. Granting approval is a one-time action and takes a couple of minutes.

### What QuickMail is, in Microsoft terms

- QuickMail is a **public client / desktop application** registered in Microsoft Entra ID (Azure AD). Your users authenticate against that single registration; there is nothing to deploy into your tenant.
- It requests **delegated permissions only**. That means QuickMail acts **only as the signed-in user**, entirely within **that user's own mailbox**, and only while they are using the app. It holds **no application permissions** — it cannot run in the background, and it cannot read or send mail for any user who has not personally signed in.
- Sign-in uses the modern authentication flow (OAuth 2.0 / MSAL). Passwords are never seen or stored by QuickMail; access tokens are held in an encrypted cache on the user's own PC, protected by Windows DPAPI and readable only by that user's Windows account. (Where a user connects over IMAP/SMTP with a password instead, that password is stored in Windows Credential Manager.) Sign-in honours your Conditional Access and MFA policies.

### App registration details

| | |
| --- | --- |
| **Application (client) ID** | `bcdc84f1-d37c-4581-b14a-a01f7b3a1312` |
| **Name in Enterprise applications** | QuickMail |
| **Publisher** | Kelly Ford (the QuickMail project) |
| **Supported accounts** | Work/school and personal Microsoft accounts |

### Permissions QuickMail requests

All are **delegated** (act as the signed-in user, in their own mailbox):

| Permission | Why |
| --- | --- |
| `Mail.ReadWrite`, `Mail.Send` | Read, organize, delete, draft, and send the user's mail |
| `Calendars.ReadWrite` | Read and update the user's own calendar (only if they enable calendar sync) |
| `Contacts.Read`, `People.Read` | Read the user's own contacts and frequent correspondents (only if they enable contact sync) |
| `MailboxSettings.ReadWrite` | The user's own mailbox settings, for a planned server-side rules feature |
| `User.Read`, `User.ReadBasic.All` | Resolve the signed-in user and display recipient names |

If users connect over IMAP/SMTP instead of the default Microsoft 365 option, two Exchange Online scopes (`IMAP.AccessAsUser.All`, `SMTP.Send`) are used as well.

### How to approve QuickMail for your organization

Any of these roles can grant approval — **Global Administrator is not required**: **Cloud Application Administrator** or **Application Administrator**.

**Option A — Entra admin center.** Sign in at [entra.microsoft.com](https://entra.microsoft.com) → **Entra ID → Enterprise applications → QuickMail → Security → Permissions → "Grant admin consent for &lt;your organization&gt;"**, review the list, and approve. (If QuickMail is not yet listed under Enterprise applications, use Option B — the first admin consent creates it.)

**Option B — single-step consent URL.** Sign in as one of the admin roles above and open:

```
https://login.microsoftonline.com/organizations/adminconsent?client_id=bcdc84f1-d37c-4581-b14a-a01f7b3a1312
```

**Open this in a private/InPrivate browser window.** A cached Microsoft sign-in session will skip the consent screen and send you straight to an error page (see Troubleshooting).

Replace `organizations` with your tenant ID or a verified domain to target a specific tenant. Review the permission list Microsoft shows and approve. This grants consent tenant-wide in one step.

**Option C — from inside QuickMail.** If you have QuickMail installed, choose **Help → Grant Admin Consent for Your Organization…**. Sign in as one of the admin roles above in the window that opens, review the permission list, and approve. This grants QuickMail's Microsoft Graph permissions tenant-wide in one step without building a URL by hand, and it works even before anyone in your organization has added an account — the consent itself registers QuickMail in your tenant. QuickMail tells you when consent has been granted.

After approval, your users sign in normally with no further prompts.

### If you would rather not grant blanket approval

- **Let users request it.** Enable the **admin consent workflow** (Entra ID → Enterprise applications → Consent and permissions → Admin consent settings). The dead-end prompt becomes a **"Request approval"** flow routed to reviewers you designate, so you approve per request instead of up front.
- **You stay in control.** Because QuickMail uses delegated permissions and standard modern auth, your existing **Conditional Access**, MFA, device-compliance, and app-consent policies all apply. You can restrict or block QuickMail like any other enterprise application at any time.

### Troubleshooting

- **Users see "needs admin approval" with no continue button.** Your tenant requires admin consent and QuickMail has not been approved yet. Follow the steps above. This is expected until approval is granted.
- **The consent link opens, asks you to sign in, then goes straight to an error page with no permissions to approve.** Your browser is reusing a cached Microsoft sign-in session, which skips the consent screen. **Open the link in a private/InPrivate browser window** and sign in fresh — the permission list will appear. This also applies to the "Grant admin consent" button in the Entra portal.
- **After approving, the browser shows "can't reach this page" at `http://localhost`.** That is expected and means it worked. QuickMail is a desktop app, so Microsoft redirects to a local address with nothing listening. Your approval is recorded *before* that redirect. Confirm it under **Enterprise applications → QuickMail → Security → Permissions**, which will now list the granted permissions.
- **A user signed in successfully but delete or move fails with an error.** Their token predates a permission grant. Have them remove and re-add the account (or sign in again) to pick up a fresh token.
- **You approved QuickMail but a newly added feature still prompts.** Admin consent covers the permissions declared at the moment it was granted. Re-grant consent (Option A or B) to pick up any newly requested permission.

---

## Main Window

Press **F6** to go forward through the parts of the main window, or **Shift+F6** to go back:

1. **Toolbar**
2. **Account list** — your email accounts
3. **Folder tree** — folders for the selected account, or all accounts in unified view
4. **Search box** — while a search is open
5. **Message list** — messages in the selected folder
6. **Tab strip** — while it is showing
7. **Header fields** — the open message's subject, addresses, date and attachments
8. **Message** — the open message's text
9. **Status bar**

**Escape** in the message, its header fields or its attachments goes back to the message list. In the search box it clears the search. In the toolbar it goes back to where you were. In both of these, and in the other parts of the window, the message stays open.

You can also jump directly to a pane, in every **Message Open Mode**:

| Shortcut | Destination |
|----------|-------------|
| `Ctrl+1` | Account list |
| `Ctrl+2` | Folder tree |
| `Ctrl+3` | Message list |
| `Ctrl+4` | The open message |
| `Ctrl+9` | Status bar |

### Unified Inbox

Select **All Inboxes** at the top of the folder tree to see messages from all accounts merged into one list, sorted by date. The same **All Mail** group also holds **All Drafts**, **All Sent**, and **All Trash**, each merging that kind of folder across every account; **All Archive**, which follows each account's own archive setting; **All Flagged**, which collects flagged messages from every folder rather than from one kind of folder; and **Watched Conversations**, described below.

Each account also has its own **All Mail — *account name*** entry in the folder tree, which shows every message from every folder of that one account, newest first; these entries are in **Go to Folder** too. None of these merged views moves or copies anything: they only gather messages into one list.

In any of these merged views, each row also says which folder the message came from — qualified with the account name when the view spans more than one account, so "Work, Archive" and "Home, Archive" are told apart. In an ordinary single-folder view the folder is already known, so nothing extra is said. You can move where this falls in the row, or turn it off, in [Message List Fields](#message-list-fields).

### Watched Conversations

When a conversation matters — a release announcement, a bug thread, a trip itinerary — you can watch it, and every message in it collects in one place, including the replies that have not arrived yet.

Press `Ctrl+Shift+W` on any message in the conversation, or choose **Message → Watch Conversation**. You will hear "Watching conversation" and the subject. From then on, **Watched Conversations** — the last item in the **All Mail** group of the folder tree — lists every message in that conversation, from every folder and every account, newest first. New replies join on their own as they arrive; you do not have to mark them.

This is what makes watching different from flagging. A flag marks a message you already have, so you have to notice each new one first. A watch is a standing subscription to the conversation, so the ones you have not seen yet are already collected for you.

To stop watching, press `Ctrl+Shift+W` again on any message in the conversation — the same key does both. If you are in the Watched Conversations folder at the time, that conversation's messages leave the list right away and the selection moves to the next message. Watching changes nothing on the mail server and nothing in other mail programs; it is remembered on this computer only.

Everything else in the message list works here as usual: view modes, filters, sorting, and the message list fields. **Conversations** view mode is a natural fit — each watched conversation becomes a single group you can expand. You can also save Watched Conversations as one of your own views, the same way you would save any other folder.

Two things worth knowing. QuickMail groups a conversation by its subject, ignoring any `Re:` and `Fwd:` prefixes, so a reply is recognised automatically — but two unrelated messages that happen to share a subject count as one conversation. And a message with no subject at all cannot be watched; if you try, you will hear "Cannot watch a conversation with no subject" and nothing changes.

If you would like each row to say whether its conversation is watched, turn on the **Watched** field in [Message List Fields](#message-list-fields). It is off to begin with.

**To see what you are watching**, choose **Tools → Watched Conversations…**. The window lists every watch with how many cached messages it has collected and when you started it. Press **Enter** on one to jump to that conversation, **Delete** to stop watching it, or **Rename** to give it a clearer label. Renaming changes the label only — which messages the watch collects is decided by the subject and does not change. Type a letter to jump down the list. The window stays open while you work, so you can leave it up and keep going; **Escape** closes it.

**To be told when a reply arrives**, turn on **Settings → Notifications → Show a notification when a watched conversation gets a reply**. Unlike the ordinary new-mail notification, this one applies to every folder rather than just the inbox, because a watched thread's next message can land anywhere. The two settings are independent; if a message is both new inbox mail and part of a watched conversation you get one notification, the watched one.

**To narrow any folder to watched mail**, choose **View → Filter → Watched**. That works in any folder, and can be saved as part of one of your own views.

### Jumping to an Item by Typing

In the folder tree, the message list, and the Conversations, From, and To trees, type the first letter of what you want to reach and the selection jumps to the next item starting with that letter. Keep typing to narrow it — letters typed within about a second of each other build up a longer prefix, so "arc" reaches Archive rather than stopping at Address book. Pause, and the next letter starts a fresh prefix. In the folder tree and the folder pickers you can type a folder's whole name, spaces included, and land on that folder. There, **Backspace** takes back the last letter you typed. Pressing the same letter repeatedly steps through every item beginning with it, and the search wraps around to the top when it runs off the end.

What each list matches is the text you would expect to hear first: the folder name in the folder tree (only folders currently expanded into view), the sender in the message list — or the subject when a message has no sender — the conversation subject in Conversations, and the person's name in the From and To trees.

The same typing works in the **Go to Folder** picker. There you can type a folder's own name, such as "Receipts", or its name with the account, as the list reads it, such as "Work - Receipts". For a folder inside another one, its last name is enough: "Old Mail" finds "Clients/Old Mail". It also works in the address book's contact, group, and member lists, and in the [Message List Fields](#message-list-fields) window.

### Expanding and Collapsing Folders

Right and Left arrow still open and close one folder at a time, and that has not changed. What is new is four actions for doing it in bulk — useful when an account has folders nested several levels deep, or when several accounts have filled the tree.

- **Expand Folder** opens the selected folder and everything inside it, all the way down, rather than one level.
- **Collapse Folder** closes it and everything inside it, so the whole branch folds back to a single line.
- **Expand All Folders** opens every folder in the tree.
- **Collapse All Folders** closes everything, account headers included, leaving the tree as a short list of accounts.

Each is reachable three ways:

- Choose **Folder → Expand Folder**, **Collapse Folder**, **Expand All Folders**, or **Collapse All Folders** from the menu bar.
- Press **Shift+F10** on the folder tree and choose it from the context menu. On a calendar the first two read **Expand Calendar** and **Collapse Calendar**; they do the same thing.
- Open the Command Palette (**Ctrl+Shift+P**) and choose it there. None of the four has a shortcut key to begin with, so if you use one often, assign it your own in [Keyboard Customization](#keyboard-customization).

The two "all folders" actions say what they did — "All folders collapsed" — because you can start them from the menu bar with focus anywhere. The two single-folder actions say nothing extra when you use the context menu: the folder keeps focus and your screen reader reports its own expanded or collapsed state. Started from the Folder menu or the Command Palette with focus outside the tree, where nothing is there to report it, they say what they did instead.

If collapsing hides the folder you were on, the selection moves up to the nearest folder still showing rather than disappearing into a closed branch. Choosing Expand or Collapse Folder on a folder with nothing inside it says so instead of doing nothing.

How you leave the tree is how you find it: a folder you collapse stays collapsed while QuickMail refreshes its folder list, and coming back to the tree with **F6** or **Ctrl+2** leaves it collapsed rather than re-opening the branch holding the folder you are reading. Go to a different folder and the tree opens up to show it again, as it always has. Expansion is not remembered between runs — QuickMail starts each account open, and opens whatever it needs to reach the folder it lands in.

### Favorite Folders

**Favorites** is a section near the top of the folder tree that shows the folders you mark as
favorites with **Ctrl+D**, whichever account they belong to.

**Favorites is not in the folder tree until you add your first favorite.** If you go looking for it
before then, you will not find it; it appears as soon as you add a folder. If you later remove every
favorite, the Favorites section disappears again. Add a folder and it comes back, in the place you
last put it.

To add a folder, select it and press **Ctrl+D**. Press **Ctrl+D** on a favorite to remove it. The
same toggle is in three other places:

- **Favorite Folder** on the folder tree's context menu (**Shift+F10**). It is checked when the folder
  is already a favorite.
- **Folder → Favorite Folder** on the menu bar, also checked when the folder is a favorite.
- **Toggle Favorite Folder** in the Command Palette (**Ctrl+Shift+P**).

In the folder tree they act on the folder you are on. Anywhere else, such as the message list, they
act on the folder whose messages you are reading. QuickMail says what it did: "Lists - Work added to
Favorites."

How favorites work:

- **Where:** Favorites appears after Calendar and before Views. You can move it anywhere at the top
  of the tree; see [Arranging the folder tree](#arranging-the-folder-tree). With no favorites there is
  no Favorites heading at all.
- **The real folder:** a favorite is the folder itself, not a copy. Opening it opens the folder, with
  its remembered sort and filter, and its unread count is the folder's count. Its subfolders stay
  under its account.
- **Names:** with more than one account, every favorite says whose it is, for example "GitHub - Kelly".
- **Order:** a new favorite goes at the end. Use **Alt+Up**, **Alt+Down**, **Alt+Home** and
  **Alt+End** on a favorite to move it.
- **Removing one while you are in Favorites** moves you to the item above.
- **Other folder actions** on a favorite act on the real folder. **Delete Folder** deletes the folder
  itself, after confirming, and the favorite goes with it.
- **Hiding:** a hidden folder stays in Favorites.
- **What cannot be a favorite:** accounts, calendars, saved views, and combined folders such as All
  Mail and All Inboxes. QuickMail says why if you try. The Inbox can be a favorite.
- **Moving a folder** in QuickMail takes it out of Favorites; add it again in its new place. A folder
  renamed or deleted on the server stops showing.

Favorites are stored with each account, so they go with the account when you export your settings,
and go away when you remove the account.

#### Favorites or a saved view?

Both put things near the top of the folder tree, but they do different jobs:

- **A favorite is a shortcut to a folder.** It opens that folder exactly as it is, the same as
  opening it under its account: every message in it, with the sort and filter you last used there.
  It shows the folder's unread count. You add one with **Ctrl+D** and nothing else to set up.
- **A [saved view](#saved-views) is a way of looking at mail.** It remembers a filter, a sort and a
  view mode, and can limit mail to the last so many days, such as "Unread, last 7 days". It can
  cover several folders at once, from different accounts. You make one in the View Manager, can give
  it its own shortcut key, and leaving it puts the folder back the way it was.

Use a favorite when you want to get to a folder quickly. Use a saved view when you want the same
filtered or combined set of messages each time.

### Hiding Folders

Some accounts come with folders you never use: Conversation History, RSS Feeds, Notes, or a server's own housekeeping folders. You can take them out of the folder tree.

- **Hide Folder** hides the selected folder, and every folder inside it, from the folder tree and from **Go to Folder**. QuickMail says what it hid, for example "Archive and the 2 folders inside it hidden." If you were in the folder tree, focus moves to the folder above.
- **Show All Hidden Folders** brings back every hidden folder, in every account, and says how many came back.

Both are on the folder tree's context menu (**Shift+F10**), on the **Folder** menu, and in the Command Palette (**Ctrl+Shift+P**). Neither has a shortcut key to begin with; you can assign one in [Keyboard Customization](#keyboard-customization).

Hiding only changes what the folder list shows:

- A hidden folder still syncs, and its mail still appears in **All Mail**, **All Inboxes** and the other combined folders.
- You can still move or copy messages into a hidden folder, and rules can still file mail there: the folder pickers for **Move to Folder**, **Copy to Folder**, moving and copying folders, and rules list every folder.
- A folder you added to a saved view stays in that view, because the view lists it by name.
- A favorite folder stays in Favorites, and QuickMail says so when you hide it.

Some things cannot be hidden, and QuickMail says why if you try: an account, the **Inbox** (on some servers every other folder lives inside it), calendars, saved views, and combined folders such as All Mail. To bring back a single folder, choose **Show All Hidden Folders** and hide the others again.

Hidden folders are remembered per account, so they go with the account if you export your settings to another computer.

### Creating Folders

Create a new folder in any of these ways:

- Choose **Folder → New Folder…** from the menu bar.
- Open the Command Palette (**Ctrl+Shift+P**) and choose **New Folder…**. You can assign this command your own keyboard shortcut in [Keyboard Customization](#keyboard-customization).
- Press **Shift+F10** on the folder tree and choose **New Folder** from its context menu.

The new folder is created under the folder currently selected in the folder tree, or under the account root when a header or nothing is selected.

### Renaming Folders

You can rename any folder you made yourself, in every kind of account. Rename it in any of these ways:

- In the folder tree, select the folder and press **F2**.
- Press **Shift+F10** on the folder and choose **Rename Folder…** from its context menu.
- Choose **Folder → Rename Folder…** from the menu bar. From the folder tree, this renames the folder you are on. Anywhere else, it renames the folder whose messages you are reading.
- Open the Command Palette (**Ctrl+Shift+P**) from the folder tree and choose **Rename Folder…**.

A **Rename Folder** window opens with the current name selected in the **New name** box. Type the new name and press **Enter**, or press **Escape** to leave the name as it was. After the rename, you are back on the folder in the folder tree, with its new name.

If QuickMail can't use the name, the window stays open and says why, so you can change it. A name can't be empty or the same as before. It can't match another folder beside it, even with different capital letters. Some accounts don't allow certain characters in a name, such as **/**.

**Everything that names the folder follows it.** Rules that file mail into the folder, or into a folder inside it, are updated. So are saved views, your startup folder, favorites, hidden folders, the folder you last moved or copied messages to, the Archive folder you chose, and how each folder's list was sorted and filtered. Messages already downloaded stay downloaded. If anything besides the folder itself had to change, QuickMail tells you, for example "2 rules and 1 saved view updated."

If QuickMail can't update something, it says what. For example, if your rules file can't be read, the folder is still renamed, and QuickMail tells you that a rule that files mail into it needs its folder set again.

**Some folders can't be renamed.** These are the account's standard folders: its Inbox, Sent, Drafts, Trash, Junk and Archive, on Gmail All Mail, Important and Starred, and the four built-in folders of a POP3 account. Outlook doesn't rename them either, and other mail programs look for them by what they are. A folder that only has one of those names, such as an Archive folder inside another folder, can be renamed. Accounts, the headings in the folder tree, views such as All Inboxes, and calendars can't be renamed either. QuickMail tells you why if you try. To rename a saved view, use **View → Views → Manage Views…**.

**In a folder picker.** You can also rename a folder while you choose one, in **Move to Folder**, **Copy to Folder**, **Move Folder**, **Copy Folder**, a rule's folder, and **Go to Folder**. Press **F2** on the folder, or **Shift+F10** and **Rename Folder…**. A **New name** box opens at the top of the picker. Press **Enter** to rename, or **Escape** to close the box without closing the picker. You then land on the renamed folder, ready to choose it.

Renaming keeps the folder where it is. To put it inside another folder, use **Move Folder…**.

### Moving and Copying Folders

Select a folder in the folder tree, press **Shift+F10**, and choose **Move Folder…** or **Copy Folder…**. Both open a picker showing the same hierarchical tree used in the folder panel — folders nested under their parent, everything already expanded, with the account name at the top. Arrow to the folder you want the selected folder to live under and press Enter. Copying brings the folder's messages and any subfolders with it.

To move or copy a folder to the top level of its account, beside Inbox and Sent, select the account name at the top of the tree and press Enter. In this picker the account name is a destination, so **Open** stays available on it. Some mail servers keep every folder inside Inbox; on those, QuickMail says the folder cannot go above Inbox rather than moving it.

Typing jumps to a folder here as it does in the folder tree: type the beginning of a folder name and the selection moves to it. Because a bare letter belongs to that typing, the picker's buttons take **Alt+O** for Open and **Alt+C** for Cancel. Enter and Escape work as usual. There is no **New Folder** button in this picker — create the folder first, then move into it.

Two things the picker leaves out on purpose:

- **Folders belonging to your other accounts.** A folder can only move or copy within the account it already lives in, so only that account's folders are offered.
- **The folder you are moving, and everything inside it.** A folder cannot be moved or copied into itself or into one of its own subfolders.

The picker opens on the folder you came from. Since the folder you are moving is not one of the destinations, it opens on the folder that one currently sits under, so you start where you were rather than at the top of the list. For a top-level folder it opens on the first folder instead, not on the account name.

Because it opens there, pressing Enter right away would put the folder back where it started. QuickMail says so rather than doing it — as it does for messages already in the folder you picked. Choosing the account name for a folder that is already at the top level is reported the same way.

If those two exclusions leave nowhere to go — an account whose only folder is the one you are moving — QuickMail says so instead of opening an empty picker. The same happens if you choose Move or Copy Folder on a view rather than a folder: All Inboxes, All Mail, and the per-account All Mail entries look like folders in the tree but are collections of messages from several folders, so there is nothing to move.

### Moving and Copying Messages

Select one or more messages (or a sender/recipient group, or a conversation) and choose **Move to Folder…** or **Copy to Folder…** from the context menu (Shift+F10) or the command palette. Both open a folder picker showing the same hierarchical tree used in the main folder panel — folders nested under their parent, with the account name at the top of its folders. Arrow through the tree and press Enter to complete the move or copy. If you need a destination that does not exist yet, activate **New Folder** (or **Alt+N**) in the picker to create one under the selected folder and move into it without leaving the dialog. To create the folder at the top level of the account, beside Inbox and Sent, select the account name first. The account name itself is not a folder, so **Open** is unavailable while it is selected.

**The picker opens on the folder you last filed to**, so filing several messages to the same place takes one keystroke after the first: open the picker, press Enter. Move and copy are remembered separately — copying to a reference folder does not change where Move to Folder opens — and each account keeps its own.

Before you have moved anything on that account, and whenever the remembered folder is no longer there — you have deleted it, or renamed it in another mail program — the picker opens on the folder the messages are in instead, so you still start somewhere useful. The same applies when the messages you selected come from more than one account: no single remembered folder is right for all of them.

Only the folder you choose in the picker is remembered. Archiving and deleting file messages away too, but they do not change where the picker opens. In a combined view such as All Inboxes that is the message's own folder, not the view. If neither is available the picker opens on the first folder; it never opens with nothing selected.

Typing jumps to a folder here too, exactly as it does in the main folder tree: type the beginning of a folder name and the selection moves to it. Because a bare letter belongs to that typing, the picker's buttons take **Alt+O** for Open, **Alt+C** for Cancel, and **Alt+N** for New Folder rather than plain letter shortcuts. Enter and Escape still work as usual.

#### Recent folders

Once you have moved or copied messages, **Move to Folder** and **Copy to Folder** become submenus. Each lists the folders you recently moved or copied messages to, newest first, followed by **Other Folder…**:

- Choose a folder to move or copy the selected messages there right away, without the picker.
- Choose **Other Folder…** to open the folder picker as before. If you have assigned a shortcut to Move to Folder or Copy to Folder, it still opens the picker directly, and is shown on **Other Folder…**.

The submenus are on the **Message** menu and on the context menus (Shift+F10) for messages, conversations, and sender and recipient groups. Open one with the Right Arrow or Enter. Pressing the first letter of a folder's name chooses it, as in any menu. When several items start with the same letter, pressing it moves between them instead, and Enter chooses the one you are on.

Each folder is shown with its account, such as "Inbox in Work" and "Inbox in Home", so folders with the same name in different accounts can be told apart. A folder inside another shows its path, such as "Projects/2026 in Work".

- Moves and copies share one list.
- Only folders the selected messages can go to are listed. The folder they are already in is left out, as is any folder that has since been deleted. Another account's folders are listed only when that account can take messages from elsewhere, the same rule the picker follows.
- Only moves and copies that succeed are remembered. Pasting messages into a folder counts; archiving and deleting do not.
- Before you have filed anything, or with nothing selected, Move to Folder and Copy to Folder open the picker as they always have.

To change how many folders are listed, or to turn the submenus off, go to **File → Settings → General → Mail Actions → Recent folders on Move and Copy menus**. Choose Off, 5, 10, 15 or 20 folders. The default is 10. While the submenus are off, nothing new is added to the list, but the folders already in it stay, and come back if you turn the submenus on again.

To empty the list, activate **Clear Recent Folders…** below that setting. QuickMail asks first, then clears the recent folders of every account at once, without waiting for Save. Your folders and messages are not changed.

#### Moving and copying between accounts

The picker shows the folders of your other accounts too, so you can move or copy a message from one account to another, for example from a work account into a folder of your personal one. QuickMail downloads each message and adds it to the other account, keeping whether it was read or flagged and when it arrived. A copy leaves the original where it was. A move puts the original in its own account's Trash once the copy is safely in place, so a mistaken move can be undone from Trash, and a failure part of the way never loses a message.

This takes longer than a move within one account, since every message is downloaded and uploaded again, and the status bar counts through them ("Moving 4 of 20…"). If something stops it part of the way, the messages that did move leave the list and QuickMail tells you how many moved and why the rest did not.

Microsoft 365 accounts cannot take messages from another account yet. Their folders are offered only for their own messages, and QuickMail says so if you try to paste messages from elsewhere into one.

### Copying, Cutting and Pasting Messages

You can also move and copy messages the way you move files in Explorer. In the message list, select messages (or a conversation or sender group's heading) and press:

| Shortcut | Command | What it does |
|----------|---------|--------------|
| `Ctrl+C` | **Copy Messages** | Copies the messages. |
| `Ctrl+X` | **Cut Messages** | Cuts the messages. Nothing moves yet. |
| `Ctrl+V` | **Paste Messages** | Pastes them into a folder. |

To paste, go to the folder tree (F6), select the folder, and press **Ctrl+V**; focus stays on that folder. Pressing **Ctrl+V** in the message list pastes into the folder it is showing. Pasted copies are copied there; cut messages are moved there, and the cut is then finished, so pasting again has nothing left to paste. A copy can be pasted into as many folders as you like. The destination can be in another account, as described above.

As in Explorer, cutting does not remove anything until you paste, so a cut you change your mind about leaves everything where it was. Copying anything else afterwards, in QuickMail or in another program, replaces what you copied, and **Ctrl+V** in a folder then has nothing to paste. You cannot paste into a combined view such as All Inboxes or a saved view, since it is not one folder; QuickMail asks you to choose a folder.

The same commands are on the **Message** menu, in the message list's context menu (Copy and Cut), and in the folder tree's context menu (Paste Messages), and you can change their keys in keyboard customizations. **Ctrl+C**, **Ctrl+X** and **Ctrl+V** keep their usual meaning in every text field and in the message itself.

#### Copied messages in Explorer and in new messages

Copied and cut messages also go on the Windows clipboard as email files (.eml), as they do in Outlook:

- **Paste in Explorer or on the desktop** to save the messages there as files, named like Save names them. Pasting in Explorer never removes anything from QuickMail, even after a cut.
- **Paste into a message you are writing** to attach them as emails. Copy a message in the message list, open a new message, reply or forward, and press **Ctrl+V**: the message is attached, and the recipient can open it as an email.

QuickMail downloads each message to do this, so with several messages selected you hear "Copying 3 messages…" and then "3 messages copied." when they are ready. More than 100 messages at once are copied for pasting into folders only, without the files, so that selecting a whole large folder does not download all of it. If a message's original cannot be downloaded (for instance while offline), the copy still pastes into folders, and QuickMail tells you it could not make the files.

### Opening Email Files

QuickMail opens email files (.eml), such as messages you pasted into Explorer or saved with Save As, and emails attached to other messages.

- **An attached email:** in a message's attachment list, press **Enter** on it (or choose **Open**). It opens in its own QuickMail window, as any message does.
- **A file in Explorer:** open it with QuickMail. When QuickMail is installed it is offered in **Open with** for .eml files, but it does not take over from whatever already opens them; choose **Always** there if you want QuickMail to be the default. If QuickMail is already running, the message opens there.

The window works like any message window: read it, open, save and copy its attachments, **Save As**, **Print**, **Reply**, **Reply All** and **Forward**. Replies and forwards go from your default account, since the message is not in any of your accounts. Commands that need a mailbox (Delete, Mark as Read, Create Rule from Message and Move to Main Window) are not offered. Closing the window takes you back to where you opened it from.

If QuickMail can't open a file from Explorer, because it is not an email, is empty, has gone or can't be read, a message box says why. Press **Enter** to close it. If an attached email turns out not to be an email, QuickMail hands it to the program Windows uses for it instead.

**Files written to be sent.** Some programs have an "email this" command that writes an email file with a document attached and opens it in your mail program for you to address and send. These files are marked as unsent (they carry the line `X-Unsent: 1`, as Outlook expects). When you open such a file from Explorer, QuickMail opens it in a new message window instead, with its recipients, Cc, Bcc, subject, text, pictures and attachments filled in. Focus starts in **To** if the file has no recipients, otherwise at the start of the message text. It is a new message: nothing is sent until you press **Send**, **Save Draft** saves it as a new draft, and the file itself is never changed or deleted. It goes from the account whose address is the file's From, or from your default account when the file has no From, as most do. A file with any other X-Unsent value, or none, opens to read as above.

An unsent email that arrives *attached to a message* still opens to read, not as a message ready to send, since anyone can send you one. If you do want to send it, use **Edit as New Message** in its window.

**Edit as New Message.** To start a new message from any message, an opened file included:

- In the main window, select the message and choose **Message → Edit as New Message**.
- In a message window, choose that window's own **Message → Edit as New Message**.
- In either window, choose **Edit as New Message** from the Command Palette (**Ctrl+Shift+P**).

The new message has the same recipients, subject, text, pictures and attachments; the original is left as it was. It goes from your account whose address is the original's From, such as a message you sent; otherwise from the account the original is in, as a forward would, or from your default account for an opened file. For messages in Sent and Drafts, QuickMail reads the message from the server so its Bcc comes with it. It has no keyboard shortcut of its own to begin with; you can give it one under **File → Settings → Keyboard Shortcuts**.

### Message List Views

Use **View → View Mode** (`Ctrl+Shift+V` opens the View menu) to switch how messages are grouped:

- **Messages** — flat list, newest first
- **Conversations** — messages grouped by thread
- **From** — messages grouped by sender
- **To** — messages grouped by recipient

### Selecting Several Messages

In the **Messages** view, hold **Shift** and press **Up** or **Down** to extend the selection one message at a time without opening anything. (In Conversations, From, and To, acting on a group's heading already acts on all of its messages.) For bigger selections:

| Shortcut | What it does |
|----------|--------------|
| `Ctrl+A` | Select every message in the list |
| `Ctrl+Shift+Home` | Extend the selection from the current message to the first one |
| `Ctrl+Shift+End` | Extend the selection from the current message to the last one |

Anything you do next acts on all of them: **Delete**, **Move to Archive**, **Move to Folder…**, **Copy Messages**, **Save**, and so on.

### Filtering the List

**View → Filter** narrows the list without leaving the folder:

| Filter | Shows |
|--------|-------|
| **Show All** | Everything (no filter) |
| **Unread** | Messages not yet read, replied to, or forwarded |
| **Read** | Messages marked as read |
| **With Attachments** | Messages with at least one attachment |
| **Replied** / **Forwarded** | Messages you have replied to / forwarded |
| **To Me** | Messages with one of your account addresses on the To line, leaving out mailing-list mail |
| **Watched** | Messages in conversations you are watching |
| **Flagged** | **All Flagged**, or just the messages carrying one of your named flags |

Every filter is also in the command palette (for example **Show Unread Only**, **Show Flagged Only** or **Show Messages Addressed to Me**), and you can give any of them a key in **File → Settings → Keyboard Shortcuts**. While a filter is on, the window title names it, for example "Inbox - Work — Unread". **Show All**, or **Show All Messages** in the palette, turns it off. A folder remembers its filter along with its other view settings.

### Sorting the List

**View → Sort** sets the order:

| Sort | Orders by |
|------|-----------|
| **Newest First** (default) | Date, most recent first |
| **Oldest First** | Date, oldest first |
| **A → Z** / **Z → A** | Subject in the Messages view; the conversation, sender, or recipient name in the grouped views |
| **Flagged First** | Flagged messages first, then newest first (by name in From and To) |
| **Most Messages** / **Fewest Messages** | Groups with the most / fewest messages first — Conversations, From, and To only |

**Most Messages** and **Fewest Messages** are unavailable in the flat Messages view. In the From view they show at a glance who writes to you most. Each sort is also in the command palette as **Sort: …**.

### Moving to the Next Unread Message

`Alt+Down` moves to the nearest unread message below where you are; `Alt+Up` moves to the nearest
one above. They are also **Next Unread Message** and **Previous Unread Message** in the command
palette, and you can give them different keys in **File → Settings → Keyboard Shortcuts**.

In the **Messages** view they move down or up the list, skipping everything already read. In
**Conversations**, **From**, and **To** they run through every message the tree holds, in group
order — so they cross from one conversation or sender into the next rather than stopping at the end
of the one you are in. Closed groups are searched too, and a closed group holding the unread message
is opened so that message can take focus. It stays open afterwards, like any group you open
yourself.

Below and above mean what they say on screen: which of them is newer depends on how the folder is
sorted.

Both keys act while you are in the message list or a group tree — including when you are moving
through the list with the reading pane open beside it. They do nothing while focus is inside the
reading pane itself, and an open message window has its own keys: **Alt+Left** and **Alt+Right**
already move to the previous and next message there.

While a message tab is showing there is no list to move through, and the two actions are not offered
in that window's command palette. Start one from the main window's palette while the calendar is
open, or while a message tab covers the list, and QuickMail says why instead of going quiet.

Neither wraps around. When there is no unread message left in the direction you are going, nothing
moves and QuickMail says "No unread messages below" or "No unread messages above", so that running
out is never mistaken for a key that did not register. (That is a **Result** announcement — see
[Screen Reader Announcements](#screen-reader-announcements) if you have those switched off.)

### Reaching the Top or Bottom of the List

**Up** and **Down** move one message at a time, and **Home** and **End** go to the first and last
message, in every view. **Ctrl+Home** and **Ctrl+End** do the same: they select the first or last
message, so **Enter** opens the one you reached. In **Conversations**, **From** and **To** they go to
the first and last row. When you are already on the first message, **Up** and **Home** have nowhere
to go, and on the last, neither do **Down** and **End**. QuickMail then plays the **Reached the end
of a list** sound, or, when sounds are off, your sound scheme has none for it, or another sound is
still playing, says "Top of list" or "Bottom of list" (a **Result** announcement). In **Conversations**, **From** and **To**, the bottom is the last row you can
reach, which is a message when the last group is open. See
[The Top and Bottom of the Message List](#the-top-and-bottom-of-the-message-list) for the details.

### Each Folder Remembers How You Left It

Folders do not all want the same treatment. An inbox reads well grouped into **Conversations**; a
folder full of receipts that all share one subject reads terribly that way — it collapses into a
single conversation of a hundred messages.

So QuickMail remembers. Change the view mode, filter, or sort in a folder and that folder opens
that way from then on, including after a restart. Set your inbox to Conversations and your receipts
folder to Messages once, and each stays put.

A folder you have never changed follows the **Display mode** in **Settings → General**, which also
tracks the last choice you made anywhere. So the first time you open a new folder it looks like the
last folder you set up — change it once and it is that folder's own setting from then on.

To hand a folder back to the default, use **Reset Folder View** from the **View → Views** menu or
the command palette. QuickMail confirms with "Folder view reset."

To turn the whole behaviour off, clear **Remember view settings for each folder** in
**Settings → General**. The view mode and sort then apply to every folder at once, as they did
before. Your per-folder settings are kept, so switching it back on restores them.

### Message List Density

**View → Density** sets how much space each message row takes: **Comfortable** (the default) leaves room around each row, **Compact** tightens them so more messages fit on screen. The change applies at once and is remembered. The same choice is in **Settings → Appearance** under **Message List Density**, and **Density: Comfortable** and **Density: Compact** are in the command palette.

Density changes spacing only. What a row says, and what a screen reader reports about it, is identical either way — that is set in [Message List Fields](#message-list-fields).

### Searching

Press `Ctrl+Shift+S`, or `/` in the message list, to open the search box. The list narrows as you type to the matching messages in the folder you are in — an ordinary folder, or a combined one such as **All Inboxes** or **All Mail** — and the number found is announced when you pause. Press **Down** to move into the results. To clear the search and return to the whole folder, press **Escape** in the search box; the number of messages in the folder is announced. If a message is open, it stays open, and it is the selected message in the list if the list has it. From the results, press `Ctrl+Shift+S` to go back to the search box first, or choose **Clear search**. **Tab** goes on to the account list, then the folder tree, the results and **Clear search**, and back to the search box. **Shift+Tab** goes the same way in reverse.

Search reads the whole message, not only what the list shows: the sender, the recipients and Cc, the subject, the text of the message, and the names of its attachments. It searches the copy QuickMail keeps on this computer, so the text of a message is searchable once it has been downloaded — because you opened it, because QuickMail fetched it ahead of time, or because it is inside **Download messages for offline reading** (see [Reading messages without a connection](#reading-messages-without-a-connection)). The sender, recipients, subject and preview are always searchable, and there a match can be part of a word.

**Words.** Every word you type has to be in the message, in any order. A word finds the words that begin with it, so `budg` finds "budget", and capitals and accents don't matter.

- Put words in quotes to find them together, in that order: `"quarterly report"`.
- Put a minus sign in front of a word or quoted phrase to leave out the messages that contain it: `budget -draft`.

**Where a word is.** Put one of these in front of a word, or of a quoted phrase, to look for it in one place only:

| Type | To find it in |
|------|---------------|
| `from:sam` | the sender's name or address |
| `to:ann` | the recipients |
| `cc:lee` | the Cc recipients |
| `subject:invoice` | the subject |
| `body:agenda` | the text of the message |
| `attachment:report` | the names of attached files |

**Which messages.** These narrow the results without looking for any text:

| Type | Finds messages |
|------|----------------|
| `has:attachment` | with attachments |
| `is:unread`, `is:read` | not yet read, or read |
| `is:flagged`, `is:unflagged` | flagged, or not |
| `after:2026-01-15` | received on that day or later |
| `before:2026-02-01` | received before that day |
| `folder:projects` | in a folder whose name contains "projects" — useful in All Mail |
| `account:work` | in an account whose name or address contains "work" |

A minus sign in front of `has:` or `is:` reverses it: `-has:attachment` finds messages with none. Write dates as year, month and day, or the way Windows shows a short date on your computer.

Anything else with a colon in it — `Re:`, a time such as `10:30`, a web address — is searched for as ordinary text, so pasting a subject line works.

Everything combines: `from:sam budget -draft is:unread after:2026-01-01` finds unread messages from Sam since the start of the year that mention the budget and don't mention a draft.

### Advanced Search

Press **Ctrl+/**, or choose **View → Advanced Search…**, to search with a form instead of typing the syntax. You can assign a different shortcut in **File → Settings → Keyboard Shortcuts**.

The form has a field for each part of a message — **Words anywhere**, **From**, **To**, **Cc**, **Subject**, **Body** and **Attachment name** — and for the conditions: **Has attachments**, **Read state**, **Flag**, **Received from** and **Received up to** (both days included). Every word in a field is looked for in that part of the message, so **From** `Sam Smith` finds a sender with both words in the name or address. **Words anywhere** also takes everything the search box understands, such as `folder:projects`.

Under **Look in**, choose where to search:

- **This folder** searches the folder you were in, exactly as the search box does: the search box opens showing the search, so you can see how it is written and change it there.
- **Every folder of these accounts** searches all of your mail in the accounts you leave checked — every account, unless you uncheck some — including Sent and Trash. The results open as a **Search results** folder.

The accounts are a single list: **Tab** reaches it, **Up** and **Down** move between accounts, and **Space** checks or unchecks the one you are on. Below it, **Also search the mail server** asks each account's server as well as this computer — for mail older than the **Sync range**, or whose text was never downloaded (see [Searching the server too](#searching-the-server-too)). When a search of this computer alone finds nothing, QuickMail says so and suggests it.

Press **Enter** to search. When something is found the form closes, focus moves to the first result, and the number found is announced. When nothing is found the form stays open with focus back in **Words anywhere**, so you can change the search and try again. A search of every folder of your accounts leaves you in the folder you were in; a search of **This folder** leaves its words in that folder's search box. While a search is running, **Escape** waits for it to finish. **Clear** empties the fields but keeps your choice of where to look, and **Escape** closes the form. **F6** moves between the fields, **Look in**, the list of accounts and the buttons.

#### Searching the server too

Search looks at the mail on this computer. To also find mail that isn't here — older than the **Sync range**, or whose text was never downloaded — check **Also search the mail server** in Advanced Search, or with Search results already open choose **Search the Server** on the results bar, or **Search the Server Too** in the command palette. QuickMail asks each account's mail server for the same search and adds what it finds that the results don't already have; you hear how many more were found, or that there were none. An account whose server refuses the search is named, and the others still count; one QuickMail already knows is offline is left out quietly.

What each server can search for differs. Gmail and Microsoft 365 search the whole mailbox at once — for Gmail that is everything except Spam and Trash, and a search naming a folder goes folder by folder instead. Other mail servers are asked one folder at a time, which takes longer on a large account, and some search the text of a message more thoroughly than others. Messages found this way are shown but not kept: they stay in the results until you refresh or close them.

#### Saving a search

While a **Search results** folder is open, **View → Views → Save View…** — or **Save Search as View…** in the command palette — saves it as a view, with a name and, if you like, a keyboard shortcut. Choosing the view later runs the search again, so it always shows what matches now.

The **Search results** folder works like any other folder: every view, sort, filter and message command applies, and the search box searches within the results. Above the list, a bar shows how many were found and for what, with **Change Search** — or **Ctrl+/** — to reopen the form with this search filled in, and **Close** — or **Escape**, anywhere but in the search box, the toolbar or an open message — to go back to the folder you started from. New mail that arrives while the results are open joins them if its sender, recipients, subject or preview match; a message that matches only in its text appears the next time the results are refreshed with **F5**.

The first time you start a version of QuickMail with this search, it builds its index of the mail it already has, in the background, newest mail first. Until that finishes, older messages are found by their sender, recipients, subject and preview only. When QuickMail runs in online mode (`--online`) there is no copy on this computer, so search matches the sender, recipients, subject and preview of the messages in the list, and `cc:` and `attachment:` find nothing.

### Searching Folders

Press `Ctrl+Shift+Y` (or **View → Search Folders…**) for a list of every folder, including All Inboxes and the other merged folders. Focus starts in the list, so **Up**, **Down** and **Enter** work at once; press `/` to move to the search box and type to narrow the list.

### Refreshing

Press **F5** to refresh the folder you are in. With a saved view active, **F5** refreshes the view, so you stay in it.

### Send and Receive

Press **F9** (or **Message → Send and Receive**) to send and check for mail in one step. QuickMail first sends anything waiting in the Outbox, then checks the Inbox of every account. When it is done it tells you, in one sentence, what was sent and how many new messages are in your Inboxes, for example "Outbox: 1 message sent. 2 new messages." or just "No new messages." A new message that one of your rules moves out of the Inbox is not counted. New messages appear in the list and play the new-mail sound, as they do when they arrive by themselves. If an account could not be checked, QuickMail names it. When the Outbox is empty, nothing is said about it. While you are offline, **F9** tells you so instead of waiting for the server.

QuickMail also checks for new mail by itself. Most mail servers tell QuickMail the moment a message reaches your inbox, so it appears right away. The **Check for new mail every** setting in **Settings → General** adds a regular check behind that (every 5 minutes unless you change it), which also catches changes made in other mail programs. **Off (server push only)** leaves it to the server.

### Sync Range

**View → Sync Range** decides how far back QuickMail keeps mail on this computer: **Last 7 Days**, **Last 30 Days** (the default), **Last 6 Months**, **Last 1 Year**, or **All Mail**. The same choice is **Sync range** in **Settings → General**. Older mail is still on your server; it is just not in QuickMail's lists, or in searches of the mail on this computer. A wider range means more to download the first time, and more disk space used.

[POP3 accounts](#pop3-accounts) are the exception. Their mail is kept on this computer, not on a server, so their folders always show everything they hold, whatever the range.

### The Status Bar

Press **Ctrl+9**, or cycle to it with **F6**, to reach the status bar. **Left** and **Right** move between its parts, and **Tab** leaves it.

| Part | Shows |
|------|-------|
| **Status** | The message count and when mail was last checked, for example "7,326 messages. Synced 9:48 AM", or "Syncing mail…" while a check runs |
| **Connection** | "Connecting…", "Syncing…", how many accounts are connected, **Offline**, or an error |
| **Update** | Shown only when a new version is out. Press **Enter** to open the release page |
| **Rules** | How many client-side rules are on or off and when they last ran. Press **Enter** or **Space** to open the Rules Manager |
| **Offline reading** | Shown only when **Download messages for offline reading** is on |
| **Sync progress** | Shown only while mail is being checked |

### Command Palette

Press **Ctrl+Shift+P** to open the command palette. It opens with focus in a filter box, and below it every command, sorted by category and then by name, with each command's shortcut key where it has one. This is the fastest way to discover and run any action in the app, including the many that have no shortcut key.

**Start typing and the list narrows to what matches.** You do not have to type the start of a command's name, or even whole words:

- **Any part of the name.** Typing `arch` finds **Move to Archive**.
- **The initials.** Typing `gtf` finds **Go to Folder**.
- **The category.** Typing `mail` lists the Mail commands.
- **Several words, in any order.** Typing `arch mail` finds the Mail category's Archive command.

The best match is always at the top of the list and is the one **Enter** runs. The command at the top is reported as it changes, and so is each command you reach by arrowing **Up** and **Down** — reported by Windows from the list itself, not announced by QuickMail over the top of it, so no announcement setting can switch it off. When a keystroke narrows the list without changing the command at the top, you hear the new count on its own — "3 commands" — because nothing else would tell you the list had moved.

Focus stays in the filter box the whole time, so you can keep typing to narrow further without moving anywhere first.

**Escape** clears the filter if you have typed anything, and closes the palette if the box is already empty. **Page Up** and **Page Down** move through the list ten at a time. If nothing matches what you have typed, you hear "No matching commands", and Enter says so too rather than doing nothing silently.

The palette opens from anywhere in the main window, including while you are reading a message in the reading pane. Closing it puts you back where you were reading, and a command you choose runs before focus returns to the message.

Other windows have their own palettes on the same key — the compose window, an open message, the address book, the rules window and more — listing the commands that belong to that window.

### Keyboard Customization

Open **File → Settings → Keyboard Shortcuts** to reassign any shortcut to a different key. Select a command's field and press the key combination you want — QuickMail captures it, shows you what it heard, and asks you to confirm with **OK**, pick another with **Change**, or **Cancel**. If the combination is already assigned to something else, a warning names the existing command so you can decide whether to reassign it. That includes QuickMail's own keys, such as **Ctrl+Shift+B** for the address book, not just keys you assigned. Changes take effect immediately and survive restarts.

**When you reassign a key.** Choosing **OK** takes the key from the command that had it. If that command had the key as its own default, it is left with no shortcut, and the list shows none for it; **Restore Default** gives it back. If another command has that key by then, QuickMail asks before taking it from that command. QuickMail tells you what happened to the other command, for example "Address Book now has no shortcut". If it had a key you assigned, it goes back to its default key when nothing else is using that key, and otherwise is left with no shortcut. A few commands share a default key on purpose and act on whatever has focus: **Delete** deletes a message in the message list and a folder in the folder tree, and **Alt+Up** and **Alt+Down** move between unread messages in the message list and move an item in the folder tree. Giving one of them back its own default key is not reported as a conflict with the other.

**Finding a command in the list.** Type the first letter of a command's name to move to it, and type the same letter again to move to the next command that starts with it. Typing several letters quickly matches more of the name, as in the folder list.

**Your keys show everywhere.** A key you assign is the one shown after the command in the menus, in toolbar tooltips and in the command palette. It is also the key screen readers are given as the command's shortcut key, so they can read it with the menu item or button. Whether that key is read out is a setting in your screen reader, not in QuickMail.

**Bare keys as shortcuts.** You can assign a shortcut with no modifier key using **Delete, Backspace, Insert, or any function key (F1–F24)** — for example, bare **Delete** to delete a message, or **F5** to sync. (Bare **Delete** ships as a default binding for exactly this reason.) Plain letters, digits, and the Spacebar cannot be bound on their own — they would swallow ordinary typing — so pair them with **Ctrl**, **Alt**, or **Shift**. **Enter**, **Escape**, and **Tab** are reserved for navigating dialogs and are never captured as shortcuts.

### Checking for Updates

QuickMail checks for a newer release in the background each time it starts. The top entry of the **Help** menu always shows the result: **"No updates available — running version X.Y.Z"** when you are current, or **"Update available: vX.Y.Z"** when a newer release exists. If an update is found, a spoken announcement follows a few seconds after launch; the background check itself is silent when you are already up to date.

Installed copies download and install updates automatically, and both that behavior and its notifications are configurable — see [Installing and Updating QuickMail](#installing-and-updating-quickmail) for the full walkthrough.

**The portable exe does not update itself.** If you run the standalone `QuickMail.exe`, the Help menu entry still tells you when a new version exists; activating it opens the releases page, and updating remains a manual download of the new exe.

The **Help** menu also has a **Keyboard Tutorial** entry, a short interactive walkthrough of core navigation (F6 pane cycling, Ctrl+1/2/3, the command palette, and Escape) for anyone new to the app.

### Reporting a Bug

Choose **Report a Bug** from the **Help** menu (also available from the command palette) to open a report window without needing a GitHub account. Fill in a summary and, optionally, what happened, what you expected, and steps to reproduce; a **Preview** box always shows exactly what will be sent. Reports are filed as public issues on GitHub that anyone can read, whether you send one here or submit it on GitHub yourself, so don't include email addresses, names or message content. Press **Send** to file it directly, or **Copy report and open GitHub** to submit it under your own GitHub account.

This is one of three ways to report a problem. See **[Reporting Issues](#reporting-issues)** for all three — including email — and guidance on which to choose.

---

## Reading Mail

### Opening a Message

Press Enter on a message in the list to open it in the reading pane (or in a new tab or window, depending on the **Message Open Mode** setting in **Settings → Windowing**). Press **Ctrl+Enter** to open it in a new window whatever that setting is. **Open in New Window** and **Open in New Tab** are also on the **Message** menu and in the Command Palette. A draft, or a message waiting in the Outbox, opens for editing instead, as it does with Enter.

### Reading Pane

The reading pane renders HTML messages with WebView2. Web links open in your default browser. When QuickMail can't open a link, it writes "Could not open the link." at the end of the message.

**Email links open a new message in QuickMail**, not in your default mail program. The new message has the link's addresses and, if the link gives one, its subject, as a single line of up to 255 characters. Everything else the link asks for is dropped: copies to other people, message text and attachments. The message is sent from the account the message with the link came to.

**Moving through a message.** **Shift+Tab** from the first link in a message, or from the message text before it, moves back to the header fields. **Tab** from the last of them, the date or the attachments, goes into the message. When you come back to the main window while reading, focus returns to where you were in the message: after you close a new message you opened from a link, or when you switch back to QuickMail with **Alt+Tab**.

Nothing in a message can run on your computer: scripts, embedded objects, frames, and forms are blocked or removed before it is shown. A message with a very large layout, such as some newsletters and statements, may be shown in a simplified form so the reading pane stays quick to move through.

**Links have a context menu.** With a link focused, press **Shift+F10** or the Applications key (or right-click it) for **Open**, **Copy Address**, and — when the link's text is not simply its address again — **Copy Text**. On an email link, **Open** starts a new message with the link's addresses and subject, as activating the link does. **New Message to This Address** (last in the menu) starts one with only the address, and no subject. On an email link, **Copy Address** copies just the addresses the message would go to. A copy that works says nothing — it did what you asked, and it clears any earlier failure notice. A copy that fails writes a line at the end of the message, starting **QuickMail:**, saying what could not be copied. Read to the end of the message to find it. In the reading pane and in a tab it also goes to the status bar, so **Ctrl+9** reads back the most recent one.

That line is not usually spoken as it appears: it is written just as the menu closes, while your screen reader is announcing its way back into the message, so it arrives in the middle of that and is passed over. It is there to be found rather than to interrupt — which is the right trade for something that only happens when the clipboard is briefly held by another program. Copying the address is how you check where a link actually goes before following it, and comparing it with the link's text is how you spot one that does not go where it says it does. Closing the menu returns you to the link you opened it on, not to the top of the message. The menu is offered for ordinary web and email links; it does not appear on the **Accept** / **Tentative** / **Decline** buttons of a meeting invitation, which are internal to QuickMail.

**Pictures.** Pictures sent inside a message are shown; pictures a message links to on the web are not loaded, and their descriptions are shown instead, so no message can tell its sender you opened it. See [Pictures](#pictures) for what is shown and when, the setting that controls it, and how pictures are kept safe.

Press **F6** or **Shift+F6** to move between the reading pane and other panes.

### Plain Text View

Toggle a sticky preference to read all messages as plain text instead of HTML. When on, QuickMail renders each message from its original plain-text part (or from text extracted from the HTML if the sender included no plain-text part). This gives a cleaner, low-noise read — useful when you want a simpler layout, or when you want to inspect a suspicious message's raw text.

Toggle plain text view four ways:

| Method | How |
|--------|-----|
| **Command Palette** | Press `Ctrl+Shift+P`, type "Toggle Plain Text View", press Enter |
| **View menu** | Open the **View** menu and activate the **Plain Text View** item (a checkable toggle) |
| **Keyboard shortcut** | Press **Ctrl+Shift+H** |
| **Settings** | Open Settings (Ctrl+,), navigate to the General tab, and check **Read messages as plain text** |

The setting persists across app restarts and applies to the reading pane, message tabs, and standalone message windows. When a message has no plain-text part, QuickMail shows a note before the extracted text: "This message has no plain-text version; showing text extracted from the HTML."

### Message Windows

When **Message Open Mode** is set to **Window**, messages open in a separate window. Each window has a full menu bar (**File, Message, Navigate**), a toolbar, and a command palette. Shortcuts work the same as in the main window:

| Shortcut | Action |
|----------|--------|
| `Ctrl+N` | New message |
| `Ctrl+R` | Reply |
| `Ctrl+Shift+R` | Reply All |
| `Ctrl+Shift+F` | Forward |
| `Delete` | Delete |
| `Ctrl+Shift+M` | Move to Archive |
| `Ctrl+Q` | Mark as Read |
| `Ctrl+U` | Mark as Unread |
| `Ctrl+Shift+G` | Grab Addresses |
| `Ctrl+Shift+W` | Watch or unwatch this message's conversation |
| `Alt+A` | Focus the attachment list |
| `Ctrl+S` | Save |
| `F12` | Save As |
| `Ctrl+P` | Print |

Deleting a message from its window, or moving it to the Archive folder, closes the window and returns focus to the originating position in the message list. If the account has no Archive folder, or the message is already in it, the window stays open and says so.

A message window's status bar says where the message sits in its folder, for example "Message 3 of 47". **Alt+Left** and **Alt+Right** go to the previous and next message. When there is none, QuickMail says "No more messages." **F6** and **Shift+F6** go to the toolbar, the header fields, and the message in turn. **Ctrl+W** or **Ctrl+F4** closes the window, and so does **Escape** in the message or the header fields. Focus goes back to that message in the list. If a message can't be loaded or shown, QuickMail says why and focus goes to **Subject**. To try again, choose **Show Message Again** in the command palette (**Ctrl+Shift+P**). **Navigate → Move to Main Window** (also a toolbar button and a palette command) moves the message into a tab in the main window and closes its own window.

### Which Message a Command Acts On

This is for commands such as Delete, Move to Archive, Move to Folder, Copy to Folder, Cut and Copy Messages, Pick Flag, Save, Print, Reply, Reply All, Forward, Edit as New Message, Create Rule from Message, Watch Conversation, Properties, and marking as read or unread.

- While you are reading a message, in the reading pane or a tab, the command acts on that message only, whatever is selected in the message list. That includes its header fields and its attachment list.
- When you are in the message list, it acts on what is selected there. Delete, archive, move, copy, save and mark act on all of it: several messages, or a whole conversation or group.
- In the folder tree, the account list or the search box, it acts on what is selected in the message list, even with a message open in the reading pane. Some keys do something else there. Delete in the folder tree is for the folder. In the search box, the keys that type, edit or move in text, such as Delete and Backspace, work on what you typed, even if you have given one of them to a command. If a message in a tab covers the message list, the command acts on that message.
- In the status bar, it goes by whether you were last in the message or somewhere else in the window. If you press F6 to go from the message you are reading to the status bar, the command acts on that message.
- From the menu bar, the toolbar or the command palette, it goes by where you were before you opened it. If you press F6 twice to go from the message you are reading to the toolbar, its buttons act on that message.
- After you delete, archive or move the message you are reading, it closes and you are back in the message list. In the reading pane, another message you had selected in the list is still selected. In a tab, the next message is selected, or the one before if you were reading the last. Going to a message's tab selects that message in the list.
- In a message window, commands act on the message that window is showing. After **Alt+Left** or **Alt+Right**, that is the message you were reading until the next one has loaded. If the window has no message to show yet, QuickMail says "The message is still loading."

### Attachments on a Received Message

When a message has attachments, they appear in an **attachments list** just below the header fields (Subject, From, To, Date). Each one shows its file name followed by its size, and screen readers read both. This works the same way in all three reading modes — reading pane, tab, and window.

Reach the attachment list in either of two ways:

- Press **Alt+A** to jump straight to it from anywhere in the open message. If the message has no attachments, QuickMail announces "No attachments."
- Press **Shift+Tab** from the first link in the message body, or from the message text before it, to step back into the header area; when the message has attachments, focus lands on the attachment list.

Once focus is on the list, arrow between attachments and use:

| Shortcut | Action |
|----------|--------|
| `Enter` | Open the selected attachment |
| `Alt+Enter` | Show the attachment's properties |
| `Ctrl+C` | Copy the selected attachment to the clipboard |
| `Shift+F10` (or the Menu key) | Open the context menu: **Save…**, **Save All…**, **Open**, **Copy**, **Copy All** |

#### Copying attachments

**Ctrl+C** on an attachment, or **Copy** in the attachment list's context menu, puts it on the Windows clipboard as a file. Paste it into Explorer or onto the desktop to save it there, or into a message you are writing to attach it. **Copy All** copies every attachment of the message at once; it is also in the command palette as **Copy All Attachments**. QuickMail downloads the attachments first if it has not already, and tells you when they are copied.
#### Saving attachments without opening the message

You can save a message's attachments straight from the message list. Open the context menu on the message (Shift+F10 or the Applications key) and choose **Save All Attachments…**, then choose a folder. Every attachment is saved there. With several messages selected, or a conversation or sender group's heading, the attachments of all those messages go into the one folder. Saving attachments does not mark a message as read.

If none of the selected messages have attachments, QuickMail says so and does not ask for a folder. A file is never replaced: if the folder already has a file with the same name, or two attachments share a name, the later one is saved with a number added, such as "image001 (2).png". **Save All Attachments** is also in the command palette, and has no key until you give it one in keyboard customizations.

### Saving and Printing Messages

You can save a message to a file, or print it. **Save** and **Save As…** act on everything selected: one message, several selected messages, or a whole conversation or sender group when its heading is selected. **Print** acts on one message. While you are reading a message, all three act on that message.

| Shortcut | Command | What it does |
|----------|---------|--------------|
| `Ctrl+S` | **Save** | Saves in your default format, into your save folder, without asking. |
| `F12` | **Save As…** | Asks where to save and in which format. |
| `Ctrl+P` | **Print…** | Opens the Windows Print dialog. |

All three are on the **File** menu, and Save As and Print are also on a message's context menu. They work the same way in the reading pane, a tab, and a message window, and they are in the command palette.

**Formats.** You can save a message in four formats:

- **Email message (.eml).** The original message exactly as your mail server holds it, attachments included. Any mail program can open it, and so can Windows. This is the default, and it is the only format that keeps everything.
- **Text file (.txt).** A block of details, then the message's own text. It opens in Notepad or any editor.
- **Web page (.html).** The same details, then the message with its formatting, headings, tables and links. It opens in any browser.
- **PDF (.pdf).** The web page as a PDF. The PDF is tagged, so its headings and tables come through to a screen reader.

The text, web page and PDF formats all start with the same details, in words rather than raw headers: subject, sender, reply-to address if it is different, recipients, date, the account and folder the message is in, whether it has been read, flagged, replied to or forwarded, and its attachments by name and size. Meeting invitations also list the meeting, its time and place, and the organizer.

**Pictures.** A saved web page, a PDF and a printout show the same pictures the reading pane does. Pictures included in the message are written into the file itself, unless **Show pictures included in messages** is off. Pictures from the web are included only if QuickMail already loaded them this session, with **Load Pictures** or the setting; saving never fetches one. Any picture left out shows its description in its place. Nothing in a saved web page runs or loads from the internet when you open it: its pictures are part of the file. The Email message format keeps the message exactly as it was sent, pictures and all, and Text keeps descriptions only. See [Pictures](#pictures).

**Where Save puts files.** Save uses the format and folder set in **Settings → General → Saving Messages**. The default is **Email message** in your **Documents** folder. Each file is named from the subject, sender and date, for example *Your order has shipped - Jane Smith - 2026-09-17 1432.eml*. Save never replaces or duplicates a file without asking. If you have saved the message there before, Save opens the Save As dialog on that name, so you can pick another name or folder; choose the same name and Windows asks whether to replace it. If you save several messages and some were saved there before, QuickMail asks once: **Yes** replaces those copies, **No** keeps both and saves new copies beside them, and **Cancel** saves nothing. The status bar says what was saved and where.

**Save As.** For one message, Save As opens the standard Save dialog with the file name filled in. Choose a different format with **Save as type**. For several messages, the dialog's title says how many. Choose a folder and a format, and each message is saved under its own name. Save As starts in the folder you used last time, and it does not change your default format or folder.

**When the original is not available.** An email message file has to come from your mail server. When QuickMail cannot reach the server, or the server no longer has the message, Save As does not write something else in its place. It says why and asks whether you want to choose another format. The text file, web page and PDF formats work offline for any message whose text is on this computer.

For POP3 accounts, QuickMail keeps the original of every message it downloads, so it can always save one. Messages downloaded before version 0.8.47 kept their original only if they had attachments. For others, QuickMail downloads the original again if it is still on the server. If it is not, the message can still be saved in the other formats.

### Message Properties

**Alt+Enter** opens a read-only Properties window for whatever is selected:

| Selected | Shows |
|----------|-------|
| A message | Its headers, where it is stored, and its format and attachments. **Full headers** adds every header the message carries |
| A conversation, sender, or recipient group | Message count, unread count, dates, and who is in it |
| A folder | Its name, path, account, and message counts |
| An account | Its servers, ports, security, sign-in method (never a password), and a **Sync** section: messages cached on this computer, the oldest one, and the sync range |
| A contact or a group in the address book | Name and address, groups and members, when last used |
| An attachment | File name, type, and size |

Focus starts on the list of properties; **Up** and **Down** move through it, and section names are rows of their own. **Enter** or **Ctrl+C** copies the row you are on as "Field: Value". **Copy all** copies everything as text, section by section, and **Escape** closes the window.

On a conversation, or on a sender's group in the From view, **Alt+Enter** lists the senders the same way, each as name and address. A sender's group is gathered by name, so if mail under that name came from more than one address, every address is listed. That way, someone else using a familiar name shows up there.

#### Full headers

A message's Properties window has two more buttons, for the headers the message arrived with: the `Received` lines from each server it passed through, the authentication results, list and mailer headers, and the rest.

- **Full headers** (**Alt+H**) fetches them and lists them at the end of the properties list, under a **Full headers** section, one row per header and in the order the message carries them. If you press it straight after opening Properties, or focus is still on the button when they arrive, focus moves to that section's name. If you moved anywhere in the window first, focus stays where you are. A header written over several lines is shown on one, and encoded text is shown as plain text. **Enter** or **Ctrl+C** copies a row, as anywhere else in the list.
- **Copy raw headers** (**Alt+R**) copies the headers exactly as the server holds them, line breaks and all. That is what a mail administrator or a spam report asks for. You don't need to choose **Full headers** first.

Once the headers are loaded, **Copy all** includes them too.

QuickMail only fetches the headers when you ask for them, so opening Properties never waits on the server, and fetching them doesn't mark the message read. For an IMAP or Microsoft 365 account it fetches the headers, not the message body or its attachments. For a POP3 account they come from the copy kept on this computer, downloading it once if needed. For a message opened from a file, they come from that file. If the headers can't be fetched, the window says why: the server can't be reached, or the message is no longer on it. A message waiting in the Outbox has not been sent yet and has no headers to show, so it doesn't offer these buttons.

A message with an unusually large set of headers is listed only in part: at most 1,000 headers, and at most about 2,000 characters of any one header. A row at the end says what was left out, and **Copy raw headers** copies all of it. Headers longer than 1 MB in all are cut off there, and a **Truncated** row says so.

### Marking as Read or Unread

Press `Ctrl+Q` to mark the selected message or messages as read. Messages are also marked read when you open them.

Press `Ctrl+U` to mark the selected message or messages as unread again.

- With a conversation, or a sender or recipient group, selected, both commands mark all of its messages.
- While you are reading a message, both commands act on that message, whatever is selected in the message list. `Ctrl+U` leaves the message open, and it stays unread until you open it again. Opening it from the message list marks it read, also when it already has a tab. Switching to another tab and back, or moving the message between the reading pane, a tab, and a window, leaves it unread.
- On the tab strip, both commands act on the message on show, not on the tab you have arrowed to.
- QuickMail says what was marked. If there is nothing to mark, it says why, such as "The message is already unread."
- **Mark as Read** and **Mark as Unread** are also on the **Message** menu, in a message's context menu (**Shift+F10**), and in the command palette. From the **Message** menu and the command palette, they act on whatever the key would have acted on before you opened it.
- For IMAP and Microsoft 365 accounts, the change is made on the server too, so your other mail programs show it. For POP3 accounts it is kept on this computer.
- The server can only be told while QuickMail is connected to it. A change made offline is not sent later, and the message goes back to the server's state the next time QuickMail checks for mail. Mark it again once you are connected.

When you are writing a message, `Ctrl+U` is Underline.

### Deleting Messages

Press **Delete**. Deleted messages go to Trash. Press `Ctrl+Shift+E` to empty the Trash of the account whose folder you have open, including that account's own All Mail. When you are in the folder tree, it acts on the folder you are on instead, even if you haven't opened it. It empties the Trash of that folder's account, or of the account itself when you are on an account's name. On a heading, such as Favorites, it asks you to open a folder first. **Empty Trash** on the menu, the toolbar and the command palette works the same way: it goes by the folder you are on if you came from the folder tree, and by the folder you have open if you didn't. A saved view empties the Trash of the accounts its folders are in, leaving out shared mailboxes unless the view holds only that mailbox's folders. All Inboxes, All Trash and the other All folders empty the Trash of every account they show, which doesn't include shared mailboxes. From search results, a contact's mail, the Outbox or the Calendar, Empty Trash says to open a folder of the account first. With a search typed in the folder you have open, it says to clear the search first. The question before it names each account whose Trash it empties, with the number of messages in each as the server counts them, or as last counted when the server can't be reached. When every Trash it would empty is already empty, it says so and asks nothing, and any messages still showing in a Trash you have open are taken off the list. This check comes only when Empty Trash is going to ask first. An account with no Trash folder isn't listed. If an account's Trash is no longer the folder you were asked about when you answer, or its server can't say which folder is its Trash, nothing in it is deleted, and a message box says so. With more than one account, the result names the account too.

Deleting a message that is already in Trash, or in All Trash, deletes it permanently. QuickMail asks first: "Permanently delete this message? It can't be recovered." For several messages, it says how many. **No** is the default answer, so pressing Enter keeps the messages, and focus stays where it was. Press **Y** to delete them. If you select messages from several folders, such as in search results, and only some are in Trash, the question says so, for example: "1 of these 6 messages is in Trash and will be deleted permanently. It can't be recovered. The other 5 will be moved to Trash." **Y** deletes the Trash messages permanently and moves the others to Trash. **No** keeps all of them.

Some mail servers give an account no Trash folder. When you delete in an account like that, QuickMail asks whether to delete the messages permanently, since there is nowhere to recover them from. Choose **Yes** to delete them for good, or **No** to keep them; they go back in the list where they were.

Deleting a folder works the same way. Its messages normally go to Trash. In an account with no Trash folder, QuickMail says any messages in the folder will be deleted permanently and can't be recovered, and asks before deleting it. **No** is the default answer. If QuickMail couldn't check for a Trash folder before asking, and finds there is none only when it starts deleting, it stops and asks again with that warning. Nothing is deleted until you answer **Yes** to it. An account's standard folders can't be deleted: its Inbox, Sent, Drafts, Trash, Junk and Archive, on Gmail All Mail, Important and Starred, and the four built-in folders of a POP3 account. **Delete Folder** says so in a message box, without asking, and nothing is moved. The same goes for other items in the folder tree that aren't folders, such as an account, a heading or All Inboxes. (On a saved view, **Delete** deletes the view.) Press **Enter** or **Escape** to close the message, and focus is back on the item you chose in the folder tree.

These are the same folders **Rename** won't rename. A folder that only has a standard folder's name is yours, and can be deleted and renamed like any other. Examples are a folder called Archive inside another folder, a Gmail label called Spam, or a second Deleted Messages folder the account doesn't use.

Before emptying, QuickMail tells you how many messages will be permanently deleted and asks you to confirm, since this cannot be undone. When the account's Trash folder is inside another folder, such as "Clients/Trash", the question names it. **No** is the default answer, so pressing Enter keeps your messages; press **Y** to empty the Trash. To skip the question, clear **Confirm before emptying trash** under **Mail Actions** in **Settings → General**. With it off and more than one account, QuickMail still asks if no folder is open, or if you use Empty Trash from the folder tree and the tree and the folder you have open are for different accounts. All Inboxes, a contact's mail and the Outbox count as different. The question names the account.

### Archiving Messages

Press **Ctrl+Shift+M** to archive the selected message — move it to your account's Archive folder instead of deleting it. Use this for mail you want out of your inbox but want to keep. **Delete** is unchanged and still moves messages to Trash.

The command is named **Move to Archive** — it is on the message menu and the message context menu (Shift+F10), and in the command palette. Archiving works from every view. In the **From**, **To**, and **Conversations** groupings, archiving a group moves the whole group at once, the same way Delete does. The **Ctrl+Shift+M** shortcut can be changed in **File → Settings → Keyboard Shortcuts**.

**Each account archives to its own folder** — there is no single shared Archive folder. QuickMail uses the folder your provider marks as the Archive folder automatically, so most accounts need no setup. To choose a different folder, select a folder in the folder tree, open its context menu (Shift+F10), and choose **Set as Archive Folder**; choose **Use Automatic Archive Folder** to return to the automatic one.

Gmail has no dedicated Archive folder, so pick one for the account. The recommended choice is a label of your own: create a Gmail label named **Archive**, then select it in the folder tree and choose **Set as Archive Folder**. Archiving a message moves it out of the inbox and onto that label — which is what archiving means in Gmail — and it gives you a folder that holds only what you archived.

Setting **[Gmail]/All Mail** as the Archive folder also works and archives correctly, but that folder holds your entire mailbox, not just archived mail. Prefer a label unless you specifically want All Mail.

If an account has no Archive folder and you have not set one, QuickMail tells you rather than doing nothing.

**All Archive** in the folder tree gathers every account's archived mail into one list, alongside All Inboxes, All Drafts, All Sent, and All Trash. It follows each account's own archive setting — including a folder you chose with **Set as Archive Folder** — so it shows exactly the mail **Move to Archive** put there. Accounts with no Archive folder simply contribute nothing. This is the other reason to prefer a Gmail label over **[Gmail]/All Mail**: an account pointed at All Mail contributes its entire mailbox to All Archive, because for that account All Mail *is* the archive.

### Tabs

Set **Settings → Windowing → Message Open Mode** to **Tab** and each message you open gets its own tab, in a strip above the message list. The first tab is always the message list itself. **Escape** in a message tab goes back to the list and leaves the tab open; **Ctrl+W** closes it. When you close the tab you are reading, you go to the tab that takes its place. If no message tab is left, you go to that message in the list, if it is there. A message's tab also closes when you delete, archive or move the message. If you do that from the tab strip in a grouped view, such as Conversations, focus stays in the strip, on the list's tab. If the message is removed some other way while you are reading its tab, such as by another program, the tab can stay until you go to another one.

| Shortcut | Action |
|----------|--------|
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab |
| `Ctrl+W` or `Ctrl+F4` | Close the tab. In reading-pane mode, close the message you are reading; if you opened it from the list, a tab behind it stays open |
| `F6` / `Shift+F6` | Next / previous pane. The tab strip is one of them while it is showing |
| ``Ctrl+Shift+` `` | Tab list: **Up** and **Down** to choose, **Enter** to go there, **Escape** to leave it |

In the tab strip, **Left** and **Right** move through the tabs. Each tab has two stops: its name (**Enter** or **Space** shows it) and its close button (**Enter** or **Space** closes it).

The command palette has **Close Other Tabs**, **Move Tab Left**, **Move Tab Right**, and **Move Tab to New Window**, which moves the message into a window of its own without reloading it. None has a key until you give it one.

---

## Composing Mail

### Opening a Compose Window

| Shortcut | Action |
|----------|--------|
| `Ctrl+N` | New message |
| `Ctrl+R` | Reply |
| `Ctrl+Shift+R` | Reply All |
| `Ctrl+Shift+F` | Forward |

**Ctrl+N** also works in a message window and in any message you are writing, including a reply or forward, and is on their **File** menu. The new message comes from your default account. With no default account, it comes from the account of the message you are reading or writing.

### Compose Panes

Press **Tab** to move through From, To, Cc, Bcc, Subject and Add Files (and the attachments, when there are any) to the message body. In the body, Tab types a tab. **Shift+Tab** moves back out of the body through those fields to From, then on to the **Compose mode** box and the buttons: Cancel, Save Draft, Save as Template, Insert Template and Send. In HTML mode the formatting toolbar comes between From and the Compose mode box. Send with **Alt+S** or **Ctrl+Enter**.

Press **F6** to move between the parts of the window: the address fields, the formatting toolbar, the message body and the buttons at the bottom. **Shift+F6** goes the other way. F6 lands on From in the address fields, on the toolbar item you last used, and on Send in the bottom row, or the first button that is available while Send isn't, such as while a message is sending. The formatting toolbar is shown only in HTML mode, so in Plain Text and Markdown F6 skips it.

You can also jump directly to a field:

| Shortcut | Destination |
|----------|-------------|
| `Alt+U` | Subject field |
| `Alt+M` | From account |
| `Alt+Y` | Message body |

### Choosing Which Account Sends

Press **Alt+M** to reach the **From** list, then arrow to the account you want. Press **Enter** and QuickMail confirms your choice — "IdeaPlace used as From address". You can also expand the list with **Alt+Down Arrow**, arrow to an account, and press Enter; the same confirmation follows.

Arrowing past accounts does not announce anything extra, since your screen reader is already reading each account name as you go. The confirmation comes when the choice settles — on Enter, when the expanded list closes on a different account, or when you leave the From field having changed it. It uses the **Announce action results** setting, so turning that off turns this off with it.

Enter in the From list never sends the message. Sending is **Alt+S** or **Ctrl+Enter**.

### Address Autocomplete

Start typing a name or address in To, Cc, or Bcc. QuickMail searches your address book and recent contacts. People whose name, a word of their name, or address begins with what you typed come first; after them come those who only contain it. A contact group whose name matches is offered too, after the people, so a single Tab never adds a whole group by accident; type the group's whole name to put it first. Choosing a group adds all its members.

When suggestions appear, the first one is selected, ready for **Tab**, while you stay in the field. The field tells Windows that it controls the suggestion list, the way Windows' own search boxes do, so a screen reader that supports suggestion lists can tell you the list appeared, read the selected suggestion and its place in the list, and tell you when the list closes. Press **Tab** to enter that first suggestion; you stay in the field, ready for the next address, and QuickMail says what went in, for example "jane@uni.edu added in To field", or for a group "3 addresses from group 'Team' added in To field" (an action result, so **Announce action results** decides whether you hear it). Type another letter to narrow the list. Tab only enters a suggestion you are typing towards, one whose name, a word of its name, or address begins with what you typed. When the best match only contains your text somewhere in the middle, nothing is selected, a screen reader can tell you how many suggestions there are, and Tab keeps what you typed. A complete address you have typed out in full is kept as typed too, unless it is exactly one in the list. To choose a different one, press **Down** to move into the list, arrow to it, and press **Enter** or **Tab**; QuickMail says what went in once you are back in the field. Press **Escape** to dismiss the list without accepting.

#### Choosing what is suggested

Four settings in **Settings → General → Composing** decide what is suggested:

- **Suggest addresses as I type** — on by default. Turn it off and no suggestions appear at all; **Tab** and **Enter** keep exactly what you type. The next two settings apply only while this one is on.
  - **Suggest from my address book** — on by default. Your contacts and groups, including contacts synced from your Microsoft, Google, or iCloud accounts.
  - **Suggest people I've sent to** — on by default. The people QuickMail has remembered sending to; there are none until you turn on the next setting.
- **Remember people I send to** — off by default. See below.

These apply to the **Invite** field of an appointment too, and take effect in windows already open as soon as you save them.

#### Remembering people you send to

QuickMail can also suggest people you have sent mail to who are not in your address book. Turn on **Remember people I send to** in **Settings → General → Composing**. It is off by default. While it is on, everyone in To, Cc, and Bcc of each message you send, or queue in the Outbox, is remembered; on screen their suggestion says "sent to before". They are kept on this computer only, separately from your address book, so the address book does not fill up with everyone you have ever written to. They are suggested while **Suggest people I've sent to** is on. Someone who is also in your address book is suggested once, as the contact. Your own addresses, those of your accounts and shared mailboxes, are never remembered, so a copy to yourself does not put you in the list. QuickMail remembers up to 1,000 people and drops the ones you have not written to for longest. They are not included when you export your settings.

Turning the setting off stops remembering anyone new; to stop suggesting the people already remembered, turn off **Suggest people I've sent to**. **Forget People I've Sent To** beside it clears everyone remembered, after asking; your address book is not changed. To see who is remembered, forget one person, or save someone as a contact, use the address book's [People I've Sent To](#people-ive-sent-to) tab.

### Address Fields

Each address you finish becomes its own item, showing the person's name, or the address when there is no name. Finish an address with **Enter**, **Tab**, a comma, or a semicolon, or choose one from the suggestions. While suggestions are showing, **Tab** enters the first suggestion when you are typing towards it (see [Address Autocomplete](#address-autocomplete)); **Enter** always keeps exactly what you typed.

| Key | Action |
|-----|--------|
| `Left` at the start of the box | Move to the last address |
| `Left` / `Right` | Move between addresses; `Right` on the last one returns to the box |
| `Delete` or `Backspace` | Remove the address you are on, or all selected addresses |
| `Backspace` in an empty box | Remove the last address |
| `Ctrl+A` on an address | Select every address in the field |
| `Ctrl+C` | Copy the address you are on, or all selected ones |
| `Shift+F10` on an address | **Copy Address**, **Add to Address Book**, **Remove** |

Each address is read as the full name and address. After **Ctrl+K** (Check Addresses), one that could not be resolved is shown in red, and its name starts with "Unrecognized:", so it is not told by color alone.

### Pasting Addresses

You can paste several addresses into To, Cc, or Bcc at once, separated by commas, semicolons, or one per line, as Outlook and most mail programs copy them. Each becomes its own address, including names written last name first, such as `Smith, John <john@example.com>`. Copying addresses from one of these fields (select an address and press `Ctrl+C`, or `Ctrl+A` on an address to copy them all) pastes back the same way into another field or another message.

### Editing Modes

Every compose window offers three modes, switchable at any time with `Ctrl+Shift+1/2/3` or the **View** menu:

| Mode | Shortcut | Description |
|------|----------|-------------|
| Plain Text | `Ctrl+Shift+1` | Unformatted text |
| Markdown | `Ctrl+Shift+2` | Write Markdown; sent as formatted HTML |
| HTML | `Ctrl+Shift+3` | Rich text editor with real formatting |

You can also switch with the **Compose mode** list in the window's status row. Your text converts as you switch: Markdown becomes real formatting in HTML mode, and formatting becomes Markdown when you leave it. Switching from a rich mode to Plain Text asks for confirmation because formatting would be lost. The mode new messages start in is **Default compose mode** in **Settings → General → Composing**. Replies follow the format of the message you are replying to, whatever that setting says. A reply to a message that has formatting (HTML) opens in HTML mode, so the original is quoted as a real quote rather than as lines beginning with `>`; forwards of those messages do too. A reply to a plain-text message opens in Plain Text, or in Markdown if that is your default. Turn off **Reply in the original message's format**, in the same place, to have replies use the default mode.

**What Markdown understands:** headings (`#` to `######`), bold, italic, underline (`++underlined++`), strikethrough (`~~`), inline code and fenced code blocks (with a language name after the opening fence), bullet, numbered and nested lists, links, bare web addresses, pictures (`![description](address)`), quotes (`>`), horizontal rules (`---`), and tables written with pipes (`| A | B |`). HTML typed into a Markdown message is never run; it stays as visible text. A task list (`- [x] done`) is sent as the text you typed, since mail programs strip checkboxes and they are not accessible in email.

**Switching between Markdown and HTML keeps your message:** heading levels, table header rows and column alignment, picture descriptions and sizes, code-block languages, quotes, and link addresses all come back unchanged. If you switch and switch straight back without changing anything, you get exactly the message you left. When HTML becomes Markdown, a few things are written in a form Markdown can hold:

- An empty line is one more blank line. One blank line separates two paragraphs, as always in Markdown; each blank line beyond that is an empty line in the message. The same goes for blank lines at the start and end, and for lines that are just `>` inside a quote.
- Underlining is `++text++`.
- A line break made with Shift+Enter is a new line. A line break at the very end of a paragraph or heading is a space and a backslash (` \`) at the end of its last line, and an empty line inside a paragraph is a line holding only a backslash. A heading with a line break is written as one heading line per line, each but the last ending in a space and a backslash.
- A line break in a table cell is `<br>`. A table with no header row gets an empty one.
- A picture's size goes at the end of its title: `![Chart](cid:… "320x200")`.
- Text that would otherwise be read as Markdown gets a backslash in front, such as `1\. not a list` or `\*not italic*`. Only what Markdown would misread is escaped.
- Two lists of the same kind in a row are written with different markers (`-` then `*`, or `1.` then `1)`), so they stay two lists.

A web address typed as plain text in HTML mode (one starting with `https://` or `www.`) becomes a link after a trip through Markdown, as it would in the message a recipient reads. Markdown can't place formatting between punctuation and a letter, so in text such as **Note:**text the colon loses its bold; the rest keeps it.

**What recipients get:** a Markdown or HTML message goes out as a complete HTML document that declares its language, uses your subject as its title, keeps picture descriptions, and marks table header cells so a recipient's screen reader announces column headers. A plain text part goes alongside it.

### Formatting (Markdown and HTML Modes)

| Command | Shortcut |
|---------|----------|
| Bold | `Ctrl+B` |
| Italic | `Ctrl+I` |
| Underline | `Ctrl+U` |
| Strikethrough | `Ctrl+Shift+X` |
| Normal text | `Ctrl+Alt+0` |
| Heading 1 to 6 | `Ctrl+Alt+1` to `Ctrl+Alt+6` |
| Quote | `Ctrl+Shift+9` |
| Bullet list | `Ctrl+Shift+L` |
| Numbered list | `Ctrl+Shift+N` |
| Insert link | `Ctrl+K` in the message body, or `Ctrl+L` |
| Insert image | `Ctrl+Shift+I` |
| Image properties | `Alt+Enter` on a picture |
| Clear formatting | `Ctrl+Space` |
| Announce formatting at cursor | `Ctrl+T` |
| Show formatting in browsable list | `Ctrl+Shift+T` |

**Nested lists:** In a list, press **Tab** to indent an item (creating a sub-list); press **Shift+Tab** to dedent.

In Markdown mode these commands type the Markdown for you: `**` for bold, `*` for italic, `++` for underline, `~~` for strikethrough, `- ` or `1. ` for lists, and `[text](address)` for a link. With text selected, a command wraps or unwraps it; with nothing selected, it puts in an empty pair and leaves the cursor between them. Each command says what it did, for example "Bold on" or "Bullet list off".

Every compose action is also on the menu bar, which you reach with **Alt** or **F10**: **File** (Send, Save Draft, Insert Template, Save as Template, Add Attachments, Close), **Edit**, **View** (the three modes, with the current one checked, and Preview), **Format**, **Insert** (Link, Image, Image Properties), and **Tools** (Check Spelling, Next and Previous Misspelling, Toggle Spelling Announcements, Address Book, Check Addresses, Command Palette). Format items are unavailable in Plain Text mode.

The window title starts with the subject and the mode, for example "Lunch Friday - HTML - QuickMail", so the taskbar and **Alt+Tab** tell your messages apart. Before you type a subject it says what kind of message it is, such as "Reply".

### Headings, Quotes and Normal Text

Every line of a message has a paragraph style: **Normal text**, **Heading 1** to **Heading 6**, or **Quote**. A recipient's screen reader can move by the headings and quotes you create.

- **Headings.** Press `Ctrl+Alt+1` to `Ctrl+Alt+6` to make the line you are on a heading of that level (in HTML mode, every line you have selected). Pressing the same key again makes them normal text again. When you press Enter at the end of a heading, the new line is normal text; pressing Enter in the middle of a heading splits it into two headings.
- **Normal text.** Press `Ctrl+Alt+0` to turn headings or quoted lines back into ordinary paragraphs.
- **Quote.** Press `Ctrl+Shift+9` (the same key Gmail uses) to quote the lines you are on or have selected. Press it again on quoted lines to take them out of the quote. Pressing Enter inside a quote continues the quote; pressing Enter on an empty quoted line ends it. Quotes can be inside other quotes, the way an earlier message is quoted in a reply chain; `Ctrl+Shift+9` on a quote inside another quote takes away one level.
- In HTML mode, the **Paragraph style** box on the formatting toolbar shows the style at the cursor. Press Up or Down to a style and press Enter to apply it, or open the list with Alt+Down and choose one there; either way you are returned to your text. Left and Right, with or without Ctrl or Shift, move to the toolbar item before or after the box, as they do from the buttons. Only plain Up and Down choose a style: with Ctrl or Shift held they do nothing on the box. Choosing a style with Up or Down changes nothing on its own, and leaving the box or pressing Escape in the open list puts it back. The same styles are in **Format → Paragraph Style**, where the current one is checked.
- In Markdown mode, these commands write the Markdown for you: `#` to `######` for headings and `>` for quotes.

When you reply in HTML mode, the message you are replying to is quoted as a real quote with its own formatting — headings, lists, links and any earlier quotes — instead of lines that begin with `>`. The plain text part of the message still marks quoted lines with `>`.

### Pictures in a Message

A picture can go in the body of a message in Markdown or HTML mode (`Ctrl+Shift+I`, paste, or drop), and every picture has to have a description or be marked decorative before it goes in. See [Pictures](#pictures) for everything about putting pictures in, sending them, and how they are kept safe.

### Checking Formatting (Markdown and HTML Modes)

- **`Ctrl+T`** — announces a one-line summary: "Heading 2. Bold on, Italic off, Underline off." Inside a quote it says so ("Quote", or "Quote, level 2" inside a quote within a quote). In a link it adds the link's address, and in inline code it adds "Code on".
- **`Ctrl+Shift+T`** — opens a small window listing the same details one per row. Arrow through them; press Escape or Enter to close.

### Preview (Markdown and HTML Modes)

Press **F8** to open a rendered preview in a separate window. The preview is fully focusable, so you can browse the formatted output exactly as a recipient would. Web links open in your default browser. An email link opens a new message in QuickMail with the link's addresses and, if it gives one, its subject, as it does in the reading pane. The new message is sent from the account you're writing from. Anything else the link fills in, such as Cc, Bcc or message text, is left out. If an email link has no address QuickMail can use, a message box says the link could not be opened. Press **Escape** or **Ctrl+W** to close the preview. **Shift+Tab** from the first link also closes it.

The preview shows the message as it was when you opened it. To see later changes, close it and press **F8** again.

### Check Spelling (Full Dialog)

Press **F7** (or choose **Tools → Check Spelling**) to review the whole message in the classic spelling dialog. The check covers the message body first, then the subject line, passing over a "Re:" or "Fwd:" at its start, and finishes with a confirmation that reports how many words were changed.

For each word that is not in the dictionary, the Spelling window shows the word in the line where it appears, a list of suggestions, and a "Change to" box pre-filled with the top suggestion. A screen reader announces "Not in dictionary:" followed by the word, and focus lands on the suggestions list with the first suggestion selected so it is spoken automatically. Arrow through the list to hear other choices — the highlighted suggestion fills the Change to box — or type your own correction.

| Key | Action |
|-----|--------|
| `Alt+C` or `Enter` | Change — replace the word with the Change to text |
| `Alt+L` | Change All — also fix every later occurrence this session |
| `Alt+I` | Ignore this occurrence |
| `Alt+G` | Ignore All — skip this word for the rest of the check |
| `Alt+A` | Add to Dictionary — never flag this word again |
| `Alt+R` | Read the line containing the word |
| `Alt+T` / `Alt+S` / `Alt+N` | Move to the Change to box / Suggestions list / context |
| `F6` / `Shift+F6` | Cycle between the context, suggestions, and buttons |
| `Escape` | Close the dialog and return to the message |

Words you add to the dictionary are stored in `custom.lex` in your QuickMail profile folder and apply everywhere spell checking runs, permanently. To remove a word, edit that file in a text editor while QuickMail is closed (one word per line). Ignore All lasts only for the current check.

The message stays visible and editable behind the Spelling window, with the current word selected, so you can always see the correction in place.

### Inline Spell Check

| Shortcut | Action |
|----------|--------|
| `Ctrl+F7` | Jump to next misspelling |
| `Ctrl+Shift+F7` | Jump to previous misspelling |
| `Alt+1` / `Alt+2` / `Alt+3` | Accept first / second / third spelling suggestion |

> **Changed keys:** inline navigation was previously `F7` / `Shift+F7`. `F7` now opens the Check Spelling dialog, matching the binding word processors have used for decades. If you had customized these shortcuts, your bindings are unchanged; to restore the old behavior, reassign them in the keyboard customizations dialog.

Inline navigation wraps around the message so it always finds misspellings wherever the cursor starts.

When a screen reader is active, QuickMail announces each misspelling along with up to three suggestions. By default, each suggestion is numbered — for example: "Misspelling: teh. 1: the, 2: then, 3: them." Press `Alt+1`, `Alt+2`, or `Alt+3` to replace the misspelled word with that numbered suggestion without leaving the compose area, and `Ctrl+Z` to undo the replacement. If you have typed since you heard the misspelling and the word has moved, QuickMail announces the misspelling at the cursor instead of replacing anything; press the key again to replace that one.

**Alt+F7** repeats the misspelling and its suggestions. **Shift+F10** on a misspelled word opens a menu with more suggestions and **Ignore All**. To silence spelling announcements for a while without leaving the message, choose **Tools → Toggle Spelling Announcements** (also in the compose command palette); it switches **Announce spelling errors while navigating** and says which way it went. **Ctrl+F7** and **Ctrl+Shift+F7** always announce, whatever this is set to.

Control announcement behavior in **File → Settings → General → Screen Reader Announcements**:

- **Announce spelling suggestions** — turn off to hear only the misspelled word without suggestions.
- **Spelling Suggestions Verbosity** — choose **Numbers with suggestions** (default) to hear "1: the, 2: then" so `Alt+1/2/3` maps directly to what is spoken, or **Just suggestions** to hear "the, then, them" without numbers.

#### Turning off spell checking as you type

QuickMail checks spelling in the background as you write, using the spell checker built into Windows. After you paste a long text with many words the dictionary doesn't know (names, model numbers, web addresses), that check can hold the compose window for 10 to 15 seconds. Meanwhile the window responds slowly, and a screen reader may read a line twice, skip lines, or say nothing as you arrow through the text. This comes from WPF, the Windows technology QuickMail is built on, and is reported to Microsoft as [dotnet/wpf#6106](https://github.com/dotnet/wpf/issues/6106).

If it gets in your way, turn off **File → Settings → General → Composing → Check spelling as I type**. Messages you open afterwards are not spell-checked while you write: no underlines, and no misspelling announcements as you move the cursor. When you want a check, press **F7** for the Check Spelling dialog, or **Ctrl+F7** / **Ctrl+Shift+F7** for the next or previous misspelling. The first of these you use in a message starts spell checking for that message, so expect a short wait the first time in a long message. After that, `Alt+1`, `Alt+2` and `Alt+3` work as usual. If you press **Alt+F7** to repeat the spelling announcement before any of those, QuickMail tells you spell checking is off for this message.

You can also leave the setting on and simply wait 15 seconds or so after a long paste before reviewing what you pasted.

### Attachments

Attach files with `Ctrl+Shift+A` in the compose window, by pasting files from the clipboard (`Ctrl+V`), or by dragging and dropping them onto the window. A screen reader announces how many files were attached. A message you copied in the message list (`Ctrl+C`) pastes in as an attached email, and an attachment you copied from another message pastes in as a file.

Press **Alt+A** to move focus to the list of files already attached — the same key that reaches the attachment list of a message you are reading. Arrow through the list and press **Delete** to remove the selected file. If the message has nothing attached yet, QuickMail announces "No attachments."

### Message Templates

Save a message you write often — a standard reply, a form response — as a reusable template.

- **Save as Template** (command palette) saves the current subject and body as a new template, titled from the subject line (or "Untitled" if the subject is empty).
- **Insert Template…** (command palette) opens a search-and-select picker: type to filter by title, arrow to a template, and press **Insert** or Enter to add its subject (if the Subject field is empty) and body into the message you are composing. The body goes in where your cursor is, on lines of its own, and `Ctrl+Z` takes it out again.

Templates can include `{sender}`, `{date}`, and `{time}` placeholders, which are replaced with your display name and today's date and time when the template is inserted. Templates are plain text; in HTML mode, only the text is inserted.

### Checking Addresses

Press `Ctrl+K` in the To, Cc, or Bcc field (anywhere outside the message body, where `Ctrl+K` inserts a link, as in Outlook) to check every address in those fields. QuickMail looks up any bare name against your address book — if exactly one contact matches, it fills in that contact's address automatically. Addresses that are not valid and cannot be resolved are flagged as invalid. A screen reader announces how many addresses were resolved and how many are invalid.

### Sending

To ask before each send, turn on **Confirm before sending a message** in **Settings → General → Composing**. It is off by default. Saving this setting also applies it to messages already open for editing. Send, **Alt+S**, **Ctrl+Enter**, and the command palette all ask the same question. Choose **Yes** to send, or **No** (the default), **Cancel**, or **Escape** to keep editing. The confirmation also applies before a message is queued in the Outbox while offline; it is not repeated when the queued message goes out. Repeated send commands while confirmation or sending is underway do not send the message twice. If a draft save is still running, QuickMail tells you to try sending again in a moment.

| Shortcut | Action |
|----------|--------|
| `Alt+S` or `Ctrl+Enter` | Send |

### Drafts

**Ctrl+S** saves the message to your account's Drafts folder, replacing any earlier save. To pick it up again, go to **Drafts**, select it, and press **Enter**: it opens in the compose window, attachments included, and on IMAP and POP3 accounts in the mode you wrote it in. When you send it, it leaves the Drafts folder.

Closing a message that has unsaved changes asks whether to save it as a draft: **Yes** saves and closes, **No** closes without saving, and **Cancel** goes back to the message. A message you have never saved yourself asks this even when auto-save has just saved it. A draft you saved with **Ctrl+S** or **Save Draft**, or opened from **Drafts** or the **Outbox**, closes without asking when nothing has changed since the last save or auto-save.

**No** also removes the copy auto-save made, so nothing is left in Drafts. A draft you saved yourself, or opened from Drafts, stays as it was when you last saved it.

**File, Exit** with messages still open asks about each one in turn. **Yes** saves it and the exit goes on, **No** discards it, and **Cancel** stops the exit and leaves you in that message. If **Yes** cannot save the message, the exit stops, a message box says the message could not be saved and why, and the message stays open. If removing discarded drafts takes more than a second, screen readers hear "Removing discarded drafts" while QuickMail waits. Closing the main window with messages open, when QuickMail is not set to close to the notification area, works the same way.

### Auto-Save Drafts

QuickMail saves your compose as a draft automatically every 2 minutes (on by default). A quiet status line in the compose window shows "Auto-saved 3:42 PM" after each save — no announcement interrupts your writing. When the server cannot be reached, or a save has not finished after about 35 seconds, the status line reads "Kept on this computer 3:42 PM" instead and that is announced once; see [Working Offline: Drafts and the Outbox](#working-offline-drafts-and-the-outbox). If a save fails entirely, it is announced once. You can check the last auto-save time from the command palette: **Ctrl+Shift+P → Announce Last Auto-Save**.

Control auto-save in **Settings → General → Composing**: turn it off, change the interval (30 seconds to 10 minutes), and set the default compose mode for new messages.

### Working Offline: Drafts and the Outbox

A dropped connection no longer traps your message in the compose window. QuickMail always tries your account first and falls back to this computer only when the server does not answer:

- **Save Draft** (`Ctrl+S`) and auto-save keep the draft on this computer when the server cannot be reached. You hear "Draft saved on this computer. It will upload when you're online." The draft goes to your account's Drafts folder the next time QuickMail connects.
- **Send** (`Alt+S`) queues the message when the server cannot be reached. You hear "Message queued. It will be sent when you're online.", the window closes, and the message leaves the moment a connection returns. A server that answers and refuses the message — a bad address, a rejected login — still fails in the window, where you can fix it.
- **Closing** a window with unsaved changes and choosing Save keeps the draft on this computer if the server is unreachable, and the window closes. It stays open only when the draft could be saved nowhere at all.

Everything waiting lives in the **Outbox**, the last entry in the All Mail group of the folder tree. The folder's count is spoken as "waiting" rather than "unread". Each row shows the account it will leave from, and its subject starts with its state: "Waiting to send", "Waiting to upload draft", "Sending…", or "Failed" followed by the reason.

| In the Outbox | What happens |
|---------------|--------------|
| `Enter` on a row | Reopens it in the compose window, exactly as it was written — recipients, Bcc, attachments, and compose mode included. Saving or sending from there replaces the queued copy. |
| `Delete` on a row | Asks first, then removes it from the queue. There is no Trash to recover from: the message has never been anywhere but this computer. |
| **Send Outbox Now** (Message menu, or `Ctrl+Shift+P` → Send Outbox Now) | Tries every queued item right away, including any marked Failed. |
| `F9` (**Send and Receive**) | Does the same as Send Outbox Now when anything is waiting, then checks every Inbox for new mail. See [Send and Receive](#send-and-receive). |

The Outbox drains on its own when QuickMail connects at startup, when the connection returns, when a shared mailbox connects again, and on each background sync. A message from a shared mailbox whose account is signed out is not marked Failed: once the Outbox has tried it, its row says "Waiting for its account to be signed in", and it goes out once that account is signed in again. A drain is announced once as a whole, for example "Outbox: 2 messages sent, 1 draft uploaded." A message the server refused stays in the Outbox marked "Failed" with the reason, until you reopen and fix it, or remove it. The Outbox is not available in `--online` mode, which runs without the local store.

### Forwarding with Attachments

When forwarding a message that has attachments, QuickMail opens an **Include Attachments** dialog before downloading. All attachments are checked by default. Arrow between files and press Space to toggle individual ones. Press Tab to reach Forward (include checked files) or Cancel.

---

## Pictures

Pictures reach a message in two ways, and QuickMail treats them differently because they carry very different risks.

- **Pictures sent inside the message.** The sender attached the picture to the message itself and placed it in the body — a photo in a family email, a logo in a signature, or a picture you put in with QuickMail. Showing it contacts no one but your own mail server, which is where the message already came from.
- **Pictures on the web.** The message only links to a picture on the sender's server, and the picture is fetched when the message is shown. Newsletters and marketing mail work this way, and fetching the picture tells the sender that you opened the message, when, and roughly where — that is what a "tracking pixel" is for.

### What QuickMail shows, and where

| | Reading pane, message tabs and message windows |
|---|---|
| Pictures sent inside the message | **Shown** (unless you turn them off — see Settings below) |
| Pictures on the web | **Not loaded** until you ask (see below). Their description is shown in their place, and a note at the top of the message says pictures were left out. |
| Any picture, when reading as plain text | Not shown; the plain text is shown instead. |

A picture is read by its description (alternative text). A picture that is also a link reads by that description, so a row of social icons reads "Facebook", "LinkedIn" rather than as web addresses. A picture the sender marked as decorative, or gave no description, is passed over, as it always has been.

Pictures sent inside a message appear as the message opens; the text is shown at once and each picture fills in as it arrives, so reading is never interrupted. Showing them from the local copy of a message can mean reading that message again from your mail server. QuickMail does not download a large message again just for its pictures (more than 5 MB of attachments, or 10 MB in all), skips any single picture over 10 MB, and shows at most 40 pictures in one message; descriptions stand in for the rest.

Only ordinary picture formats are shown: PNG, JPEG, GIF, WebP and BMP. SVG pictures are never shown, because an SVG file can carry script.

### Loading pictures from the web

When a message has pictures on the web, the first line of the message reads "Pictures from the web are not shown." followed by a **Load pictures** link. To see them:

- Activate the **Load pictures** link, or
- Press **Load Pictures** (`Ctrl+Shift+U`), or choose **View → Load Pictures**, or run it from the Command Palette.

This works in the reading pane, message tabs and message windows. The message is shown again with its pictures, and focus stays in the message. QuickMail says "Loading pictures", or why there is nothing to load: no message is open, you are reading as plain text, the message has no pictures from the web, or they are already shown.

Loading lasts while that message is open. The next message you open, or this one opened again later, starts with its web pictures left out again. To load them in every message, use the setting below.

Even when you load pictures, a picture the message says is 2 pixels wide or high or smaller is never fetched. That is the usual size of a tracking pixel, and there is nothing to see. A tracker can still be disguised as an ordinary picture, so this is a courtesy, not a guarantee: once you load a message's pictures, assume the sender can tell you opened it.

Loading a picture from the web tells its server that the message was opened, when, and your computer's internet (IP) address. That is unavoidable, and the reason they are not loaded unless you ask. QuickMail keeps what it tells the server to that:

- QuickMail fetches each picture itself. The reading pane never contacts the web: it gets the picture from QuickMail, in the same way as a picture sent inside a message.
- No cookies are sent or kept, and the server is not told which message or page the picture is in. Nothing lets the server connect one message you opened to another beyond your IP address.
- Only public internet addresses are contacted. A picture pointing at your own computer or your local network, such as a router's settings page, is never requested, even if the server redirects to it. As a result, a picture on a company intranet does not load. If Windows is set to use a proxy server, pictures go through it, and the proxy decides what it will reach.
- A picture at an encrypted (https) address is never followed to an unencrypted (http) one.
- A picture server that is slow to answer is given up on after 30 seconds, and never holds up other pictures.
- Whatever the server says a file is, QuickMail looks at the file itself and keeps it only if it really is a PNG, JPEG, GIF, WebP or BMP picture. A single picture over 10 MB is not shown, and at most 100 different pictures are loaded for one message.
- Pictures you load are kept in memory while QuickMail runs, so going back to a message does not fetch them again. QuickMail never saves them to disk on its own; they are only written to a file if you save the message as a web page or PDF (see below).

### Saving and printing messages with pictures

**Save** and **Print** show the pictures the reading pane shows:

| Format | Pictures included in the message | Pictures from the web |
|---|---|---|
| Email message (.eml) | Kept, as sent | Kept as links; nothing is fetched |
| Text | Descriptions only | Descriptions only |
| Web page, PDF, and Print | Written into the file, unless **Show pictures included in messages** is off | Written into the file only if QuickMail already loaded them this session |

Saving and printing never fetch a picture from the web. To include web pictures, choose **Load Pictures** first, then save or print. A saved web page holds its pictures inside the file, so it opens anywhere without contacting anything.

### Settings

- **Show pictures included in messages** (**Settings → General**, on by default). Uncheck it to show only descriptions, as QuickMail did before. It applies to the reading pane, message tabs and message windows, and an open message is shown again at once when you change it.
- **Load pictures from the web automatically** (**Settings → General**, off by default). Check it to load pictures from the web in every message, as if you had chosen Load Pictures each time, with the same protections. The note at the top of the message no longer appears. Leave it off if you would rather senders not learn when you open their mail.
- **Read messages as plain text** also hides every picture, since it shows the message's plain text.

### Putting pictures in a message you write

A picture can go in the body of a message in Markdown or HTML mode, and every picture has to have a description (alternative text) or be marked decorative before it goes in. The people you write to then always get one or the other: a screen reader reads the description, and skips a decorative picture.

- **Insert Image** (`Ctrl+Shift+I`, or **Insert → Image**) lets you choose one or more picture files. For each one, the **Image Description** window opens with the file name and size shown for reference. Type a description in **Alternative text**, or check **Decorative image (no description)**. **OK** is not available until you have done one or the other. The file name is never used as the description.
- A picture wider than 1600 pixels, such as a phone photo, can be shrunk as it goes in. **Shrink to 1600 pixels wide** is checked for you; uncheck it to send the picture at full size. A shrunk photo is turned the right way up.
- **Paste** a picture (a screenshot, or a copied image) into the body, or **drop** picture files on the body, and the same window opens. Other files you paste or drop are attached as before.
- **Image Properties** (`Alt+Enter`, or **Insert → Image Properties**) with the cursor on a picture opens the same window to change its description, mark it decorative, or remove the picture. With no picture at the cursor, QuickMail says so.
- In HTML mode a picture is part of the text: arrow onto it to hear its description, and `Shift+Arrow` selects it like a character. `Ctrl+T` includes the picture at the cursor. Pictures cannot be copied or cut yet; QuickMail says so rather than losing the picture. To move one, remove it and insert it again.
- In Markdown mode a picture is written as `![description](cid:…)`, and you can edit the description in the brackets directly. A picture that arrived with no description is written `![](cid:… "no description")` so that it is not mistaken for a decorative one.
- Plain Text mode cannot hold a picture. Insert Image offers to attach the picture as a file instead, and switching a message with pictures to Plain Text tells you how many pictures will be removed.
- Very large files (over 50 MB) and pictures that claim an enormous size are refused with a message rather than opened.
- The information a camera or phone stores inside a photo — including where it was taken — is removed as the picture goes in. The picture itself is unchanged.

**Sending.** Pictures travel inside the message, so the people you write to see them without their mail program fetching anything. A picture you deleted from the body is not sent. A described picture is sent with its description, a decorative one with an empty description, and one nobody described with none. In HTML mode, the plain text version of the message shows a described picture as "[Image: description]" and leaves decorative pictures out; in Markdown mode the plain text version is your Markdown, as it always has been.

**Size.** QuickMail warns you once if the message grows past 10 MB, which some mail servers refuse, and pictures count toward the 25 MB limit along with attachments.

**Drafts, the Outbox, replies and forwards.** Pictures stay with the message when you save it as a draft, when it waits in the Outbox, and when you reopen it. Forwarding a message with pictures, or replying to one in HTML mode, brings its pictures along: they appear as grey placeholders first and fill in as they are read from the original message. **F8** preview shows the pictures.

### How pictures are kept safe

- A picture on the web is never fetched unless you choose Load Pictures or turn on the setting that loads them. Even then the reading pane itself never contacts the web; QuickMail fetches the picture as described under "Loading pictures from the web". The compose window never fetches one.
- The **Load pictures** link at the top of a message is QuickMail's own and works only in the copy of QuickMail that wrote it. A link a sender writes to look like it does nothing.
- A picture sent inside a message is handed to the reading pane by QuickMail itself, from an address that never leaves your computer; the reading pane is allowed to load pictures from that address and nowhere else. The picture's own markup from the sender is discarded — QuickMail writes the picture into the page itself, keeping only its description and size.
- Each message's pictures are served only while that message is shown, so one message can never show another's pictures.
- Pictures that come with a reply or forward are brought across only if the original message actually shows them, and only in ordinary picture formats. A picture the sender merely named in the text is never fetched or sent on.
- Pictures you put in a message, and ones kept for a draft or the Outbox, are stored in your QuickMail profile with the message and removed with it. Pictures shown while reading are kept in memory only, and only while QuickMail is running.
- Replying keeps any picture the original linked to on the web as a link, as other mail programs do. QuickMail never fetches it, but the people you reply to may, depending on their mail program.

---

## Address Book

Press **Ctrl+Shift+B** to open the address book.

The address book lists the people you have added, plus — if you turn on contact sync — the contacts stored in your Microsoft and Google accounts. You can search by name or address, edit contact details, and organize contacts into groups. An **Account** column shows where each contact came from: **Local address book** for the ones you added yourself, or the account name for synced ones.

### Adding and Editing Contacts

Type a **Name** and **Email** and press **Add**. To change a contact you added, select it and press **F2** (or **Edit**), change it, and choose **Save**. **Delete** removes the selected contacts; **Ctrl+A** selects them all.

### Adding Contacts to a Message

Press **Ctrl+Shift+B** in a compose window to open the address book with **To**, **Cc**, and **Bcc** buttons (**Alt+T**, **Alt+C**, **Alt+B**). Select a contact and press the one you want. The window stays open so you can add several people. On the **Groups** tab the same buttons add every member of the selected group, most recently used first, and you hear how many were added. Opened from the main window, these buttons start a new message for you.

### Filtering by Account

When several accounts sync contacts into QuickMail, the list can get long. The **Filter** button, just to the right of the search box, narrows the list to one account at a time.

1. Press **Tab** once from the search box, or press **Alt+F** from anywhere on the Contacts tab, to reach the button. Its label reports what is showing now — for example, "Filter: All accounts."
2. Press **Enter** or **Alt+F** to drop the menu. It opens on the filter currently in effect, which is marked as checked.
3. Press **Up Arrow** and **Down Arrow** to move through the choices: **All accounts**, **Local address book**, then one entry per account.
4. Press **Enter** to apply the choice. The list narrows and the result is announced — for example, "Work, 214 contacts." Press **Escape** instead to close the menu and leave the filter alone.

The filter and the search box work together: with a filter applied, searching looks only inside that account. The filter stays in effect while the address book is open, including across a contact sync, and resets to **All accounts** the next time you open the window.

**Filter Addresses by Account** is also in the address book's Command Palette (**Ctrl+Shift+P**).

### Jumping to a Contact by Typing

With focus on the contact list, type the first letter of a contact's name to jump straight to it. Type more letters quickly to match a longer beginning ("br" goes to Brenda rather than Bob), or press the same letter again to move to the next contact starting with that letter. Contacts stored without a name are matched on their address instead. The same typing shortcut works in the **Groups** list and the **Group members** list.

### Finding Mail From or To a Contact

From the contact list, you can pull up everything a person sent you, or everything you addressed to them.

1. Select the contact and press **Shift+F10** (or the Applications key) to open the context menu.
2. Choose **Find mail from this contact** or **Find mail to this contact**.
3. The address book closes and the message list fills with the matches, newest first. Focus moves to the message list and the count is announced — for example, "12 messages from Bob Baker." The window title shows **Mail from Bob Baker** so you can tell the results apart from a folder.

Both actions are also in the address book's Command Palette (**Ctrl+Shift+P**) as **Find Mail From Contact** and **Find Mail To Contact**. Commands that live inside the address book are not listed in File → Settings → Keyboard Shortcuts, which covers the main window's commands; reach them from the palette.

Press **Escape** anywhere but in the search box, the toolbar or an open message to close the results and go back to the folder you started from; the folder name and its message count are announced. A **Close** button at the top of the results does the same, and **Close Contact Mail Results** is in the Command Palette. Selecting any folder in the folder tree also leaves the results.

The search covers every account and folder QuickMail has cached — not just the folder you were in. Mail older than your sync range is not stored locally, so it is not included. **Find mail to this contact** matches the To line, so a message where the person was only in Cc does not appear.

### Syncing Contacts from Your Accounts

QuickMail can fill the address book from the contacts already stored in your Microsoft, Google, and iCloud accounts, so the people your account knows are available for autocomplete when you address a message.

- **Turn it on per account.** When adding a Microsoft, Google, or iCloud account, check **Sync contacts from this account** in the Add Account dialog. For an account you already have, open **File → Manage Accounts…**, select the account, and check the same box — it takes effect immediately, with no separate Save step. Enabling sync asks your account for read-only access to your contacts (for Google this is part of the normal sign-in; for Microsoft it is granted right after sign-in; **for iCloud it uses the app-specific password you already entered**, so there is no extra prompt).
- **Synced contacts are read-only.** They come from the server into QuickMail only — QuickMail never writes changes back to your account. Synced people appear in the list but cannot be edited or deleted there. Contacts you added yourself stay fully editable, even if someone has the same address. Turning the switch off removes that account's synced contacts from QuickMail.
- **Refreshing.** QuickMail refreshes synced contacts quietly in the background about twice a day. To pull the latest right away, use the **Sync Now** button in the address book, or the **Sync Contacts Now** command in the Command Palette.

Contact sync is one-directional and read-only in this release: no changes are written back. For Microsoft and Google it also pulls the people you've recently emailed; iCloud brings in your saved contacts (its CardDAV service has no separate "recent recipients" list).

### Changing or Deleting a Synced Contact

Because sync only runs one way, **the address book is not the place to change or remove a contact that came from an account.** With a synced contact selected, the **Edit** and **Delete** buttons are unavailable, and the matching Command Palette entries do nothing. Pressing the **Delete** key on a synced contact deletes nothing either: QuickMail says the contact is synced and read-only, the same message appears under the contact details, and focus stays where it was. If you select several contacts and some of them are synced, the **Delete** button and the **Delete** key both delete only the contacts you added yourself. The confirmation says how many synced contacts will be kept, and once the others are deleted, a line under the contact details shows how many synced contacts were not deleted. This is deliberate: a deletion made here could not be sent to your account, so the contact would simply reappear the next time QuickMail refreshed — the change would look like it worked and then quietly undo itself.

To change or remove a synced contact for good, edit it where it actually lives, then bring the change back:

1. Open the account's own contacts — **Google Contacts** (contacts.google.com), **Outlook / Microsoft 365 People**, or **iCloud Contacts** — and make the change there.
2. Return to QuickMail's address book and press the **Sync Now** button (or run **Sync Contacts Now** from the Command Palette).
3. The list is rebuilt from the account, so an edited contact shows its new details and a deleted one is gone.

Without step 2 the address book keeps the old copy until the next background refresh, which happens about twice a day.

**"Other contacts" from Google.** Google keeps two separate lists: the contacts you saved, and **Other contacts** — addresses Google collected automatically from people you have emailed. QuickMail pulls both, which is why the address book can hold far more people than you ever saved. Removing one of these is the same two-step job as above, but do it in the **Other contacts** section of Google Contacts specifically; deleting from your saved contacts does not touch it. Google also re-collects an address if you email that person again.

**If you only want them out of QuickMail**, and not out of the account, clear **Sync contacts from this account** for that account in **File → Manage Accounts…**. That drops every contact synced from it, leaving the ones you added yourself alone. Nothing on the account is changed.

### Groups

Groups let you write to multiple people with a single address. Select a group in the address book and press Enter to expand it and see its members. To compose to a group, type the group name in the To or Cc field and select it from autocomplete.

### Managing Groups

Open the address book and use the **Groups** pane to create, rename, and delete groups, and to add or remove members.

| Action | Key |
|--------|-----|
| Move to the Groups list | `Ctrl+G` |
| New group | `Ctrl+Shift+N` (type the name, **Enter**; **Escape** cancels) |
| Rename the selected group | `F2` |
| Delete the selected group | `Delete` — the contacts in it are kept |
| Add the selected contact to a group | `Shift+F10` on the contact, then **Add to "*group*"** |
| Open the Group Manager | `Ctrl+Shift+M` or **Manage…** — select a group, then **Enter** on a person adds or removes them |

The Group Manager opens with the first group selected. To make a group there, type its name in **New group name** and press **Enter**. To rename the selected group, press **F2** or choose **Rename**, change the name, and press **Enter**; **Escape** cancels. If you type the new name first, **Rename** uses it.

Group names must be unique, regardless of letter case ("Team" and "team" count as the same name). If you try to create or rename a group to a name that already exists, QuickMail tells you the name is already in use and leaves your text in place so you can choose a different one. Groups are never merged.

### People I've Sent To

The **People I've Sent To** tab lists the people QuickMail has remembered sending to who are not in your address book, most recently sent to first, with the date you last wrote to each. People are remembered only while **Remember people I send to** is on (see [Remembering people you send to](#remembering-people-you-send-to)); when it is off, a line above the list says so.

| Action | Key |
|--------|-----|
| Forget the selected person | `Delete` or **Forget** (Alt+F), after asking |
| Save the selected person as a contact | **Save to Contacts** (Alt+S) — they move to the Contacts tab |
| Forget everyone | **Forget All…** (Alt+A), after asking — your address book is not changed |
| Add the selected person to the message | **To**, **Cc**, **Bcc** (Alt+T, Alt+C, Alt+B) |

Forgetting someone stops them being suggested, but if you send to them again they are remembered again. Typing a letter in the list jumps to the next person whose name, or address when there is no name, starts with it. These actions are also in the address book's command palette (**Ctrl+Shift+P**).

---

## Grab Addresses from a Message

When reading a message with many recipients, you can save all of them to your address book — and optionally add them to a group — in one step.

1. Open a message and press **Ctrl+Shift+G**.
2. The **Add to Address Book** window lists every address from the message (From, To, and Cc), all checked by default. Uncheck any you do not want.
3. **To add contacts only:** press **Save** (or Enter).
4. **To add contacts to a group:** check **Add to group**, then:
   - Choose an existing group from the **Group** combo box, or
   - Choose **Create new group** and type a name in the **New group name** field.
   - Press **Save**.
5. Press **Cancel** or **Escape** to close without saving.

If you choose **Create new group** and type a name that already exists, QuickMail will not create a second group with that name. It tells you the group already exists and keeps the window open so you can enter a different name, or pick the existing group from the list instead.

Tab moves through the address list (one Tab stop for the whole list — arrow keys move between individual checkboxes, **Home** and **End** go to the first and last, and typing letters goes to the address that starts with them), then to **Add to group**, then to the group combo, then to the name field, then to Save and Cancel.

---

## Flags

Flags mark messages for follow-up.

The **built-in flag** is the standard one your mail server already understands, so setting or clearing it in QuickMail shows up in every other mail program you use, and a message flagged elsewhere arrives in QuickMail already flagged. **Named flags you create yourself are stored on this computer only** — the name and color mean nothing to the server, so another program will not see them, and neither will QuickMail on a second computer. See [What Syncs and What Doesn't](#what-syncs-and-what-doesnt).

### Basic Flagging

Press **K** to toggle the default flag on the selected message. Press **K** again to clear it. A screen reader announces the result: "Flagged: Urgent." or "Unflagged."

In Conversations, From, or To view, pressing **K** on a group row flags every message in the group.

### Named Flags

Press **Ctrl+Shift+K** to open the flag picker. Arrow to a flag and press Enter to apply it. A **Clear flag** option at the bottom removes the current flag.

### Creating and Managing Flags

Open the **Flag Manager** from the command palette (**Ctrl+Shift+P → Manage Flags**). You can create up to 20 named flags, each with an optional color. Use **Set K Default** to make any flag the one that **K** applies.

In the Flag Manager, **Add Flag** creates one, **Rename** and the **Color** section change the selected flag, **Move Up** and **Move Down** set the order the flag picker lists them in, and **Delete** removes one (the built-in flag cannot be deleted). In the **Color** section, Tab lands on the flag's current color, and the arrow keys move through the twelve colors and apply each one as you reach it. The built-in flag's color is fixed, so the colors are unavailable while it is selected. A message carries one flag at a time: picking another replaces it, and **K** on a message that has any flag clears it.

### Filtering by Flag

**View → Filter → Flagged** offers **All Flagged** and each of your named flags, so you can show just "Urgent". They are in the Command Palette too, as **Show Flagged Only** and **Show Flagged: Urgent** and so on, and you can give any of them a key in **Settings → Keyboard Shortcuts**. With a flag filter on, unflagging a message takes it out of the list right away. On a Microsoft 365 account the built-in flag is Outlook's "Flag for follow-up".

### All Flagged

The **All Flagged** folder in the folder tree, under **All Mail**, aggregates flagged messages across all accounts.

### Flag Accessibility

By default the flag name comes first when you navigate to a flagged message — for example, "Urgent. Unread. Kelly Ford. Budget deadline." This makes it immediately clear a message needs attention.

The flag is one of the pieces a row speaks, so where it falls — and whether it is spoken at all — is yours to set in **View → Message List Fields…**. Turn the **Flag** field off to leave it out, or move it later in the line to hear the sender first. See [Message List Fields](#message-list-fields). (There was previously an **Announce flag status** checkbox in Settings; it has been replaced by the Flag field in that window. If you had it turned off, the Flag field starts out turned off to match.)

---

## Mail Rules

A mail rule watches your Inbox and acts on messages that match what you describe — filing newsletters into a folder, marking a mailing list as read, deleting something you never want to see.

Open the **Rules Manager** from the **Tools** menu (`Ctrl+Shift+L`) or the command palette. A message open in its own window has the same **Tools → Rules…** and key; from there the Rules Manager opens on that message's account, and closing it returns you to the message. It lists the selected account's rules, and beside the list a **Rule detail** pane reads out the selected rule in full: what it applies to, and what it does. Rules are written in a separate editor window. **New** (`Ctrl+N`) opens it for a new rule, and **Edit** — or **Enter** on a rule in the list — opens it for the selected one. It is the same window whatever kind of account you have; it shows what the selected account supports.

**Client-side and server-side.** A rule QuickMail runs itself is a **client-side** rule: it is stored on this computer and it acts on your mail while QuickMail is open. A **work or school** account added with the **Microsoft 365 (Graph)** connection method can also carry **server-side** rules, which your mail provider runs for you whether QuickMail is open or not — see [Microsoft 365: server-side rules](#microsoft-365-server-side-rules). Every other account has client-side rules only, including a work or school account you added over Standard IMAP/SMTP. Each row in the rules list is marked **on client** or **on server**, and the status line says which kinds the selected account can have, so neither is ever a guess.

**One account at a time.** When you have more than one account, the Rules Manager opens on a single account chosen in an **Account** list at the top, rather than listing every account's rules together. Choose the account whose rules you want, and the list below shows just that mailbox's rules. If you have only one account there is no picker. It opens on the account you were in; see [Rules belong to one account](#rules-belong-to-one-account). This is the first thing to notice if you are used to seeing every account's rules in one list: your rules are not gone, they are behind the account picker. The **status line** just below the picker says how many rules the account has, where they run, and which kinds that account can have — so an empty list is never a mystery. As you move through the Account list, each account also says how many rules it has (a status announcement, so it follows your **Announce status** setting). **F6** cycles the panes — account list, rules, details, status line — so it reaches the status line and reads it back at any time.

### What a rule is made of

The editor has the same parts whichever kind of rule you are writing.

- **Rule name** — how you recognize it in the list. A rule must have one.
- **Enabled** — turn a rule off without deleting it.
- **Apply when a message matches** has four conditions:
  - **Sender contains**
  - **From any of these addresses**
  - **Sent to any of these addresses, in To or Cc**
  - **Subject contains**

  How they work:

  - **Turning a condition on.** Each condition has a checkbox in front of it. Check it, then Tab into its box and type what to look for. While a condition is unchecked, its box is read-only and Tab skips it.
  - **How a rule starts.** A rule you start with **New Rule** has nothing checked except **Enabled**, so the rule tests only what you choose. A rule made with **Create Rule from Message** starts with its sender condition checked; see [Creating a Rule from a Message](#creating-a-rule-from-a-message).
  - **Every checked condition must match.** Leaving a condition unchecked means "don't care". Matching ignores upper and lower case.
  - **Turning a condition off keeps its text.** The text stays in the box, read-only, so turning the condition back on is one keystroke rather than retyping it.
  - **Sender contains or From any of these addresses?** Both look at who sent the message. Use **From any of these addresses** for email addresses: list one or more, separated by commas, and mail from any of them matches. Use **Sender contains** for a name, or part of one: `Jane` matches Jane Smith whichever address she writes from. It looks for your text anywhere in the sender's name and address, and also takes text with a comma in it, which the address list would split. Check both and a message has to match both: one person, at one address, and nobody else using that name.
  - **Sent to any of these addresses** looks at who the message was sent to: everyone on its To line and its Cc line, the same as the "Sent to" condition in Outlook. It works like **From any of these addresses**: list one or more addresses, separated by commas, and mail sent to any of them matches. Use it to file mail sent to one of your other addresses, an alias, or a group address. It works for every kind of account. That "any one" is inside the condition; the conditions themselves are still all required.
  - **Addresses are checked against the real address.** In a client-side rule, text that holds an email address, or part of one such as `@example.com`, is compared with the sender's actual address, not the name they display, so nobody can match it by putting that address in their name. Text without an @ still matches the name.
  - **Addresses match whole.** In the sender conditions and in **Sent to any of these addresses**, `@example.com` matches mail from or to example.com, but not example.com.other.net, and `bob@example.com` does not match `jimbob@example.com`. A fragment such as `@example` or `jane@`, or a name, matches any address or name that contains it.
  - **Body conditions in a client-side rule** (**Body contains** and **Subject or body contains**) look at the start of the message that QuickMail keeps as its preview, not the whole message.
- **Then do this** — **Move to folder**, **Mark as read (client-side only)**, **Delete**, **Play a sound (client-side only)**, and **Stop processing more rules**. **Delete** moves the message to the account's Trash, which Microsoft 365 calls Deleted Items. Choosing Move to folder adds a **Choose folder…** button; the button then shows the folder you picked. The picker is the same folder tree used everywhere else you choose a destination, showing the folders of the rule's own account — a rule files mail within one mailbox. It opens on the folder the rule already files into, or on the first folder for a new rule. If the folder you want to file into does not exist yet, activate **New Folder** (or **Alt+N**) in the picker to create one under the selected folder and target it without leaving the rule you are writing. When the button is offered, the account's name is at the top of the tree; select it to create the folder at the top level, beside Inbox and Sent. The button is not offered for a rule QuickMail cannot tie to one account — a rule that has no account of its own, or an account whose folders have not been read yet. The picker then falls back to showing every account, where a folder created under the selected node could land in a different mailbox from the one the rule files in; you can still pick an existing folder there.
- **Advanced conditions & actions** — more conditions (**Subject or body contains**, **Body contains**, **Sent to me**, **Sent only to me**, **Has attachments**, and **Importance is**) and more actions (**Mark as unread**, **Copy to folder**, **Set importance to**, and **Forward to**). The section starts collapsed for a new rule, and opens by itself when you edit a rule that uses anything in it, so editing never hides a field that is in use.

**Save** stores the rule and closes the editor; **Cancel** closes it without saving. A **Move to folder**, **Copy to folder** or **Delete** rule needs at least one condition — with none it would act on every message — so QuickMail will not save it until you add one. **Mark as read**, **Mark as unread** and **Play a sound** rules can have none.

**Play a sound** plays a sound when a rule runs, so you can tell mail from one sender by ear, or hear when something has been filed. Check it, then choose a sound, or choose **Choose Sound File…** to use your own WAV or MP3; focus then moves to **Sound**, which names your file. **Default sound** plays whatever the sound scheme in use has for **A rule matched** in **Settings → Sounds**, so changing that changes every rule set to the default. If the scheme sets it to **None**, those rules make no sound. It plays once each time the rule runs, however many messages it matched. It works even with **Play sounds for mail events** turned off, since adding it to a rule already asks for it. **Mute All Sounds** silences it, and it stays quiet during a presentation or while an app is running full screen. If the rule also moves or deletes the message, the sound only plays if that worked.

A rule's sound is for mail arriving while QuickMail is running. Like the new-mail sound, it stays silent for mail dated while QuickMail was closed, and when more than five matching messages arrive at once, such as when your computer wakes up. **Run on Existing Mail** stays silent too. A message a rule has played a sound for doesn't also play the new-mail sound. Rules run in order, and one that moves or deletes a message takes it away from the rules after it, so put a rule that plays a sound first if another rule files the same mail.

**What a client-side rule can use.** A client-side rule can test **Sender contains**, **From any of these addresses**, **Subject contains**, **Sent to any of these addresses**, **Subject or body contains**, **Body contains**, and **Has attachments**. The two address conditions each take several addresses, and **Sender contains** can be used together with **From any of these addresses**, in which case both have to match. It has a single subject condition, so **Subject contains** and **Subject or body contains** cannot both be used in one rule; **Save** says so if you try. It can **Mark as read** or **Mark as unread**, **Copy to folder**, **Move to folder** or **Delete**, and **Play a sound**, and it can do more than one of them — but not mark a message both read and unread, or both move and delete it. It does them in that order: marking first, then copying, then moving or deleting, since after that the message is no longer in the Inbox. **Mark as unread** changes only this computer's copy of the message, so it cannot be combined with moving or deleting, which would throw that copy away and the mark with it. A client-side rule cannot copy into the Inbox either: it runs on the Inbox, so each copy would be copied again on the next check. Everything else in the editor needs a server-side rule: **Sent to me**, **Sent only to me**, **Importance is**, **Set importance to**, **Forward to**, and **Stop processing more rules**. **Mark as read**, **Mark as unread** and **Play a sound** are the reverse — only a client-side rule can do them, which is why their labels say so. Editing never changes a rule's kind, so a client-side rule stays client-side. Where a rule cannot become a server-side one, the editor turns those options off rather than offering them: on an account that has client-side rules only, and while you edit a rule that already runs in QuickMail, since editing never changes a rule's kind. A line under **Enabled** says which of the two it is and names the options concerned; it is a Tab stop while it is there, so you meet it on the way through the form. Turned-off options are skipped by Tab, so you will not meet them while moving through the form. On a Microsoft 365 account a **new** rule still offers them — choosing one there is what makes the rule server-side. **Save** still refuses the combinations no client-side rule can hold, and names them: **Subject contains** with **Subject or body contains**, and **Move to folder** with **Delete**. While you edit a server-side rule, **Mark as unread** and **Play a sound** are unavailable, because the server has no way to do them, and so is **Mark as read**, unless the rule already has it — see [Microsoft 365: server-side rules](#microsoft-365-server-side-rules).

**The order rules run in.** Every enabled rule for the account is tried, and each one that matches acts. Server-side rules run on the server as mail is delivered, in the order the list shows; **Move Up** and **Move Down** change it, and **Stop processing more rules** tells the server to skip the server-side rules after it. Client-side rules run when QuickMail sees the mail, in the order they were created, and cannot be reordered. A client-side rule that moves or deletes a message takes it out of the running for the client-side rules after it, both on mail as it arrives and when you use **Run on Existing Mail**.

### When rules run

Rules run **on your Inbox, on mail as it arrives** — including mail that arrives while QuickMail is sitting open, not only at a full sync. A rule runs on a message when it arrives, however QuickMail first picks it up: the background check, or opening the Inbox a moment before that check comes round. If the Inbox is open when a matching message lands, the message can appear in the list for a moment before the rule acts on it. Rules only ever run on your Inbox, and this is deliberate: a rule never reaches back into Sent, Archive, Junk, Trash, or a folder you filed something into by hand, so nothing you deliberately put somewhere is moved or deleted behind your back. Mail already in the mailbox before a rule existed is left alone too, and so is older mail QuickMail shows for the first time because you widened the **Sync range**.

To apply your rules to mail that is already there, use **Run on Existing Mail**. It runs the selected account's enabled client-side rules over that account's Inbox — again, the Inbox only — across the mail QuickMail has stored locally. That can be more mail than the message list shows. When it finishes, the status line says how many rules ran, how many stored Inbox messages they ran on, how many messages were moved and deleted in all, and what each rule that acted did, for example "Ran 3 rules on 2,900 stored Inbox messages for the XS4All account. They moved 1,936 messages and deleted 6: techtalk moved 1,886; Newsletters moved 50; Spam deleted 6." A rule name that could be mistaken for part of that sentence, because it has a number, a period, comma, colon or semicolon, or the word moved, deleted or failed in it, is shown in quotation marks, such as “Top 10” moved 5. A rule that moved or deleted nothing is not named. When more than five rules acted, the first five are named and the rest are added up together. A message two rules match is counted once, under the rule that took it first. A rule that matched messages but couldn't move or delete them, for example because its folder has gone, says how many it failed on, and the log says why. (Marking read or unread and copying still happen; they are not counted.) If QuickMail has not read the account's Inbox yet in this session, because it is offline or still connecting, the rules don't run and the status line says so; try again once the account has connected.

### Rules belong to one account

Each rule watches one account: the one chosen in the Rules Manager's **Account** list when you create it. The editor has no account field of its own, so to write a rule for another account, choose that account in the list first. Changing the list while the editor is open doesn't move the rule: when you save, the list goes back to the rule's account and selects it, and the status line starts by saying so, for example "Rule saved to Home." The Rules Manager opens on the account you were in. From a view that spans accounts, such as **All Inboxes**, it opens on your default account — the one marked with **Set Default** in Account Manager. A rule made with [Create Rule from Message](#creating-a-rule-from-a-message) belongs to that message's account. Shared mailboxes are not in the list, because their rules are managed in Outlook; if you open the Rules Manager from one, it shows your default account instead, names that account in its title, and says why on its status line. See [Shared mailboxes](#shared-mailboxes).

If you had rules from an earlier version that applied to **all accounts**, QuickMail converts each one into a separate rule for every account that is not connected through Microsoft 365 directly, the first time it starts, so they keep doing what they did there. An old rule is never copied onto a Microsoft 365 mailbox, so it cannot start acting on one without your say-so; in a profile whose only accounts are Microsoft 365, it is dropped and the reason is written to the log.

### Reading the rules list

The list shows one account at a time, so a row does not repeat the account: it says the rule's name, where it runs, and whether it is enabled. Turn on **Show field labels in the rules list** in **Settings → General → Screen Reader Announcements** to hear those pieces named ("Rule … runs … status …") rather than run together.

In the list, **Enter** edits the selected rule, **Space** turns it on or off, and **Delete** deletes it after asking. The buttons below the list are **New**, **Edit**, **Delete**, **Enable** or **Disable**, **Move Up**, **Move Down**, **Test**, **Run on Existing Mail**, and **Close**; most are on the list's context menu as well, and every one is in the command palette (`Ctrl+Shift+P`). **Escape** closes the window.

**Test** runs the selected client-side rule against the messages that were in the message list when you opened the Rules Manager, and says how many of them it would match, so you can check a rule before letting it loose, for example "This rule would match 1,108 of the 2,526 messages in the message list for the XS4All account." Only messages in the rule's own account are counted, because the rule never acts on any others.

**Test and Run on Existing Mail count different things**, so their numbers usually differ. **Test** checks only the selected rule, against only the messages in the message list. **Run on Existing Mail** runs every enabled client-side rule for the account, against all the Inbox mail QuickMail has stored, which can be more than the list shows. It also counts only what a rule moved or deleted, and once a rule has moved or deleted a message, the rules after it don't count it again.

**Sent to and older mail.** QuickMail started keeping each message's Cc line in version 0.8.76. For mail it had stored before then, **Run on Existing Mail** can see the Cc line only for POP3 mail and messages you had opened; other older mail has it once you open its folder again. Until then a **Sent to** condition matches that older mail on its To line only. New mail is not affected.

### Creating a Rule from a Message

Select a message and choose **Create Rule from Message** (`Ctrl+Shift+T`) from the **Message** menu, the context menu or the command palette. In a message open in its own window it is on that window's **Message** menu, key and command palette, and uses the message the window is showing. QuickMail opens a new rule pre-filled from that message. The sender's email address goes in **From any of these addresses**, **checked**, so the rule matches everything from that address and doesn't also catch someone else using the same name. Their name goes in **Sender contains**, **unchecked**: check it too for a rule that needs both the address and the name, though the name a sender shows can change with the program they write from. If QuickMail doesn't have the sender's address yet, it fills in the name alone, in **Sender contains**, checked. The subject is filled in too, but its condition starts **unchecked** — a rule that has to match one sender *and* one exact subject line matches, in practice, only the conversation you made it from. If you did want the subject as well, check its box; the text is already there. Everyone else the message was sent to, on its To and Cc lines, goes in **Sent to any of these addresses**, also **unchecked**. The address of the account the message is in is left out, since nearly all of that account's mail is sent to it. To make a rule for mail sent to one of those addresses, such as a mailing list or one of your aliases, delete the addresses you don't want, check the box, and uncheck **From any of these addresses** if the sender shouldn't matter. Any one address in the list is enough to match, so trim the list before you check it. This does not work on a message in a shared mailbox, whose rules are managed in Outlook; see [Shared mailboxes](#shared-mailboxes).

### Microsoft 365: server-side rules

If you have a **work or school** Microsoft 365 (Exchange) account, the Rules Manager does a little more. Alongside your client-side rules, it shows the **server-side rules** on your Exchange mailbox — the same rules Outlook calls "Inbox rules." A server rule runs on Microsoft's servers, so it acts on your mail **even when QuickMail is closed**, and it applies wherever you read that mailbox.

Server-side rules are an organization feature, so **personal Outlook.com, Hotmail, and Live.com accounts do not have them** — even when connected through Microsoft 365 directly. For a personal account the Rules Manager shows only client-side rules, the same as any other non-Exchange account.

**One list, marked where each rule runs.** For a work or school account, server-side and client-side rules appear together in a single list. Each row says where the rule runs — **on server** or **on client** — along with its name and whether it is enabled. Creating, editing, enabling or disabling, and deleting all work the same way whichever kind a rule is; only server-side rules can be reordered. The status line counts them the same way — "4 rules: 3 on server, 1 on client" — so which kinds an account is holding is on screen, and **F6** cycles round to read it back. If one kind can't be loaded, the status line says so and counts only the kind that did.

**QuickMail chooses where a new rule lives.** When you create a rule, QuickMail saves it as a server rule whenever it can, so it keeps working while QuickMail is closed. A rule that needs something only QuickMail can do — today that is **Mark as read**, **Mark as unread** or **Play a sound** — is saved as a client-side rule instead. On a work or school account, which *does* also do server rules, QuickMail announces that when it happens; the saved rule's own row says **on client** either way, so where it went is there to read whether or not you have announcements turned on.

**Mark as read runs in QuickMail, not on the server.** Microsoft 365 will accept a server-side rule that marks messages as read, but Outlook Classic (the desktop Outlook for Windows) treats "mark it as read" as something only a client-side rule can do. It cannot show a server-side rule that marks messages as read, and when it saves its own rules it can switch such a rule off, saying that one or more rules could not be uploaded. So QuickMail no longer puts **Mark as read** in a server-side rule: a new rule that marks messages as read is saved as a client-side rule, which runs while QuickMail is open. Because a client-side rule cannot also **Stop processing more rules**, **Save** says so if you choose both.

A server-side rule that already marks messages as read, whether an earlier version of QuickMail made it or you made it in Outlook on the web, is left exactly as it is: QuickMail never removes the step for you. The detail pane says that Outlook Classic may not show the rule. When you edit it, a line under **Enabled** explains the same, and **Save** will not store the rule while **Mark as read** is checked. Clear **Mark as read** and save, and the rule keeps everything else and should show up in Outlook Classic again. If Outlook Classic switched the rule off, it stays off until you check **Enabled** as well. If marking as read is all the rule does, clearing it would leave the rule doing nothing, which **Save** refuses; the line under **Enabled** says so, and the way to keep the rule's effect is to delete it and create a new rule that marks messages as read, which QuickMail saves as a client-side rule. If you still want those messages marked as read, add a client-side rule that marks them as read; bear in mind that client-side rules act on mail in the Inbox, so it will not see messages a server-side rule has already moved somewhere else. Turning such a rule on or off, reordering it, and deleting it work as before without changing it.

**Some server rules cannot be edited here.** A rule you built in Outlook may use conditions or actions QuickMail cannot yet represent exactly. Rather than risk turning it into something you did not intend, QuickMail turns **Edit** off for that rule, and the detail pane says why. You can still read it, turn it on or off, reorder it, and delete it; change the rule itself in Outlook. A rule the server marks **read-only** is different: it cannot be changed here at all, so Edit, Delete, Enable or Disable, and Move are all turned off.

**Names on addresses.** In a server-side rule an address can carry a person's name too, the way Outlook shows it. The **From any of these addresses**, **Sent to any of these addresses** and **Forward to** boxes show such an entry as `Name <address>`, and a name that holds a comma is in quotes, as in `"Ford, Kelly" <kelly@example.com>`, so it stays one entry. Saving keeps every name, so editing a rule made in Outlook no longer strips them. You can type an entry the same way; an address typed on its own is saved with the address as its name, which is how Outlook stores one. The rules list shows a named entry as the name with the address after it in parentheses.

**Testing.** **Test** works on **client-side rules only**; for a **server rule** the Test control is turned off, the same way Edit and Delete are for a read-only rule — a server rule runs in Exchange, so there is nothing local to test it against.

**Run on Existing Mail.** This applies **the selected account's** client-side rules to the mail already in its Inbox — matching the one-account-at-a-time layout, so it never acts on rules for an account you are not looking at. It is available only when that account has at least one enabled client-side rule; a Microsoft 365 account whose rules are all server-side has nothing for it to do (server rules run in Exchange and cannot be applied to existing mail from here), so the control is turned off in that case.

**What your organization may need to allow.** For most work or school accounts, an administrator has to permit QuickMail to read and change your mailbox rules before this works. If that permission is not in place, you will see a message about it rather than your server rules; ask your administrator to grant QuickMail access.

---

## Saved Views

A saved view is a named filter you can return to instantly — for example, "Unread from work" or "Flagged in the last 7 days."

If all you want is a quick way to a folder, a favorite is simpler; see [Favorites or a saved view?](#favorites-or-a-saved-view).

Open the **View Manager** from the **View** menu or the command palette. Create a view by choosing a folder (or All Inboxes), a message filter, and optionally a date limit. Assign a hotkey to jump to it directly.

Press the assigned hotkey from anywhere in the main window to switch to that view immediately.

### Creating a View

Go to the folder you want (any folder, or a merged one such as All Inboxes), and set the view mode, filter, and sort. Then choose **View → Views → Save View…**. The dialog opens in the **Name** box, filled in from the account, folder, and day limit, for example "Work Inbox, last 7 days"; change it if you like. Press Tab to reach the other settings, and then the buttons. Optionally press **Set…** and the keys you want for the view. Under **Day Limit**, leave **Show all messages** checked, or clear it and type a number of days, such as 7. Then choose **Save View**.

### Going to a View

- Press the view's key from anywhere in the main window.
- Choose it from **View → Views**, where the view you are in is checked.
- Expand **Views** at the top of the folder tree and choose it.
- Type its name in the command palette, where views are in their own category.

While a view is active, the window title shows its name.

### Day Limit

A day limit shows only mail from the last so many days. It adds to the view's filter ("Unread, last 7 days" is unread mail from the past week). It changes only what is shown: QuickMail keeps checking mail across the whole [Sync Range](#sync-range), and the older mail is back as soon as you leave the view.

### Views Covering Several Folders

To add a folder to a view, first go to that folder in the main window: select it in the folder tree under its account, not the view. Then open **View → Views → Manage Views…** and select the view in the list. Press **Tab** to reach **Edit** and choose it, then choose **Save**. QuickMail asks: **Yes** replaces the view's folder, **No** adds the new one alongside it, and **Cancel** leaves the view alone. After you answer, the view's details list its folders. If QuickMail doesn't ask, the folder you were in is already in the view.

A view made from a combined folder, such as **All Inboxes** or **All Mail**, can't have a folder added to it. For one of those, QuickMail says so and asks instead: **Yes** replaces the combined folder with the folder you were in, **No** saves a new view of that folder and leaves this one as it is, and **Cancel** does nothing. A view of search results can't be replaced by a folder either, so for one of those QuickMail offers only **OK**, which saves a new view of the folder, and **Cancel**. A new view saved this way keeps the name and day limit you typed, but not the keyboard shortcut, which stays with the original view.

In the folder tree, a view with several folders has a ***view name* — All** entry, which shows them all together, and an entry for each folder.

### Managing Views

**View → Views → Manage Views…** opens the View Manager with the first view selected: your views are on the left, and on the right is what the selected one holds. **Apply View** goes to it, and **Delete** removes it after asking; only the view goes, not its folders or their messages, and the next view in the list is selected. If you were in that view, QuickMail leaves it, as **Clear View** does. **Edit** lets you change its key, day limit and name; **Save** then keeps those changes and, if you are in a different folder, asks whether to replace or add it. **Save As New** makes a new view from where you are. A view's mode, filter and sort are set when it is created, so to change them, make a new view with **Save As New** and delete the old one. A view's key also shows in **File → Settings → Keyboard Shortcuts**, and changing it in either place changes both.

You can also delete a view from the folder tree: select it under **Views** and press **Delete**, or choose **Delete View** from its context menu. QuickMail asks first, and deletes only the view; its folders and their messages stay where they are. A folder listed under a view is the folder itself, so **Delete** there deletes the folder, the same as under its account.

### Leaving a view

A view is a temporary overlay, not a change to your settings. **Clear View** — on the
**View → Views** menu and in the command palette — puts everything back the way the folder was:
grouping, filter, sort, and any date limit the view applied. Nothing a view does is kept once you
leave it. (If the view spans several folders, clearing it returns you to All Mail, since the folders
themselves were the view.)

You can also just change something. Adjusting the view mode, filter, or sort while a view is active
leaves the view — the title stops showing its name — and what you chose becomes that folder's own
setting.

Only what you changed comes with you. If you are in "Flagged this week" and you change the sort,
you leave the view with your new sort and the folder back to its usual self — you are not left
quietly filtered to flagged messages from the last seven days. The saved view itself is never
altered; press its hotkey again to go back to it.

---

## Startup

By default QuickMail opens to **All Mail**. You can tell it to open anywhere you like instead — one account's Inbox, a project folder, or **All Inboxes**.

### Choose your startup folder

The quickest way is from the folder tree itself:

1. Move to the folder you want (**Ctrl+Y** puts you in the folder tree).
2. Press the **Applications** key, or **Shift+F10**, to open the folder's context menu.
3. Choose **Set as Startup Folder**.

QuickMail confirms the change, and opens there every time it starts from then on.

You can also do it from **File → Settings → Startup**, where the **Opens in** field shows your current choice. Select **Choose…** to pick a different folder from the folder tree, or **Clear** to go back to All Mail. **Clear Startup Folder** in the folder context menu does the same thing.

If the folder later disappears — you delete it, rename it, or remove the account — QuickMail opens in All Mail and tells you why. Nothing is lost and nothing needs repairing.

### Go back to your startup folder

Wherever you have moved to, press **Ctrl+Shift+I**, or choose **View → Go to Startup Folder**, to go straight back to your startup folder, with focus in its message list. If you have not chosen one, that is All Mail. It works like Go to Inbox in other mail programs, with your startup folder as the inbox.

### Choose how much is checked at startup

Also under **File → Settings → Startup**, **Startup Sync** controls how much mail QuickMail checks while it is starting. This matters most if you have several accounts and a lot of folders.

- **Just my startup folder** (recommended) — checks only what your startup folder shows. If your startup folder is All Inboxes, that is every inbox; if it is All Mail, that is everything.
- **Every account's inbox** — checks each account's inbox, whichever folder you open in.
- **Every folder** — checks everything before settling. This is how QuickMail behaved before this setting existed.

New mail still arrives in your inboxes right away whichever you choose, so notifications are unaffected. Other folders are caught up by the background check — the **Check for new mail every** setting on the **General** tab. If you have set that to **Off**, other folders are only checked when you open them.

### Start QuickMail when you sign in to Windows

QuickMail can start by itself each time you sign in to Windows. This is **off** unless you turn it on.

1. Open **File → Settings** and go to the **Startup** tab.
2. Under **Windows Sign-In**, check **Start QuickMail automatically when I sign in to Windows**.
3. Choose **Save**.

**Start minimized**, just below, decides how QuickMail appears when Windows starts it. It is on by default, so QuickMail does not open its window over whatever you have started doing: it starts in the notification area if **Keep running in the notification area when I close the window** is on (**General** tab), and otherwise minimized on the taskbar. Mail is checked and notifications arrive as usual; open QuickMail from the taskbar, **Alt+Tab**, the tray icon, or the Start menu when you want it. Turn **Start minimized** off to have QuickMail open normally instead.

QuickMail uses the standard Windows startup list, so it also appears in **Task Manager** under **Startup apps** and in Windows **Settings → Apps → Startup**. You can turn it off from either place, and QuickMail respects that: its own check box then reads unchecked, with a note that Windows' startup settings have it turned off. Checking it in QuickMail and saving turns it back on.

Some things to know:

- **Installed copies only.** The installed QuickMail stays in the same place across updates, so the startup entry always works. A portable copy can be moved, which would leave Windows pointing at nothing, so on a portable copy the Startup tab explains this instead of offering the setting.
- **Uninstalling QuickMail removes the startup entry.** Nothing is left behind in your startup list.
- **If QuickMail is already open** when Windows gets round to starting it — you opened it yourself right after signing in — nothing happens; your window is not brought to the front.
- **Each profile is separate.** If you run QuickMail with `--profileDir`, turning this on starts that profile, and it has its own entry in the startup list.

---

## Calendar

QuickMail has a full, keyboard-first calendar. You can create and edit your own appointments, keep repeating events, get reminders, respond to meeting invitations, and — if you connect an online account — see and (for some providers) change the events already on your Microsoft, Google, or iCloud calendar. Everything is stored locally so the calendar works offline.

This page is long because the calendar does a lot. If you just want the essentials: press **Ctrl+Shift+C** to open the calendar, use the **Up and Down arrows** to move through your events, and on any appointment press **Tab** once for a details box with everything about it or **Enter** to open the full appointment. Press **N** to create a new one. The rest of this page fills in the detail, including a clear list of [what the calendar does and does not do](#what-the-calendar-does-and-does-not-do).

### Opening the Calendar

There are two ways in:

- Press **Ctrl+Shift+C** from anywhere in the main window.
- Select the **Calendar** node in the folder tree. It sits alongside your mail folders.

Either way, the message list is replaced by your list of events, and a small toolbar appears above it with the views, date navigation, and buttons for creating or editing appointments. Everything on that toolbar has a keyboard shortcut too, listed at the end of this page.

From the event list, **Tab** goes to the details box, the views, **Previous period**, **Go to today**, **Next period**, **Go To Date…**, the search box while you are searching, **New**, **Edit** and **Delete**, then the account list and the folder tree, and back to the event list. **Shift+Tab** goes the same way in reverse. **Alt+Y** chooses the Day view and **Alt+O** chooses the Month view. When the view you are in has no appointments, the list shows "No appointments".

> The calendar needs QuickMail's local cache, so it is **not available when you run QuickMail in online mode** (`--online`). In that mode the calendar announces that it is unavailable.

### Calendars (sources)

Expand the **Calendar** node in the folder tree to choose which events you are looking at:

- **All Calendars** — everything, merged together.
- **Local Calendar** — only the appointments you created in QuickMail, stored on this computer.
- **One entry per account** — the events from each account you turned calendar sync on for (see [Connecting an online calendar](#connecting-an-online-calendar)). Selecting the account shows all of its calendars merged.
- **Each calendar under an account** — if an account has more than one calendar (for example iCloud's Home, Family, and Work, or several Google or Outlook calendars), each appears as its own node beneath the account, so you can look at just that one.

Selecting a source filters the list to it. "All Calendars" is the usual choice for day-to-day use.

### Where Calendar sits in the folder list

**Calendar** starts as the first thing in the folder tree. If you reach your mail by arrowing down
from the top of the tree, you can move it out of the way: it moves like any other section at the top
of the tree. Move to the **Calendar** node and press **Alt+End** to put it at the bottom, or use
**Alt+Up** and **Alt+Down**, or **Reorder** on its context menu. See
[Arranging the folder tree](#arranging-the-folder-tree).

If you had chosen Calendar at Bottom of Folder List in an earlier version, Calendar stays at the
bottom.

### Choosing a default calendar for new appointments

If most of your appointments belong on one calendar, tell QuickMail which one and it will open the appointment editor on that calendar every time.

1. In the folder tree, move to the calendar you want — **Local Calendar**, an account, or one of the calendars beneath an account.
2. Open the context menu with **Shift+F10** or the Applications key (or right-click).
3. Choose **Use as Default Calendar for New Appointments**.

QuickMail confirms the choice in the status bar and announces it, and the calendar is marked **(default)** in the folder tree — its name is announced as "…, default calendar" — so you can always tell which one is set. The choice is remembered between sessions.

To go back to saving new appointments on your local calendar, choose **Clear Default Calendar** from the same menu.

Two things this does not do. It does not change which events you are *looking at* — that is still whatever source you have selected in the tree. And it is only a starting point: the **Calendar** picker in the appointment editor still lets you send any individual appointment somewhere else.

**All Calendars** cannot be the default, because it is several calendars at once and so names no single place to save to. If you choose it, QuickMail says so and leaves your existing default alone.

Both commands are also in the Command Palette (**Ctrl+Shift+P**) — as **Use as Default Calendar for New Appointments** and **Clear Default Calendar** — and you can assign them keys in **File → Settings → Keyboard Shortcuts**.

### The four views

Your events can be shown four ways. The views are a group of radio buttons on the toolbar: **Tab** to the group, then use the arrow keys to choose a view. Focus stays on the group as the view changes. While the event list has focus, these keys switch the view and keep you in the list:

- **Agenda** (press **A**) — a running list of upcoming events, oldest first. This is the default and the simplest to browse. Press **T** to filter it down to just today, and **T** again to show everything.
- **Day** (press **D**) — a single day's events.
- **Week** (press **W**) — one week, starting on whatever your Windows region setting uses as the first day of the week.
- **Month** (press **M**) — a grid of the whole month. Arrow keys move day by day and week by week; press **Enter** on a day to open that day in Day view.

The header above the list always tells you which view and which period you are looking at (for example, "Week of March 9 to March 15").

### Moving around the calendar

In Day, Week, and Month views:

- **Ctrl+Left** and **Ctrl+Right** move to the previous or next day, week, or month (whichever view you are in).
- **T** jumps back to today.
- **Ctrl+G** opens **Go to Date**: type or pick a date, then press **Go**. Day, Week, and Month views keep their view and recenter on the date you chose; from the Agenda list, Go to Date switches to Day view for that date. A **Go To Date…** button on the toolbar does the same thing.

(In Agenda view there is no "previous/next period" — the list is already continuous — so **Ctrl+Left/Right** do nothing there, and **T** toggles the today filter instead of jumping.)

### Reading an appointment

Move through the list with the **Up and Down arrows**. The list has **Subject**, **When**, **Status**, and **Calendar** columns; the Calendar column shows which calendar the appointment belongs to — for example **Apple: Family**, or **Local** for an appointment you created here. Each row is announced as a short summary that includes the calendar — for example, "Team standup, today 10:00 to 10:30, Accepted. Location: Zoom, calendar Apple: Family."

From any event you have two quick ways to see more:

- Press **Tab** once to move into a **details box** below the list that shows the full appointment (title, when, whether it repeats, location, for meeting invitations the organizer and your response status, and who is invited with each person's answer), read from the top so a screen reader can review it line by line.
- Press **Enter** to act on the appointment. On an invitation you **haven't answered yet**, Enter opens a short menu — **Accept**, **Tentative**, **Decline**, or **Open full appointment** — so you can respond right from the calendar (see below). On your own appointment, Enter opens the editor; on an invitation you've already answered, it opens the source email.

If you prefer each row spoken with field labels ("Subject …, when …, location …") instead of the concise form, turn on **Show field labels in the calendar event list** in **Settings → General**. It takes effect immediately.

### Responding to a meeting invitation

Invitations you receive by email show in the calendar with a **Pending** status until you answer them. You can respond without opening the email:

1. Arrow to the pending invitation and press **Enter**. A menu opens with focus on the first choice.
2. Choose **Accept**, **Tentative**, or **Decline** — or **Open full appointment** to read the original email instead. Press **Escape** to close the menu without responding.

QuickMail sends your reply to the organizer from the account that received the invitation and updates the appointment's status, so it no longer shows as pending. Accept, Tentative, and Decline are also in the Command Palette (**Ctrl+Shift+P**) when a pending invitation is selected.

You can also answer from the email itself. Open the invitation and the message starts with a short card giving the title, when the meeting is, where, and who organized it, followed by **Accept**, **Tentative**, and **Decline**. The card is worth reading even when you plan to answer elsewhere: for many invitations it is the only place the date and time appear at all — a meeting sent from Outlook for a Zoom call is a body of join links and dial-in numbers, and the when is carried in the attachment rather than written out. The card appears however you have QuickMail set to open messages, and in a message window the three responses are on that window's Command Palette (**Ctrl+Shift+P**) as well.

### Creating an appointment

Press **N** (or the **New** toolbar button) to open the appointment editor. It is a normal window you can tab through:

- **Title** — required.
- **All day** — check this for an all-day event; the time fields then switch off. Turning it back off restores the times you had.
- **Starts / Ends** — a date and a time for each. See **Entering dates and times** below.
- **Location** — optional.
- **Invite** — optional. The email addresses of people to invite, separated by semicolons. See [Inviting people to an appointment](#inviting-people-to-an-appointment).
- **Repeat** — leave as "Does not repeat" for a one-off, or set up a repeating appointment (see below).
- **Notes** — free text.
- **Calendar** — when you have a Microsoft, Google, or iCloud account connected, a picker lets you choose where the new appointment is saved. It lists your **Local Calendar** first, then every calendar you can write to on each connected account, named account-first: **Work: Team**, **Apple: Family**. Microsoft and Google accounts also get an entry for the account itself — **Work (default calendar)** — meaning whichever calendar that account normally files things into, which is useful when you do not mind and would rather it follow whatever you set on the provider's own site. iCloud has no such entry: an iCloud appointment always names the calendar it goes on. Calendars you only subscribe to, such as a holidays feed or someone else's calendar shared with you read-only, are left out: they are there to be read, and an appointment saved to one would only be refused. A calendar with nothing in it yet is offered like any other, so you can file the first appointment into it. With no connected calendar this picker does not appear and everything is saved locally. The picker starts on your [default calendar](#choosing-a-default-calendar-for-new-appointments) if you have set one, and on **Local Calendar** if you have not.

Press **Enter** (or the **Save** button) to save, or **Escape** to cancel. If something is wrong, QuickMail puts focus on the field at fault and shows the reason on an error line above the buttons; the message clears itself as soon as you fix it.

### Inviting people to an appointment

To make an appointment a meeting, type the people's email addresses in the editor's **Invite** field (**Alt+I** moves there), separated by semicolons. You can write a name with an address, as in `Ann Lee <ann@example.com>`. As you type, matching people and groups are suggested, just as in a message's **To** field and following the same settings (see [Choosing what is suggested](#choosing-what-is-suggested)): press **Down** to move into the suggestions and **Enter** to choose one, or press **Enter** or **Tab** right away to take the first when you are typing towards it, which is the one selected when the list appears; when nothing is selected, **Enter** and **Tab** keep what you typed. A group adds all its members. Save the appointment to an iCloud, Google or Microsoft calendar, and each person gets a meeting invitation in their email that they can accept or decline in their own mail program.

- **Who sends it.** Google and Microsoft send the invitations themselves. iCloud does too when its server offers to; if it does not, QuickMail emails them from your iCloud account. Either way, after you save QuickMail says how many people the invitation went to — or, if it could not be sent, why. The appointment is saved either way.
- **Changing a meeting.** Edit it as you would any appointment. When you save, the people invited get an update. Anyone you add to **Invite** gets an invitation, and anyone you remove gets a cancellation.
- **Deleting a meeting** you organized sends everyone a cancellation. The confirmation tells you who will get one before you answer.
- **Seeing who is coming.** The details box under the calendar list shows who is invited and how each person has answered (accepted, tentative, declined, or no reply). Answers arrive the next time the calendar syncs.
- **Someone else's meeting.** When you open a meeting you were invited to, the **Invite** field shows who is invited but cannot be changed: only the organizer changes the guest list.
- **Local Calendar** cannot send invitations — there is no server to send them from — so the editor asks you to choose one of your accounts' calendars instead. Repeating appointments cannot be meetings yet, because repeating appointments are kept on the Local Calendar.

### Entering dates and times

Every date and time field in the appointment editor works the same way, and so does the date in **Go to date**. Each one is an ordinary edit field: you can type into it, and you can change it with the arrow keys without typing anything.

In a **date** field:

| Key | Moves by |
| --- | --- |
| Up / Down arrow | One day |
| Shift+Up / Shift+Down | One week |
| Page Up / Page Down | One month |
| Ctrl+Page Up / Ctrl+Page Down | One year |

In a **time** field:

| Key | Moves by |
| --- | --- |
| Up / Down arrow | 15 minutes, landing on the quarter hour |
| Ctrl+Up / Ctrl+Down | One minute |
| Shift+Up / Shift+Down | One hour |
| Page Up / Page Down | One hour |
| Ctrl+Page Up / Ctrl+Page Down | One day |

Stepping a time past midnight moves the date with it, so 11:50 PM stepped up becomes 12:00 AM the next day.

You can also just type. Moving to one of these fields with the keyboard selects the value it is holding, so the first thing you type replaces it rather than being added on to the end of it. If you leave the field part-way through typing and come back to it, what you had typed is still there and still where you left it. Dates accept "8/3", "August 3", "2026-08-03", "today", "tomorrow", "friday", "next tuesday", a bare day number like "3" for that day of the month shown, and offsets like "+7", "-3", "+2w", "+1m", "+1y". Times accept "9", "930", "9:30", "9:30 AM", "9p", "14:30", "noon", "midnight", and offsets like "+30" or "-15". The words work in English. The names of days and months also work in the language QuickMail is shown in, and the other words do once they are translated. The names of months work in the language of your Windows regional format too, and the day can come before or after the month. Press Enter, save, or move to another field to apply what you typed; if it isn't something QuickMail can read as a date or a time, the field puts its previous value back and says so, and nothing is saved. If you are still in the field, that value is selected, so you can type another one over it.

**The end follows the start.** When you change the start date or start time, the end moves by the same amount, so a 30-minute appointment stays 30 minutes long and you are never sent back to fix an end you didn't touch. Changing the end directly sets a new length, which the start then preserves from that point on.

### Repeating appointments

In the editor's **Repeat** field choose Daily, Weekly, Monthly, or Yearly. You can then set:

- **Every N** — for example "every 2 weeks."
- **Until** — an optional date the repetition stops on.
- **On days** (Weekly only) — check the days of the week it should fall on. Leave them all unchecked to repeat on the same weekday as the start date.

When you later edit or delete one occurrence of a repeating appointment, QuickMail asks whether you mean **this event only** or **all events in the series**:

- **This event only** — changes (or removes) just that one date and leaves the rest of the series alone.
- **All events in the series** — changes (or removes) the whole repeating appointment.

### Editing and deleting

- Press **E** (or the **Edit** button) to edit the selected appointment.
- Press **Delete** (or the **Delete** button) to delete it. QuickMail always confirms before deleting.

What you can change depends on where the appointment lives:

- **Your own (Local Calendar) appointments** — fully editable and deletable.
- **Single events from a connected Microsoft, Google, or iCloud calendar** — editable and deletable; your change is sent back to that account.
- **Repeating events from a connected online calendar** — read-only for now; QuickMail tells you so rather than changing them.
- **Meeting invitations** — read-only. QuickMail explains why instead of failing silently.

If saving a change to an online account ever fails, QuickMail saves your appointment to the Local Calendar instead so your work is never lost, and tells you it did.

### Events your account will not let QuickMail change

Some events on a connected calendar can't be changed from QuickMail, because your account or your provider does not allow it. There are two kinds.

**Events on a calendar you can only read.** A calendar someone shared with you as read-only, or a calendar you subscribe to (such as a holidays calendar), is read-only for your account. Microsoft and Google tell QuickMail which of your calendars are read-only when they sync, so pressing **Delete** or **E** on an event from one tells you right away — for example, "Your account can only read the Holidays calendar, so this event can't be deleted here." — and nothing is attempted. Change such an event wherever it comes from: the person who shared the calendar, or the subscription. Birthdays on a Microsoft account follow your contacts, so change or clear the birthday on the contact in your Microsoft account.

**Events your provider manages itself.** Google keeps some events under its own control and restricts what any outside mail or calendar program may change on them:

- **Birthdays** — generated from your Google Contacts, usually titled "Happy birthday!"
- **Out of office**
- **Working location**
- **Focus time**
- **Events Gmail created for you** from a message, such as a flight, hotel, or delivery.

Google allows some changes to these and refuses others, so QuickMail tries what you ask. If Google refuses, QuickMail tells you why in plain words, such as "Google doesn't let other programs change birthday events. Change the birthday on the contact in Google Contacts." The event is not damaged and nothing is lost — Google simply declined the change, and QuickMail leaves the event as it was.

If any provider refuses a change because your account is not allowed to make it, QuickMail says so, for example "Microsoft doesn't allow your account to change this event." Any other failure, such as a lost connection, is still reported as "Could not update your online calendar."

What to do instead, depending on the Google event:

- **Birthday** — it follows the contact, so change or clear the birthday on that person in **Google Contacts**. To stop seeing birthdays altogether, hide the **Birthdays** calendar in Google Calendar's settings; QuickMail will stop showing them at the next sync.
- **Out of office, Working location, Focus time** — create, change, or remove these in **Google Calendar** on the web or in its mobile app, where the special editors for them live.
- **An event Gmail created** — open the original message in Gmail and remove it there, or turn the feature off in Google Calendar's settings under events from Gmail.

After making the change on the provider's side, press **F5** in the calendar (or run **Sync Calendars Now**) to pull the corrected events down.

Repeating events from a connected calendar, and meeting invitations, are read-only in QuickMail for a different reason — QuickMail does not write those back yet. In those cases QuickMail tells you so before anything is attempted.

### Reminders

Reminders are **off by default**. To turn them on, open **Settings → General**, check **Remind me before appointments**, and set the **Minutes before** value (10 by default). When a reminder is due, QuickMail shows a Windows notification and announces it, telling you how long until the appointment and where it is. Each reminder fires once per session.

There is a single reminder lead time for all appointments; per-appointment reminder times and snoozing are not offered.

### Exporting an appointment

To share an appointment as a standard calendar file, select it and choose **Export Appointment as .ics** from the command palette (**Ctrl+Shift+P**) or the toolbar/menu. QuickMail writes a `.ics` file you can send to someone or import elsewhere. (Exporting one occurrence of a repeating appointment exports the whole series.) This action has no default keyboard shortcut, but you can assign one in **File → Settings → Keyboard Shortcuts**.

### Importing a .ics file

To bring appointments from a `.ics` file into QuickMail — a booking confirmation, a conference or school schedule, or an export from another calendar program — choose **File → Import Calendar File (.ics)…**, the same item on the Calendar node's context menu in the folder tree, or **Import Calendar File (.ics)…** from the command palette (**Ctrl+Shift+P**). Choose one or more files in the Open dialog and press **Enter**.

The appointments go into the **Local Calendar**, where you can edit and delete them like any appointment you created. When the import finishes, QuickMail shows the calendar with the first imported appointment selected and tells you how many were imported, for example "Imported 12 appointments to Local Calendar. 1 skipped."

- **Importing the same file again is safe.** An appointment that is already in the Local Calendar is updated rather than added a second time, and QuickMail says how many were updated.
- **Repeating appointments keep their pattern**, and any occurrences the file leaves out stay left out. When the file moves one occurrence to another time, that occurrence appears on its new day.
- **Cancelled appointments are skipped**, and counted in the "skipped" number.
- **Nothing is sent to anyone.** A file that contains a meeting invitation is imported as a plain appointment; QuickMail does not reply to the organizer.
- If a file contains no appointments QuickMail can use, a message says so and nothing changes.

Import is a one-time copy: later changes to the original calendar do not follow. Reminders use your usual reminder setting, not any alarms in the file. This action has no default keyboard shortcut, but you can assign one in **File → Settings → Keyboard Shortcuts**.

### Searching your appointments

Press **Ctrl+Shift+S** while the calendar is open to search. Type to filter the list by title, location, or notes; the count of matches is announced as you type. Press **Down Arrow** to move from the search box into the matching appointments. Press **Escape** to clear the search and return to the full list.

### Responding to meeting invitations

When you open an email that contains a meeting invitation, QuickMail adds an event card to the top of the message with three buttons: **Accept**, **Tentative**, and **Decline**. Choosing one sends your reply to the organizer and updates your calendar right away — no restart or refresh needed. If the invitation has been cancelled by the organizer, the card says so instead of offering buttons, and the matching calendar entry is removed. From the calendar list, pressing **Enter** on an invitation-based event opens the original email it came from.

### Connecting an online calendar

Calendars connect **per account**, the same way contact sync does. When you add an email account — or later, in **Manage Accounts** — check **Sync calendar from this account** and QuickMail shows that account's calendar in the Calendar view. Nothing is synced until you check the box, and unchecking it removes that account's events again. The checkbox is offered for the providers QuickMail can read:

| Provider | See your events | Create / edit / delete from QuickMail | Setup |
|----------|-----------------|----------------------------------------|-------|
| **Local Calendar** | — (they live here) | Full | Nothing to set up; it is always there. |
| **Microsoft** (Outlook.com, Microsoft 365) | Yes | Yes, for single (non-repeating) events | Check **Sync calendar from this account**. Microsoft asks once for calendar permission. |
| **Google** | Yes | Yes, for single (non-repeating) events | Check **Sync calendar from this account**. Permission was granted when you signed in for mail. |
| **iCloud** | Yes | Yes, for single (non-repeating) events | Check **Sync calendar from this account**. QuickMail uses the app-specific password you already entered for the account — no separate setup. |

When you create an appointment you can choose which of an account's calendars it goes on — see the **Calendar** picker under [Creating an appointment](#creating-an-appointment). This works for Microsoft, Google and iCloud alike; Microsoft and Google additionally let you say "this account's usual calendar" without naming one.

**Turning it on for an account you already have:** open **Manage Accounts**, select the account, and check **Sync calendar from this account**. It applies immediately — a **Calendar → [account]** node appears in the folder tree and the events sync in the background. Unchecking it removes them.

Connected calendars refresh automatically in the background (roughly every 15 minutes, and once shortly after startup), and again whenever you open the calendar, so an appointment you added somewhere else is there when you look. The list opens right away from what QuickMail already has and folds in anything new when the account answers; opening the calendar again within half a minute reuses what it just fetched rather than asking again. Press **F5** to refresh on demand, or use **Sync Calendars Now** from the command palette. Syncing is a one-directional download plus, for Microsoft and Google, the single-event write-back described above; it never opens a sign-in prompt on its own — if an account needs you to sign in again for calendar access, QuickMail tells you.

### What the calendar does and does not do

To set expectations clearly:

**It does:**

- Let you create, edit, and delete your own appointments, including all-day and repeating ones.
- Show four views (Agenda, Day, Week, Month) and jump to any date.
- Remind you before appointments (when you turn reminders on).
- Respond to meeting invitations and keep your reply in sync.
- Invite people to appointments on Microsoft, Google, and iCloud calendars, and send them updates and cancellations.
- Download events from Microsoft, Google, and iCloud calendars, and create, edit, and delete single (non-repeating) events on any of them.
- Export any appointment as a `.ics` file.
- Import `.ics` files into the Local Calendar.

**It does not (yet):**

- Work in online mode — it needs the local cache.
- Send **repeating** appointments to an online account (repeating appointments are saved to the Local Calendar).
- Send invitations from the Local Calendar.
- Edit or delete **repeating** events that came from an online calendar (repeating server events are read-only).
- Edit or delete the events your provider manages for you — Google birthdays, out-of-office, working location, focus time, and events Gmail created from a message. Google restricts this for every outside program, not just QuickMail; when it refuses a change, QuickMail tells you why. See [Events your account will not let QuickMail change](#events-your-account-will-not-let-quickmail-change).
- Connect calendars from generic CalDAV servers other than iCloud (Fastmail, Nextcloud, and the like).
- Subscribe to public `.ics` calendar feeds (holidays, sports schedules, and the like).
- Offer multiple named calendars, calendar colors, per-appointment reminder times, or reminder snoozing.

By default, invitations you have **declined** are hidden. Showing them is an advanced option set in the configuration file (`ShowDeclinedEvents`) and takes effect after a restart.

Repeating appointments are expanded for browsing from about a week ago through the next twelve months; events far outside that window may not appear in the continuous Agenda list until you navigate to their date.

### Calendar keyboard shortcuts

These work while the calendar list (or, where noted, the Month grid) has focus:

| Shortcut | Action |
|----------|--------|
| `Ctrl+Shift+C` | Open the Calendar |
| `A` / `D` / `W` / `M` | Agenda / Day / Week / Month view |
| `T` | Today (filter to today in Agenda; jump to today in Day/Week/Month) |
| `Ctrl+Left` / `Ctrl+Right` | Previous / next day, week, or month |
| `Ctrl+G` | Go to Date |
| `Enter` | Respond to a pending invitation (Accept / Tentative / Decline menu); or edit your own appointment; or open an answered invitation's source email; or (in Month view) open the selected day |
| `N` | New appointment |
| `E` | Edit appointment |
| `Delete` | Delete appointment |
| `Ctrl+Shift+S` | Search appointments |
| `Escape` | Clear search / leave the calendar |
| `F5` | Refresh |
| `F6` | Move to the next pane |

Export as `.ics`, the invitation responses (Accept, Tentative, Decline), and the two [default-calendar](#choosing-a-default-calendar-for-new-appointments) commands are available from the command palette (**Ctrl+Shift+P**) and have no default key until you assign one.

---

## What Syncs and What Doesn't

QuickMail talks to your accounts for three kinds of information — mail, contacts, and calendar — and it treats each one differently. Everything else QuickMail knows about is stored on this computer and never leaves it.

The direction matters, so it is worth being blunt about it: a **two-way** item is safe to change in QuickMail, and the change reaches your account and every other program you read mail with. A **download only** item is a copy — changing it in QuickMail either is not offered, or would be undone the next time QuickMail refreshed. **This computer only** means exactly that: reinstall Windows or move to a second machine and you start over.

| What | Direction | What that means for you |
|------|-----------|--------------------------|
| **Messages** | Two-way | Read and unread, moving between folders, deleting, and sending all go to the server. Another program sees the same state. **POP3 accounts are the exception** — the protocol has nowhere to record any of it, so everything but sending stays on this computer. See [POP3 accounts](#pop3-accounts). |
| **The built-in flag** | Two-way | Set or cleared in QuickMail, it shows up everywhere else, and a message flagged elsewhere arrives here already flagged. |
| **Named flags you create** | This computer only | The name and color exist in QuickMail alone. Other programs, and QuickMail on another computer, will not see them. |
| **Contacts** | Download only | QuickMail reads your Microsoft, Google, and iCloud contacts and never writes back. Synced contacts cannot be edited or deleted in the address book — [make the change at the account and re-sync](#changing-or-deleting-a-synced-contact). |
| **Calendar events** | Mostly two-way | Single (non-repeating) events on a connected calendar can be created, edited, and deleted from QuickMail. Repeating events, meeting invitations, and the events your provider manages for you are [download only](#events-your-account-will-not-let-quickmail-change). |
| **Meeting responses** | Two-way | Accept, Tentative, and Decline are emailed to the organizer and update your calendar. |
| **Client-side mail rules** | This computer only | They run inside QuickMail as mail arrives. They are not server-side rules — your provider does not know about them, and they do nothing while QuickMail is closed. |
| **Server-side mail rules** | Two-way | Only on a work or school Microsoft 365 account, and not on a shared mailbox, whose rules are managed in Outlook. They live on your Exchange mailbox, so they run while QuickMail is closed and apply wherever you read that mailbox. Your organization may need to allow QuickMail to manage them, and a rule the server marks read-only cannot be changed here. See [Microsoft 365: server-side rules](#microsoft-365-server-side-rules). |
| **The Outbox** | This computer only, until sent | Messages and drafts queued while the server was unreachable wait in QuickMail's data folder and go to your account the next time it connects. No other program sees them until then. See [Working Offline: Drafts and the Outbox](#working-offline-drafts-and-the-outbox). |
| **Everything else in QuickMail** | This computer only | Settings, themes, keyboard customizations, signatures, message templates, saved views, message-list field choices, contact groups, and the contacts you typed in yourself. |

### If something you changed came back

That is nearly always a download-only item. QuickMail refreshed from the account, the account still had the old version, and the old version won. The fix is the same in every case: make the change where the item actually lives — your account's own contacts or calendar on the web — and then refresh QuickMail (**Sync Now** in the address book, **F5** in the calendar).

### Moving to a new computer

Your mail, your contacts, and your connected calendars come back on their own once you add your accounts again, because they live on the server. The **This computer only** rows above do not: client-side rules, flags you named, templates, signatures, saved views, and your settings are stored in QuickMail's data folder (`%APPDATA%\QuickMail`) and need to be copied across if you want them.

**A [POP3 account](#pop3-accounts) is the exception to the first sentence.** If it is set to remove mail from the server once collected, the server has nothing left to give back and `mail.db` in that data folder is your mail — copy it across, or back it up, like any other document.

---

## Working Offline

QuickMail keeps a copy of your recent mail on this computer, and when the connection drops you keep reading it. The status bar's connection label reads **Offline**; screen readers hear "Offline. Showing cached messages." once, and "Back online." when the connection returns. QuickMail waits a few seconds before saying Offline, so a momentary blip never interrupts you.

### What works offline

- Reading any message you have opened before, or that QuickMail fetched ahead of time (it keeps the newest messages of each folder you open, and the ones around any message you read). To keep more, see [Reading messages without a connection](#reading-messages-without-a-connection).
- The message list of every folder you have opened, with its unread state and flags.
- Searching and filtering what is on this computer, the calendar, and the address book.
- Composing. Saving a draft keeps it on this computer, and Send queues the message; both go to your account the moment the connection returns. See [Working Offline: Drafts and the Outbox](#working-offline-drafts-and-the-outbox).

When you open a folder offline the status bar reads "Offline — showing 12 cached messages." or "Offline — no cached messages in Projects." It never sits on "Loading…".

### What needs a connection

- A message that was never downloaded: "This message is not available offline." Reply and Forward on it say the same and open nothing.
- Attachments: "Attachments are not available offline."
- New mail, folder changes, and everything else a server has to do. Marking as read or unread, flagging, moving and deleting are not queued, and the next sync after the connection returns puts the message back the way the server has it. Marking as read or unread offline still changes the message list and says it was marked, so mark the message again once you are connected. Only composing waits for you.

### Reading messages without a connection

By default QuickMail keeps the full text of a message only once you have opened it, or when it fetched a few ahead of time. To have more ready before the connection drops, choose a window under **Settings → General → Sync → Download messages for offline reading**: **Off** (the default); the last **7**, **30** or **90** days; the last **6 months** or **year**; or **All mail**.

With a window set, the sync at launch and each background check (**Check for new mail every**) finish by downloading the text of each Inbox message in that window that QuickMail does not have yet, newest first, a few hundred at a time; new mail arriving in the Inbox gets its text right away. When a pass completes you hear "Downloaded 120 messages for offline reading." once. A few things to know:

- Inbox only, unless you also check **Include other folders, not just the Inbox**. Then Sent, Archive and your other folders are downloaded too — everything except Trash, Junk and Drafts — Inbox first. Search finds words in the text of those messages only once they are downloaded, so this is what makes searching your sent and archived mail work without opening each message. It can download a great deal more, so it is off by default. Without it, other folders keep working the way they always have: a message is kept once you open it.
- Never wider than the **Sync range** above it, since QuickMail cannot keep what it has not synced.
- Attachments are not included. Opening one still needs a connection.
- POP3 accounts already keep every message whole, so the setting does not apply to them.
- The text lives in `mail.db` in QuickMail's data folder, which grows accordingly — roughly tens of megabytes for a month of a busy Inbox, so a year or all mail can run to hundreds of megabytes or more.
- The status bar says how it is going: "Messages: 1,240 of 2,000 downloaded", and "Messages: downloading 120 of 500" while a batch is coming down. Press **Ctrl+9** to reach the status bar and **Right** to move along it. Nothing is said aloud as it changes; it is there to be read when you want it.
- A large window fills in gradually. Each pass downloads up to 500 messages per Inbox, newest first, so a big Inbox set to a year or all mail takes many background checks to finish.

### Getting back online

Nothing to press. When Windows reports the network again QuickMail reconnects every account by itself; if the network is up but the server does not answer (a hotel or airport sign-in page, an outage at the provider), it keeps trying on its own, first every half minute and then every five. **F5** forces an attempt at any time. Once something answers, the folder you are looking at refreshes and anything waiting in the Outbox goes out.

---

## Moving Your Settings to Another Computer

If you use QuickMail on more than one computer, or are setting up a new one, you can carry your settings across in one file instead of setting everything up again. The same file also works as a backup of your settings before you reinstall Windows.

### Turning it on

Exporting and importing settings are off until you turn them on, on each computer you use them on: open **Settings**, go to the **Advanced** tab, and check **Allow exporting and importing settings** (**Alt+X**). **Export Settings** and **Import Settings** then appear on the **File** menu and in the Command Palette right away, and stay there until you turn the setting off. Importing settings never changes this setting, on either computer.

### Exporting your settings

1. Choose **File → Export Settings…**, or **Export Settings** from the Command Palette.
2. The window lists what can go into the file, all of it checked: accounts and signatures; rules, saved views, flags and watched conversations; the address book; message templates; keyboard shortcuts; themes and message list layout; the Local Calendar; and your preferences with the custom spelling dictionary. The list is one stop when you press **Tab**; arrow through it (**Home** and **End** go to the first and last) and press **Space** to leave something out.
3. Press **Tab** to read a summary of what the file will hold. It contains email addresses, server names, signatures and, if you leave them checked, your address book and Local Calendar. **It never contains a password or a sign-in.**
4. Choose **Export…** and save the file. Its name ends in `.qmsettings`. QuickMail says how many categories it saved and how large the file is, and returns you to where you were.

Your own sound files go into the file along with rules or preferences, up to 32 MB of them, each scheme's with that scheme. A sound that several schemes use is counted once toward the 32 MB. On the other computer they are added to the sounds already there. If a sound with the same name is already there, it stays as it is. A settings file from QuickMail 0.8.69 or earlier keeps all its sounds together; QuickMail copies each one into the schemes that use it, and where the other computer already had a sound of that name, it copies the one already there into those schemes. Importing preferences replaces the sound schemes on the other computer, including schemes of your own, with the ones in the file. To share a single scheme instead, see [Sound Schemes](#sound-schemes).

Keep the file somewhere private: although it has no passwords in it, it does have your contacts and account details. Copy it to the other computer however you like, on a USB stick or through a folder you already sync.

Your mail is not in the file. It comes back from your mail servers on the other computer. Three things in QuickMail exist only on this computer and are not carried: mail in a POP3 account that is set not to leave mail on the server, the folders you made on a POP3 account (mail that comes back from the server arrives in the Inbox, and a rule that filed into one of those folders leaves the mail in the Inbox until you point it somewhere else), and unsent mail waiting in the Outbox.

### Importing them on the other computer

**On a new install**, you do not need to turn anything on. The first time QuickMail starts, **Add Account** opens with an **Import Settings…** button (**Alt+I**). Choose it, pick the `.qmsettings` file, and carry on from step 5 below. The button is there until the first account is added, so you can close Add Account and come back to it later from the **Accounts** button on the toolbar. If you cancel the import, you are taken back to Add Account. Using it does not turn on **Allow exporting and importing settings**: that stays off until you turn it on yourself.

**On a computer that already has QuickMail set up:**

1. Turn on **Allow exporting and importing settings** on this computer (see *Turning it on*).
2. Send, save or close any message you are writing. Importing restarts QuickMail, and it will not go ahead while a message window is open.
3. Choose **File → Import Settings…**.
4. Pick the `.qmsettings` file.
5. A preview opens before anything changes, with focus on its summary: which computer the file came from, how many accounts will be added or updated, and what happens next. Press **F6** to move between the summary, the list of what will be imported, the accounts, and the buttons.
   - Each line of **What will be imported** says what is in the file and what it replaces here, for example "Message templates: 4 templates, replacing the 2 here".
   - Each account says what will happen to it: "will be added", or "already on this computer, settings will be updated". If this computer has the same address as a different kind of account (for example IMAP here and Microsoft 365 in the file), the account is added separately and the preview says so.
6. Choose **Import and Restart**, or **Cancel** to leave everything as it is. Pressing **Enter** in the summary or a list does not import; only the button does.
7. QuickMail closes, opens again, and brings the settings in as it starts. The **Settings Imported** window then opens with focus on the report: what came in, anything that was left out or turned off, and the name of the folder holding a copy of your previous settings. **Copy Report** puts the report on the clipboard.

If the file is not a QuickMail settings file, is damaged, or was made by a newer version of QuickMail, you are told so and nothing changes.

### What importing does

- **This computer ends up matching the file.** Rules, saved views, templates, keyboard shortcuts, themes and the other settings you exported replace the ones here, so importing the same file twice gives the same result. Anything you did not export is left alone.
- **Accounts are never removed.** An account in the file that is already here (the same address and the same kind of account) keeps its sign-in here and takes the file's settings and signature. An account that is not here yet is added. Accounts here that are not in the file stay as they are.
- **Shared mailboxes come with their account.** A shared mailbox is imported only when the account it belongs to is imported too.
- **Contacts synced from a server are kept.** Your own address book and groups are replaced with the ones in the file. A group member that was synced from a server is matched to the same person here by email address; one that cannot be found here yet is left out of the group, and the report says how many.
- **Local Calendar appointments are added and updated, never deleted.** An appointment already here is updated rather than duplicated.
- **Some settings belong to this computer and are not changed:** whether exporting and importing are allowed, where Save puts files, logging and connection diagnostics, whether to start minimized at sign-in, and your own Google sign-in app details if you set those up. A setting the file does not mention, because it was made by an older QuickMail, keeps its value here.
- **Anything that cannot be matched is turned off and named, never guessed.** A rule for an account that is not on this computer is switched off, and a saved view loses that account's folders. For a Microsoft 365 account, folders are found again by name the first time the account's folders load; a rule whose folder that account does not have is switched off, and the status bar says which. Set a folder on the rule to turn it back on.
- **A copy of your previous settings is kept** in a folder named `backup-` followed by the date and time, in QuickMail's data folder. If the import fails part-way, QuickMail puts everything back from that copy and tells you. If anything could not be put back, it names those files so you can copy them back yourself, with QuickMail closed.

### Signing in after an import

Passwords and sign-ins never travel between computers, so an account that is new on this computer has to be signed in once. An account that was already here keeps its sign-in, unless the file signs it in a different way. In the **Settings Imported** window, arrow to an account in **Accounts to sign in**:

- For a Microsoft or Google account, press **Enter** and sign in in the window that opens.
- For an account that uses a password, press **Enter** to move to the **Password** box, type the password, and press **Enter** again. Moving to a different account clears the box, so a password is never saved under the wrong account.

Each account reads as "needs sign-in" or "signed in". You can close the window and sign in later with **Reconnect** on the account instead.

---

## Notifications

New-mail notifications and the option to keep QuickMail running in the notification area when you close the window are both **off by default**. To turn them on, go to **Settings → General → Notifications**. For QuickMail's own sounds, see [Sounds](sounds.html).

### Show a Notification When New Mail Arrives

When this setting is on, QuickMail shows a Windows notification as new mail arrives in any inbox. The notification is announced by screen readers and appears in the Windows notification center, which you open with **Win+N** on Windows 11 (or **Win+A** on Windows 10). Pressing **Enter** on a notification brings QuickMail to the foreground and opens that message.

If multiple messages arrive together, the notification shows a count ("5 new messages") and brings QuickMail to the foreground when activated. Single-message notifications show the sender's name and subject and open that message.

**Shared mailboxes are an exception:** they do not notify by default, even with this setting on, because a shared mailbox is often a busy team address. To get notifications for a specific shared mailbox, turn on **Notify me of new mail in this shared mailbox** for it in Account Manager. This setting still has to be on for those notifications to appear. See [Shared mailboxes](#shared-mailboxes).

Notifications require **Windows 10 1809 or later**.

### Keep Running in the Notification Area When You Close the Window

When this setting is on, closing the main window hides QuickMail to the notification area (system tray) instead of exiting, so it keeps running and new-mail notifications continue to arrive. To restore the window:

- **From a notification:** press **Enter** on any new-mail notification.
- **From the tray icon:** move focus to the notification area with **Win+B**, arrow to the QuickMail icon, and press **Enter** (or the **Menu** key, then arrow to **Open QuickMail** and press **Enter**).
- **Double-activate the tray icon:** move focus to the notification area (**Win+B**) and double-activate QuickMail.

To quit when this setting is on:

- Use **File → Exit** from the app menu bar, or
- From the tray icon, press the **Menu** key and arrow to **Exit QuickMail**.

The first time you hide the window to the tray, a notification explains that QuickMail is still running — this message appears once only.

---

## Sounds

QuickMail can play a short sound when something happens, such as a message being sent or new mail arriving. Sounds for events are **off by default**, and you can also have a [rule](mail-rules.html) play a sound. This is a first version, and we would like to hear what you think; see [Tell us what you think](#tell-us-what-you-think). They add to QuickMail's announcements and status text rather than replacing them, so you still get those whether or not you use sounds.

### Turning Sounds On

Go to **Settings → Sounds** and check **Play sounds for mail events**. These events then have a sound:

- Message sent, message queued to send later, and send failed
- New mail, and mail in a conversation you are watching
- A delete, move, archive or empty trash that failed
- Connection lost and connection restored
- Calendar reminder, if you have turned on calendar reminders
- Message deleted, archived and moved
- Trash emptied
- Reached the end of a list: pressing **Up** or **Home** when the first message is already selected, or **Down** or **End** at the last (see [The Top and Bottom of the Message List](#the-top-and-bottom-of-the-message-list))
- A rule matched, which is the sound a [rule](mail-rules.html) set to **Default sound** plays
- Address inserted from suggestions: an address from the suggestion list going into To, Cc, Bcc or Invite (see [Address Autocomplete](#address-autocomplete))

One more event, **Address suggestions appeared**, is set to **None** in the built-in schemes, because screen readers that support suggestion lists play their own sound when the list appears. To hear QuickMail's sound for it as well, or instead, choose it in **Settings → Sounds**; its sound is **Suggest**.

If you delete or file a lot of mail in a row, you may prefer to set those three message sounds to **None**. Repeats of the same sound within a second are dropped, except the end-of-list and address suggestion sounds, which answer each key press. Each of those plays right away or not at all: it never waits behind another sound, and a new one cuts off the one before.

### The Top and Bottom of the Message List

When the first message is already selected, **Up** and **Home** have nowhere to go, and when the last is selected, neither do **Down** and **End**. The selection stays where it is, so nothing else tells you that you have reached the end. QuickMail does:

- If sounds are on and the scheme in use has a sound for **Reached the end of a list**, you hear that sound, a short, soft note, and nothing is said. Pressing again quickly plays it again, cutting off the one before.
- Otherwise, QuickMail says "Top of list" or "Bottom of list". It also says so, rather than playing the sound late, when another sound is still playing. QuickMail doesn't interrupt what your screen reader is saying to say it. It is an action result, like "No unread messages below", so you hear it while **Announce action results** is on, under **Screen Reader Announcements** in **Settings → General**.

This works in every message list view: the plain message list, Conversations, and the From and To groups, where the end is the last row you can reach, which is a message when the last group is expanded. Each press at the end tells you again. Holding a key down tells you once, when it gets to the end, rather than on every repeat. **Page Up** and **Page Down** are unchanged.

**Glass**, **Soft bell** and **Wood** have the new sound. Schemes you made yourself, or added from the Sound Scheme Gallery, have no sound for it until you choose one in **Settings → Sounds** (or the gallery offers an update for that scheme), and until then QuickMail says "Top of list" or "Bottom of list" instead.

### Choosing a Sound

1. In **Settings → Sounds**, arrow through **Sound events**. Each entry says the event and its sound, such as "New mail: Arrived".
2. Choose a sound in **Sound for this event**, or choose **None** to silence that event.
3. Choose **Preview** to hear it, at the volume showing, or press **Space** on an event in the list to hear that event's sound without leaving the list. Either one plays even if sounds are muted, and stops when you close Settings or preview **None**.
4. To use a sound of your own, choose **Choose File…** and pick a WAV or MP3 file of up to 5 MB and 30 seconds. QuickMail keeps its own copy in the scheme showing, so you can move or delete the original. Focus moves to **Sound for this event**, which now names your file. Each scheme keeps its own sound files, and lists only those, so to use the same file in another scheme, choose it there as well.
5. To delete one of your own sound files from a scheme, select an event that uses it and choose **Remove file…**. QuickMail first says how many of the scheme's events still use the file. Those play a built-in sound instead once the file is gone, and the file shows as "(missing)" in the list. Other schemes and rules keep their own copies. Removing a file takes effect at once, even if you then choose Cancel.

Choose **Save** to keep your changes. **Volume** sets how loud QuickMail's sounds are, within whatever Windows is set to. It starts at 80%.

### Sound Tutorial

To learn what each sound means, choose **Help → Sound Tutorial**. It lists every event by name. Arrow to one and press **Space** or **Enter** to hear its sound in the scheme you use, at your saved volume, even if sounds are off or muted. If the event has no sound, QuickMail says "No sound." If the event uses a sound file of yours that has gone, QuickMail says so and plays the built-in sound. **Escape** or **Close** closes the window. It changes nothing; to choose sounds or another scheme, use **Settings → Sounds**.

### Sound Schemes

A sound scheme is a set of choices, one sound for each event. **Sound scheme** chooses the one in use. QuickMail comes with three: **Glass**, **Soft bell** and **Wood**. They have the same sounds with the same melodies, so a sound means the same thing whichever you choose. The tone changes, and **Wood** is also a little quieter. To compare them, select an event, change the scheme and choose **Preview**, all before saving.

Each scheme keeps its own choices. Changing an event while **Glass** is chosen changes Glass only, and switching to **Wood** shows Wood's own choices. Changes you make to several schemes are all kept until you choose **Save** or **Cancel**, so you can switch back and forth while you decide. The line above **Sound events** says how many events in the scheme have a sound, such as "4 of 17 events have a sound".

**Make your own scheme.** Choose **New scheme…**, type a name and press Enter. The new scheme starts with every event set to **None**, so it is silent until you give events a sound. Focus moves to **Sound events**, ready for you to pick sounds. A scheme of your own can use the built-in sounds in any tone, listed as, for example, "Arrived (Soft bell)", as well as your own sound files. **Copy scheme…** does the same, but starts from the sounds of the scheme showing, which is the quickest way to make, say, Glass with your own new-mail sound.

**Rename scheme…** and **Delete scheme…** work on schemes of your own. Deleting a scheme deletes its sound files too, once you choose **Save**; no other scheme or rule uses them, since each keeps its own. If you choose **Cancel** instead, the scheme and its files stay. If you delete the scheme in use, QuickMail goes back to Glass. **Copy scheme…** copies the scheme's sound files along with it, so the copy and the original can then be changed or deleted separately.

**Reset a built-in scheme.** If you have changed Glass, Soft bell or Wood, **Reset scheme…** puts it back to how it ships. It is available only when the scheme showing has changes. Sound files of your own that you added to the scheme are deleted when you choose **Save**, unless you have given one of them to an event again since the reset; QuickMail says so when it asks. If you choose **Cancel**, the scheme and its files stay as they were.

**Get more schemes.** **Browse schemes…** opens the Sound Scheme Gallery, a list of schemes that other people have made and shared. It starts with two: **Essentials**, which has sounds only for the events you might otherwise miss (new mail, a send or action that failed, and the connection dropping and coming back), and **Maya Voicing Glass**, which plays each event's Glass sound and then has an AI voice say what the event was, a good way to learn the sounds. Each entry gives the scheme's name, who made it, and how many events it has a sound for; its description, author and licence are in **Details**, the next Tab stop, a read-only box you can read with the cursor keys, and the description and licence are also the entry's help text. Choose **Add** (or press Enter on a scheme) to add it as a scheme of your own, ready to preview. Choose **Save** to keep it, or delete it if you don't like it. A scheme you have already added says "Added." at the end of its entry, and **Add** is unavailable for it. When the gallery has a newer version of a scheme you added, its entry says "Update available." and the button becomes **Update**. Before anything changes, QuickMail tells you what the update will do. Before using anything from the gallery, QuickMail checks that the list is signed with the gallery's own key and that the file is exactly the one the list names, and then checks the scheme's sound files as it does for **Import scheme…**.

**Updates keep your changes.** QuickMail remembers the sounds of the gallery version you added. When you update, each event you left alone gets the new version's sound, each event you changed keeps your sound, and an event the new version has that your copy doesn't, such as **Reached the end of a list**, is added. An event you left alone that the new version no longer has a sound for goes silent, as it is in the new version. Your own sound files stay. A message tells you what will change, for example "3 events get the new version's sounds, 1 new event is added, 2 events you changed are kept." Choose **OK** to update, or **Cancel** or **Escape** to leave your copy as it is. The scheme keeps the name you gave it.

If an event has no sound in your copy and none in the gallery version either, QuickMail counts it as one you left alone, so a later version that gives it a sound gives it to you. Set it back to **None** afterwards if you want it silent.

A scheme you added before QuickMail 0.8.72 has no record of the gallery version, so QuickMail can't tell your changes from the gallery's. For those, a window asks which way to update, with focus on the first choice: **Add only what's missing** gives a sound to the events your copy doesn't have and changes nothing else; **Replace everything** gives every event the new version's sound, losing any changes you made; **Cancel** or **Escape** leaves your copy as it is. After **Replace everything**, the copy records the new version, so the next update keeps your changes. After **Add only what's missing**, it still can't tell, so the next update asks the same question.

Nothing changes until you choose **Save** in Settings. When you do, sound files from the old version that nothing uses any more are deleted; if you choose **Cancel** instead, your copy stays exactly as it was.

**Hear when an update is waiting.** If you have added a scheme from the gallery, QuickMail checks the gallery for updates to it at most once a day, a couple of minutes after it starts. When one is waiting, the status bar says so and you hear it, for example "An update is available for the Maya Voicing Glass sound scheme. Settings, Sounds, Browse schemes." QuickMail says it once for each new version, not again every day while it waits. Like QuickMail's own update notice, it is an action result, so **Announce action results** decides whether you hear it. QuickMail doesn't update anything by itself; open **Browse schemes…** and choose **Update** when you want it. To stop these checks, turn off **Check for updates to sound schemes from the gallery**, just below **Browse schemes…** in **Settings → Sounds**. Without a scheme from the gallery, or with that setting off, QuickMail contacts the gallery only while **Browse schemes…** is open. The check asks only for the gallery's list, and sends nothing about you or your schemes; see the [privacy policy](https://kellylford.github.io/QuickMail/privacy.html).

**Share a scheme.** **Export scheme…** saves the scheme showing, and any sound files of your own it uses, as a `.qmsounds` file. On another computer, or for someone else, **Import scheme…** adds it as a new scheme of your own, with its sound files. If a scheme of that name is already there, the new one gets a number after its name. Choose **Save** to keep an imported scheme.

A scheme file holds only standard WAV files (16-bit), the kind every app can play. If the scheme uses an MP3 or another kind of sound file of your own, **Export scheme…** turns it into a WAV file inside the exported file, so the scheme works in any app and in the gallery. The WAV keeps the sound's name, ending in ".wav". Your own MP3 stays as it is, and QuickMail still plays it. If a sound can't be turned into a WAV file of 5 MB and 30 seconds or less, it is left out, and **Export scheme…** tells you how many events have no sound in the file as a result. Schemes exported from QuickMail 0.8.69 still import with any MP3s they carry. When you import a scheme, a sound file in it that is damaged, too large or not a standard WAV file is left out, and QuickMail says how many events have no sound because of it.

The Idea Place's other apps, such as The Chat Place, share schemes the same way, but each app has its own events and its own kind of file. If you import a scheme made for another app, QuickMail tells you which app it is for.

### New Mail Sounds and Notifications

The new-mail sound works whether or not new-mail notifications are on. It follows the same rules:

- It only plays for unread Inbox mail dated after QuickMail started. The date is when the message was sent, or for Microsoft 365 and Outlook.com accounts, when it reached the server. Mail dated while QuickMail was closed stays silent, even if it only shows up in the list after you start QuickMail, so starting QuickMail doesn't play a sound for everything waiting for you.
- **Send and Receive** (**F9**) and the regular check for new mail follow the same rules as mail that arrives by itself.
- It does not play when more than five new messages arrive in one Inbox at once, such as when your computer wakes up. Two to five new messages play the sound once.
- A shared mailbox stays silent unless you turn on **Notify me of new mail in this shared mailbox** for it in Account Manager.

While **Play sounds for mail events** or **Mute all sounds** is on, notifications leave out the Windows notification sound, so you hear QuickMail's sound and not both. That applies even to an event set to **None**. A notification for mail a rule has just played a sound for leaves it out as well.

### When Sounds Stay Quiet

Sounds for things that happen on their own, such as new mail, connection changes and reminders, stay quiet during a presentation, while an app is running full screen, and during the quiet time Windows sets after a new account's first sign-in. Sounds that answer something you just did, such as a message being sent, still play. A message going out from the Outbox on its own counts as something that happened on its own.

**Windows Do Not Disturb does not silence QuickMail's sounds**, because Windows gives apps no way to tell when it is on. To silence them, use **Mute All Sounds**.

### Mute All Sounds

Choose **Tools → Mute All Sounds**, or run it from the Command Palette, to silence every sound, including anything playing. Do the same again to turn sounds back on. You can give it a keyboard shortcut in **Settings → Keyboard Shortcuts**.

### Tell Us What You Think

Sounds are new, and your experience decides where they go next. We would especially like to know:

- Are these the right events? Which are missing, and which would you never use?
- What do you think of the sounds? Which scheme do you prefer, and are any two sounds too alike, harsh, or easy to confuse with your screen reader's own sounds?
- How do the sounds work alongside your screen reader's speech?

Use **Help → Report a Bug**, or email [support@theideaplace.net](mailto:support@theideaplace.net).

---

## Tools Menu

The **Tools** menu is always available from the main window menu bar and groups together the commands used less often than day-to-day mail actions:

- **Address Book…** (`Ctrl+Shift+B`)
- **Rules…** (`Ctrl+Shift+L`) — opens the [Rules Manager](#mail-rules).
- **Mute All Sounds** — silences every [sound](sounds.html), and shows a check mark while it's on.
- **Command Palette…** (`Ctrl+Shift+P`)

**Choosing how QuickMail looks and reads is on the View menu**, not here — **Manage Themes…** opens the [Theme Manager](#themes), **Density** sets [message list density](#message-list-density), and **Message List Fields…** opens the [field chooser](#message-list-fields). **Next Theme** and **Previous Theme** have no menu items; run them from the Command Palette, or give them a key of your own in **File → Settings → Keyboard Shortcuts**.

---

## Connection Diagnostics

Connection Diagnostics records what QuickMail is doing when it talks to your mail servers, so a problem that is hard to describe can be looked at directly instead of guessed at.

It is **off by default** and most people will never need it. While it is off, nothing is recorded, no log file is created, no connections are made on its behalf, and no **Connection Diagnostics** item appears in the **Help** menu.

### When you might use it

Turn it on if:

- An account shows as **disconnected** when it seems to be working, or shows as connected when mail is not arriving.
- Mail stops arriving for one account but not others.
- An action reports a failure you cannot explain — a delete or move that "may not have completed", for example.
- You are filing a bug report about any of the above and want to include something concrete.

It is a troubleshooting tool, not something to leave on. Turn it off again once you have what you need.

### Turning it on

1. Open **Settings** (Ctrl+comma) and go to the **Advanced** tab.
2. Check **Record connection diagnostics**.
3. Select **Save**.

Recording starts immediately — you do not need to restart QuickMail first. That matters when a problem is happening right now, since restarting would clear the very thing you are trying to capture.

Once it is on, **Connection Diagnostics** appears in the **Help** menu.

### The Connection Diagnostics window

Open it from **Help → Connection Diagnostics**. Focus starts on the first account in the list.

**Accounts** lists every account with two things: the status QuickMail is currently showing for it, and what its mail server actually said the last time it was checked. When those two disagree, the list says so in plain words — for example that an account shown as disconnected answered normally, which means the status is wrong rather than the connection.

**Test this account** — press Enter on an account, or use the button, to check it right now. QuickMail opens a brand-new connection that shares nothing with the connections it is already using, signs in, and reads your Inbox. The result is announced and added to the list. This is the question the window exists to answer: whether the problem is your connection or what QuickMail is reporting about it.

**Connection events** is the running record, newest first. Each line is one event — a connection being opened, reused, or dropped, a sign-in failing, a status changing. The dropdown above the list filters it to a single account.

**Copy report** puts a complete report on the clipboard. **Save report** writes it to a text file. Either can be attached to a bug report or pasted into an email.

**Keyboard:** F6 and Shift+F6 move between the accounts list, the events list, and the buttons. Ctrl+Shift+P opens the command palette. Escape closes the window and returns focus to where you were.

### What it records

- Your account names, and the names and network addresses of your mail servers.
- Connection attempts and what happened to them, including how long they took and the exact error when one fails.
- Changes to the connection status QuickMail shows for each account, and what caused each change.
- The results of any checks it runs.

### What it never records

- Passwords or authentication tokens.
- The contents, subjects, senders, or recipients of your mail.
- Anything you type.

Your account names may be your email addresses, and your mail server names identify your provider, so it is worth knowing that before you share a report. If you would rather not send one, describe what you saw instead — that is still useful.

### Where it is kept, and removing it

The record is written to `connection.log` in your profile directory (usually `%APPDATA%\QuickMail`), next to QuickMail's other settings. It is capped in size and older entries are discarded, so it cannot grow without limit — a full session of ordinary use produces roughly 50 KB.

Recording stops as soon as you turn the setting off. To remove what has already been recorded, use **Delete QuickMail logs** on the **Advanced** tab, which deletes the connection log along with the application log.

---

## Data Folder and Command-Line Options

### What is in the data folder

QuickMail keeps everything in `%APPDATA%\QuickMail` (usually `C:\Users\<you>\AppData\Roaming\QuickMail`) unless you start it with `--profileDir`. The main files are:

| File | Holds |
|------|-------|
| `accounts.json` | Accounts: servers, ports, names. No passwords |
| `config.ini` | Your settings |
| `hotkeys.json` | Keys you assigned yourself |
| `contacts.json`, `groups.json` | The address book and contact groups |
| `rules.json` | Client-side rules |
| `views.json`, `folderviews.json` | Saved views, and how each folder was last left |
| `flags.json`, `watches.json` | Named flags and watched conversations |
| `templates.json` | Message templates |
| `custom.lex` | Words you added to the dictionary |
| `mail.db` | The copy of your mail kept on this computer |
| `msal.cache` | Encrypted Microsoft sign-in tokens |
| `quickmail.log`, `connection.log` | The application log and the connection diagnostics log |

Passwords are not in any of these files. They are in Windows Credential Manager. To move all this to another computer, see [Moving Your Settings to Another Computer](#moving-your-settings-to-another-computer).

### Settings with no switch in Settings

A few settings live only in `config.ini`. Close QuickMail before editing the file, because QuickMail rewrites it whenever you save settings. Lines starting with `#` are comments. Changes take effect the next time QuickMail starts.

| Setting | Values | Default | What it does |
|---------|--------|---------|--------------|
| `MaxImapConnectionsPerAccount` | `1`–`15` | `6` | How many connections QuickMail may open to each account's mail server at once. Background work stays below this, so opening a message always has room. Raise it only if your provider allows more |
| `AutoDiscoverOnline` | `on` / `off` | `on` | Whether adding an account looks up settings on the network for a domain QuickMail does not know; see [Automatic settings lookup](#automatic-settings-lookup) |
| `GraphPollSeconds` | `30`–`600` | `60` | How often a Microsoft 365 account is checked for new mail |

You can also set **Preview lines** for one account by adding a section named after the account's ID, which is in `accounts.json`:

    [account:xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx]
    PreviewLines = 1

### Command-line options

| Option | What it does |
|--------|--------------|
| `--profileDir <path>` | Keep all data in `<path>` instead of `%APPDATA%\QuickMail`. The folder is created if needed |
| `--online` | Fetch everything live from the server and keep nothing on this computer. Search is limited, and the calendar and Outbox are unavailable |
| `file.eml` | Open an email file in its own window, in the QuickMail already running if there is one. A file marked `X-Unsent: 1` opens as a new message to edit and send |
| `/debug` | Write detailed diagnostics to `quickmail.log` |
| `--help` | List the options and exit |

### Separate profiles

`--profileDir` gives you a completely separate QuickMail, with its own accounts, mail, and settings, for example to keep work and personal mail apart:

    QuickMail.exe --profileDir "C:\QuickMail\Work"

Each profile can run at the same time as the others. An account you add to a new profile asks for its password as usual. A profile folder belongs to one computer: Microsoft sign-ins and passwords stay on the computer that saved them, so do not share one folder between computers through a synced folder. To move to another computer, see [Moving Your Settings to Another Computer](#moving-your-settings-to-another-computer).

---

## Reporting Issues

QuickMail improves because people report problems and suggest changes. There are **three** ways to do it. They mostly differ in one thing: **whether you can be contacted for follow-up**. Pick whichever fits.

| Way | Where | Follow-up? | Best when |
|-----|-------|-----------|-----------|
| **1. Report a Bug → Send** | Help menu, in QuickMail | No | You want to report a problem but don't want any follow-up. |
| **2. Report a Bug → Copy report and open GitHub** | Help menu, in QuickMail | Yes (via GitHub) | You have a GitHub account and want automatic filing plus direct contact. |
| **3. Email** | `support@theideaplace.net` | Yes (by email) | You'd rather use email and want a personal reply. |

### 1. Report a Bug — Send it directly (no account needed, anonymous)

Choose **Report a Bug** from the **Help** menu (it's also in the command palette). A report window opens with a **Summary** and — all optional — **What happened**, **What you expected**, and **Steps to reproduce**. A **Preview** area always shows exactly what will be sent, built fresh from those fields as you type.

**Reports are filed as public issues on GitHub that anyone can read**, whether you send one here or submit it on GitHub yourself. Don't include email addresses, names or message content. The window says this at the top, and again on the Summary box and the Preview. Press Alt+P to move to the Preview.

Press **Send**. QuickMail files the report for you and shows a link to the issue it created.

Because a Send report includes **no email address or other identifying information**, there is no way for anyone to follow up with you about it. Choose this option when you want to report something but **don't want any direct follow-up**.

### 2. Report a Bug — Copy report and open GitHub (filed under your account)

In the same **Report a Bug** window, choose **Copy report and open GitHub** instead of Send. QuickMail copies the report to your clipboard and opens a pre-filled new-issue page on GitHub. You submit it there under **your own GitHub account**, so your GitHub contact information is attached and you'll be notified as the issue is discussed.

Choose this option when you **have a GitHub account** and want automatic bug reporting **plus** the ability to be contacted and to follow along.

### 3. Email us (personal follow-up)

If you'd rather not use the in-app tool at all, email **[support@theideaplace.net](mailto:support@theideaplace.net)**. Describe the problem in your own words — the more detail (what you did, what happened, what you expected), the better.

Choose this option when you **don't mind sending an email** and want a **personal follow-up**.

### What's included in a report — and what's never included

Alongside what you type, an in-app report (options 1 and 2) adds a short **Environment** section so a problem can be reproduced in the right context: the QuickMail version, your Windows version, the .NET runtime version, the version of the Microsoft Edge WebView2 runtime that shows messages, the active color theme, the current view, the current sort order, the message open mode (reading pane, tab, or window), and how many accounts you have set up together with the mail protocols they connect over — for example `2 (IMAP, Microsoft 365)`. Any shared mailboxes are counted separately, as in `2 (Microsoft 365), plus 1 shared mailbox`, since a shared mailbox is not one of your own accounts. That last line is counts and protocol names only: no address, server name, or account name is included.

**No message content, email addresses, account settings, passwords, or log file content is ever collected or sent.** The Preview shows the full report verbatim, so you always see exactly what is included before it leaves your computer.

---

## Settings

Press **Ctrl+,** to open Settings. Move between its tabs with **Ctrl+Tab** and **Ctrl+Shift+Tab**, or the arrow keys on a tab. For sounds, see [Sounds](sounds.html).

### General

- **Language** — the language QuickMail is shown in: **Same as Windows** (the default), English or Dutch. Takes effect the next time QuickMail starts. See [Language](#language).
- **Preview lines** — Off to 5 lines of message text under each row (3 by default). Takes effect when you next open a folder.
- **Display mode** — how folders you have not set up yourself are grouped: Messages, Conversations, From, or To.
- **Sync range** — how far back mail is kept on this computer; see [Sync Range](#sync-range).
- **Initial fetch count** — how many messages QuickMail fetches from a folder the first time it checks it.
- **Check for new mail every** — the regular check behind the server's own notice of new mail; **Off (server push only)** relies on the server alone.
- **Confirm before emptying trash** (**Mail Actions**) — on by default. When it is off and you have more than one account, QuickMail still asks if no folder is open, or if the folder tree and the folder you have open are for different accounts.
- **Recent folders on Move and Copy menus** (**Mail Actions**) — how many recently used folders the Move to Folder and Copy to Folder submenus list: Off, 5, 10, 15 or 20. Default 10. **Clear Recent Folders…** below it empties the list for every account. See [Recent folders](#recent-folders).
- **Default compose mode** — Plain Text, Markdown, or HTML
- **Reply in the original message's format** — on by default. A reply to a message that has formatting opens in HTML mode, with the original quoted as a quote block instead of every quoted line beginning with `>`. A reply to a plain-text message opens in Plain Text, or in Markdown if that is your default. Off, replies use the default compose mode. See [Editing Modes](#editing-modes).
- **Check spelling as I type** — on by default. Turn it off if a message stalls, or your screen reader misreads lines, after you paste a long text. See [Turning off spell checking as you type](#turning-off-spell-checking-as-you-type).
- **Auto-save drafts** — on/off and interval
- **Confirm before sending a message** — off by default. Asks before sending or queuing mail; applies to open compose windows as soon as settings are saved.
- **Suggest addresses as I type** — on by default, with **Suggest from my address book** and **Suggest people I've sent to** under it, both on. Turn off the first to have no address suggestions at all. See [Choosing what is suggested](#choosing-what-is-suggested).
- **Remember people I send to** — off by default. Remembers people you send to, kept apart from the address book, so they can be suggested; **Forget People I've Sent To** clears them. See [Remembering people you send to](#remembering-people-you-send-to).
- **Read messages as plain text** — when on, display all messages as plain text instead of HTML
- **Show pictures included in messages** — on by default. Shows pictures that travel with a message; nothing is fetched from the sender.
- **Load pictures from the web automatically** — off by default. Loads the pictures a message links to on the web in every message, rather than only when you choose **Load Pictures**. See [Pictures](#pictures).
- **Saving Messages** — the **Save format** and **Save folder** that **Save** (Ctrl+S) uses. **Choose Folder…** picks the folder and **Use Documents** goes back to your Documents folder. See [Saving and Printing Messages](#saving-and-printing-messages).
- **Notifications** — two checkboxes:
  - **Show a notification when new mail arrives** — enable Windows notifications for new mail in inboxes (requires Windows 10 1809 or later)
  - **Keep running in the notification area when I close the window** — closing the main window hides QuickMail to the tray instead of exiting

#### Language

QuickMail can be shown in English or Dutch. With **Same as Windows**, it uses Dutch when Windows is in Dutch, and English for every other Windows language. To choose for yourself, pick a language in the **Language** box, select **Save**, then choose **File → Exit** and start QuickMail again. Each language is listed by its own name, so you can find it whichever language QuickMail is in.

Some text doesn't follow this setting:

- Text that hasn't been translated yet is in English.
- The buttons in message boxes, such as Yes and No, are in the Windows language.
- Dates, including the names of days and months in them, follow the Windows regional format.
- Your own folders, and all Microsoft 365 folders, keep the names they have on the server. In other accounts, standard folders such as Inbox and Sent are usually shown in QuickMail's language.

The lines QuickMail adds above the original message in a reply or a forward follow this setting, and are in English until they are translated. "Re:" and "Fwd:" are the same in every language.

A message you send as Markdown or HTML is marked as being in the language you choose here, or in the Windows language with **Same as Windows**. A recipient's screen reader can use that to choose a voice.

### Accounts

Accounts are not part of Settings — they have a window of their own. Open **File → Manage Accounts…** to add, edit, test, or remove one. See [Accounts](#accounts).

### Advanced

**Screen Reader Typing**

- **NVDA Typing Fix** — off by default. Turn it on if you use NVDA's typed-word echo: NVDA then speaks each word as you press the space bar in any text field, such as the message body, To, Cc, Bcc and Subject. Without it, the space bar doesn't reach NVDA as a typed character, so NVDA says nothing and then speaks all the words run together at the next punctuation mark. With it on, typed-character echo may no longer speak the space bar. Takes effect as soon as you select **Save**, including in windows that are already open.

**Account Sign-In**

- **Sign in with Google for Gmail accounts** — off by default. Google no longer authorizes QuickMail for new accounts, so Gmail normally uses an app password. Turn this on only if your Google authorization predates that change; it adds a **Gmail (sign in with Google)** provider and a Google choice under **Authentication** in the account dialogs. Takes effect the next time QuickMail starts. Gmail accounts already using Google sign-in keep working whether this is on or off. See [Gmail (Google Account)](#gmail-google-account).

**Account Types**

- **Offer POP3 when adding an account** — off by default. Adds **POP3/SMTP** to the **Connection method** list under **Advanced settings** in the account dialogs, for mail services that offer no IMAP. Takes effect the next time QuickMail starts. POP3 downloads each message to this computer and keeps it there, in QuickMail's own Inbox, Sent, Drafts and Trash, so the local copy is the only copy once a message leaves the server — read [POP3 accounts](#pop3-accounts) before turning it on. Accounts already using POP3 keep working whether this is on or off.

**QuickMail Logging**

- **Enable logging** — when checked, QuickMail writes activity to `quickmail.log` in your profile directory (usually `%APPDATA%\QuickMail`). Uncheck to stop writing the log file. Changes take effect when you select **Save**.
- **Delete QuickMail logs** — deletes QuickMail's diagnostic files immediately after confirmation: the application log (`quickmail.log`), the connection diagnostics log (`connection.log`), and any screenshots saved by the debug capture option below. If logging or connection diagnostics are still on, new files are created the next time something is recorded.

> **Note:** If QuickMail was launched with the `/debug` flag, logging always runs regardless of the Enable logging setting. The `/debug` flag is intended for diagnosing problems and overrides this preference so that nothing is missed.

**Log Format**

Controls the order of timestamp and message text in each log line. **Action first** (default) places the message before the timestamp, which is easier to scan since the log is already in chronological order. **Time first** uses the original format with the timestamp at the start of each line.

**Connection Diagnostics**

- **Record connection diagnostics** — off by default. Records how QuickMail connects to your mail servers and adds **Connection Diagnostics** to the **Help** menu. Takes effect as soon as you select **Save**, with no restart. See [Connection Diagnostics](#connection-diagnostics).

**Diagnostics (debug)**

- **Capture screenshots of new windows** — off by default, and a developer aid rather than an everyday setting. It saves a picture of each window as you open it, so someone reviewing how QuickMail looks has something to look at. It lasts for the current session only — QuickMail turns it back off when it closes — and every window's title bar says so while it is on. The images stay on your computer and are removed by **Delete QuickMail logs**.

### Keyboard Shortcuts Tab

Arrow to a command, press **Enter** (or **Set Shortcut…**) and press the keys you want; **Delete** (or **Restore Default**) puts back the command's own key. Your keys are kept in `hotkeys.json` in QuickMail's data folder. See [Keyboard Customization](#keyboard-customization).

### Windowing

- **Message Open Mode** — **Reading pane** (the default), **Tab**, or **Window**: where a message opens when you press **Enter**. **Ctrl+Enter** always opens a new window.

### Appearance

Choose how QuickMail looks and adjust it to your vision needs.

**Theme** — the color scheme for the whole app:

- **System** (default) — follows the Windows light or dark setting automatically.
- **Parchment** — the standard light look: warm off-whites with a muted steel-blue accent.
- **Parchment Dark** — the dark counterpart.
- **Ember**, **Fjord**, **Heather** — warm, cool, and muted variations on the light look.
- Any theme you created or imported in the Theme Manager also appears here.

Theme changes apply immediately — no restart. Open messages re-render in the new colors.

**Font** — override the app font. **(Theme default)** uses the theme's own font.

**Text size** — a dropdown with fixed stops at 100%, 110%, 125%, 150%, 175%, and 200%, independent of Windows display scaling.

**Message List Density** — **Comfortable** (the default) or **Compact**, changing how much space each message row takes. The same choice is on the **View** menu under **Density**; see [Message List Density](#message-list-density). It changes spacing only, never what a row says.

**Vision settings:**

- **Always underline links** — underlines every link in message content, even when the sender removed the underline.
- **Thicker keyboard focus indicators** — doubles the width of the keyboard focus ring.
- **Apply theme colors to message content** — overrides the colors and fonts chosen by a message's sender with your theme's colors. Turn on when messages arrive with hard-to-read colors; turn off to see messages as their senders designed them.

**Windows High Contrast:** when High Contrast is on, QuickMail steps aside entirely — every color comes from your Windows High Contrast palette, and QuickMail's own styling is withdrawn. Your theme choice is remembered and returns when High Contrast is turned off. Font and text-size settings continue to apply.

See [Themes](#themes) for the Theme Manager and a description of each built-in theme.

### Screen Reader Announcements

Control which categories of announcements QuickMail makes:

| Setting | What it controls |
|---------|-----------------|
| Custom Announcements | Master on/off for all programmatic announcements |
| Announce hints and instructions | Instructional tips ("Ctrl+Tab for next tab") |
| Announce loading and sync status | Background progress (sync, loading, connection state) |
| Announce action results | Action outcomes (messages copied, addresses saved, flag changes) |
| Announce delete, archive and move actions | Delete, archive and move outcomes that are worth saying: a count when you acted on several at once ("3 messages deleted"), and "Folder is now empty". Deleting, archiving or moving a single message says nothing either way — the row is gone and the next one is read, so there is nothing left to tell you. Failures are announced as results, so they are heard even with this turned off, as long as **Announce action results** is on |
| Announce formatting while navigating in HTML compose | Block type announced when caret enters a new paragraph type in HTML compose |
| Announce spelling errors when typing | Misspellings called out as you type them |
| Announce spelling errors while navigating | Misspellings called out as you move the cursor through the message |
| Announce spelling suggestions | Suggestions included when a misspelling is announced |
| Spelling Suggestions Verbosity | Numbers with suggestions (default) or just suggestions |
| Show field labels in the contact list | When on, address-book rows speak field names ("Name … email … account …"); when off, they speak concise field data only |
| Show field labels in the calendar event list | When on, calendar rows speak field names ("Subject … when … location …") |
| Show field labels in the rules list | When on, rules-list rows speak field names ("Rule … runs … status …") |

All settings default to on except the three **Show field labels** switches and **Announce spelling errors when typing**, which are off. **Spelling Suggestions Verbosity** defaults to **Numbers with suggestions**. Turn off **Custom Announcements** to silence everything at once; turn it back on to restore your individual preferences.

**Message list rows are set elsewhere.** What each row in a message list says, in what order, and whether those pieces are labelled, is set in **View → Message List Fields…** rather than here. See [Message List Fields](#message-list-fields).

---

## Themes

QuickMail's color scheme is controlled through **Settings → Appearance** (see [Settings](#settings)) and managed in more detail through the **Theme Manager**.

### Theme Manager

Choose **Manage Themes…** from the **View** menu, or open the Command Palette (**Ctrl+Shift+P**) and choose **Manage Themes**. The Theme Manager is a separate, non-blocking window, so you can leave it open while you try a theme against real messages. From the theme list, press Tab to reach the actions:

- **Apply** — switch to the selected theme immediately.
- **Duplicate** — copy a theme as a starting point for your own. A name field appears with a suggested name.
- **Rename** / **Delete** — for your own themes (built-ins cannot be changed or deleted).
- **Export…** — save a theme as a `.quickmailtheme` file to share or move to another machine.
- **Import…** — load a `.quickmailtheme` file. If a theme file has a problem, QuickMail tells you exactly what is wrong (for example, which color value is not a valid hex color).
- **Open themes folder** — opens the folder where your themes are stored, for hand-editing.

Below the theme list and actions, a read-only **Theme description** box always shows a plain-language account of the currently selected theme — its overall look, its fonts, and every individual color together with where in the app that color is used. This box is there so you can understand and compare themes by ear or by reading, without needing to see the colors. See [Built-in Themes](#built-in-themes) below for the description of each theme that ships with QuickMail.

The Command Palette also offers **Next Theme** and **Previous Theme** to cycle through themes, and a **Theme: [name]** command for each theme. None of these have a default keyboard shortcut — assign one in **File → Settings → Keyboard Shortcuts** if you want direct access.

**Editing a theme by hand:** a theme is a plain, documented JSON text file. Duplicate a built-in theme, choose **Open themes folder**, and edit the copy in any text editor. Colors are hex values like `#3D5A80`; any color you leave out is filled in from the built-in Light or Dark theme (whichever the file's `base` names). A typical minimal theme:

```json
{
  "formatVersion": 1,
  "id": "my-theme",
  "name": "My Theme",
  "base": "light",
  "colors": {
    "accent": "#8F4531",
    "windowBackground": "#FBF7F2"
  },
  "typography": { "fontFamily": "Segoe UI", "baseFontSize": 13 }
}
```

The full color token list: `windowBackground`, `surfaceBackground`, `chromeBackground`, `inputBackground`, `border`, `borderSubtle`, `inputBorder`, `textPrimary`, `textSecondary`, `textDisabled`, `textOnAccent`, `accent`, `accentSubtle`, `hyperlink`, `selectionBackground`, `selectionText`, `selectionInactive`, `focusIndicator`, `error`, `errorBackground`, `warning`, `warningBackground`, `success`, `successBackground`, `info`, `infoBackground`. Edits take effect the next time the theme is applied (reopen the Theme Manager and choose Apply, or restart).

### Built-in Themes

QuickMail ships with six themes. **System** follows Windows; the other five are always available regardless of your Windows setting. Each description below is a shorter version of what the Theme Manager's **Theme description** box reads for that theme — open the Theme Manager and select a theme to hear or read the full breakdown, including every individual color and exactly where it is used (message list, links, selection, focus outline, error/warning/success text, and so on).

**System** — follows the Windows light or dark setting. Whichever it resolves to today, it currently displays the same colors as Parchment (below): an off-white background, very dark cool-gray text, and a dark muted-blue accent.

In every theme, the selected item in a list or tree is a solid band of the theme's accent color with white text, so the current message is unmistakable; supporting text (previews, timestamps, unread counts) is a step lighter than body text but kept clearly readable; and a thin divider separates message rows.

**Parchment** (light, default) — an off-white background (Snow) with very dark cool-gray text and a dark muted-blue accent (Dark Slate Blue) used for buttons, the unread marker, and the selected item. Panels and toolbars use warm off-white tones (White Smoke, Linen); links are medium blue. This is QuickMail's standard light look.

**Parchment Dark** — the dark counterpart to Parchment: a very dark gray background with light gray text and a light muted-blue accent. The selected item is a medium-blue band with white text. Panels and toolbars use slightly lighter dark-gray tones for depth; links are light blue. Status colors (error, warning, success, information) are lightened versions of Parchment's, chosen for contrast against the dark background.

**Ember** — a warm light theme: a warm off-white background (Floral White) with very dark cool-gray text and a dark red accent (Sienna) in place of Parchment's blue. The selected item is a terracotta band with white text. Links remain medium blue for consistency across themes.

**Fjord** — a cool light theme: an off-white background with a faint cool cast (Ghost White) and a dark muted-cyan accent (Dark Slate Gray) in place of Parchment's blue. The selected item is a dark teal band with white text.

**Heather** — a muted light theme: an off-white background (Ghost White) with a cool gray accent (Dim Gray) instead of a saturated color. The selected item is a plum-gray band with white text. This is the most subdued of the built-in themes.

The four light themes are close cousins. Ember, Fjord, and Heather each change only four colors from Parchment: the main window background tint, the accent color, the soft accent-fill color, and the selection color (which matches the accent, so selection is where each theme's personality shows most). Everything else — panels and toolbars, borders, body and secondary text, the medium-blue hyperlink color, the focus outline, and the four status colors (error, warning, success, information) — is inherited unchanged from Parchment. Parchment Dark is the only theme with a fully dark palette.

---

## Message List Fields

Each row in a message list is spoken as a single line — sender, subject, date, and so on. **View → Message List Fields…** lets you decide which of those pieces are spoken and in what order. It is also in the command palette as **Message List Fields…**. It has no keyboard shortcut of its own; assign one in **File → Settings → Keyboard Shortcuts** if you want one.

Open it and you get a list of every available field, each one a real check box. Check a field to have it spoken, uncheck it to leave it out, and move it to change where it falls in the line.

| Key | Action |
|-----|--------|
| `Up` / `Down` | Move between fields; stops at the first and last one |
| `Space` | Turn the focused field on or off |
| `Alt+Up` / `Alt+Down` | Move the focused field earlier or later in the spoken order |
| `Home` / `End` | First / last field |
| *a letter* | Jump to the next field starting with that letter; press again to reach the next match |
| `F6` / `Shift+F6` | Cycle: Row type, Fields, Field options, Spoken preview, buttons |
| `Ctrl+Shift+P` | This window's own command palette |
| `Escape` | Close |

**Move Up**, **Move Down**, **Reset to Defaults**, and **Close** are buttons as well. Moving a field says where it landed — "Moved down. Position 4 of 13." — and adds "Not spoken" when the field you moved is switched off, so a move that changes nothing you can hear says so.

The **Spoken preview** box at the bottom shows the message you had selected when you opened the window, read exactly as the list would read it, updating as you go.

There is no OK or Cancel — changes save as you make them, and take effect immediately. The window is modeless, so you can leave it open, arrow through the message list behind it, and hear the result.

### Row types

The **Row type** list at the top chooses which kind of row you are editing. Each keeps its own arrangement:

- **Messages** — individual messages, in the flat list and inside all three group trees.
- **Conversation groups** — the top-level rows in the Conversations view.
- **Sender and recipient groups** — the top-level rows in the From and To views.

### Fields for messages

| Field | Speaks |
|-------|--------|
| Flag | The flag's name, when the message is flagged |
| Status (combined) | One word: "replied", "forwarded", "unread", or "read" |
| Attachments | "attachments" |
| From | The sender's name, or their address when they have no name. The address itself is in the opened message and in Properties (**Alt+Enter**) |
| Subject, Preview, Date, To | The field's text |
| Source folder | Where the message lives — only in aggregate views such as All Archive, where it is account-qualified when the view spans accounts |
| Unread, Replied, Forwarded | Each state on its own, so you can arrange them separately |
| Mailing list | "mailing list" |

### Fields for group rows

**Conversation groups** offer Subject, Message count, Sender, Flag, Has unread, Preview, Date, Unread count, and Unread of total. **Sender and recipient groups** offer Sender, Message count, Flag, Has unread, Preview, Date, Newest subject, Unread count, and Unread of total. A message count is spoken as "1 message" or "3 messages".

**Has unread** only tells you that at least one message in the group is unread. To hear how many, turn on **Unread count**, which says "2 unread", or **Unread of total**, which says "2 of 5 unread". Both say nothing when every message in the group has been read, and both are off to begin with. You will usually want only one of the three on. The window points out when two of them would say the same thing twice. Unread of total already includes the number of messages, so with it on you may want **Message count** off. A field you turn on is spoken where it sits in the list, and these two start at the end; use **Move Up** to hear the count sooner.

### Speaking a state only when it applies

Fields such as **Unread**, **Replied**, and **Attachments** are states rather than text, so selecting one offers a choice:

- **Speak only when true** — say "unread" on unread messages and nothing at all on read ones.
- **Always speak** — say "unread" or "read", whichever applies.

This is how you get "tell me about unread but never say read": turn **Status (combined)** off, turn **Unread** on, and leave it on *Speak only when true*. Fields with no meaningful opposite — Attachments, for example — stay silent when false in either mode.

**Status (combined) and the separate states overlap.** Both say the word "unread", so turning on Unread while Status (combined) is still on says it twice. Whenever that would happen, the **About this field** note in the options pane says so and tells you which one to turn off. The note is a focusable box, so it is reachable from the keyboard rather than being text only a sighted user would notice.

### Choosing the word a field says

Select a field, then use **Spoken as** in the options pane (Alt+K) to change the word it says. The box shows the word in use, and the preview, and the rows behind the window, change as you type.

| Field | What Spoken as changes | Leave it empty and… |
|-------|------------------------|---------------------|
| A state, such as Unread or Replied | the word said when it applies | nothing is said for it |
| Message count | the word after the number ("3 messages") | just the number is said |
| Unread count, Unread of total | the word at the end ("2 unread", "2 of 5 unread") | "2", or "2 of 5" |
| A text field, such as From or Subject | its label, said only while **Speak field labels** is on | that field has no label |

A state set to **Always speak** also has **When off, spoken as** (Alt+E), the word said when it doesn't apply ("read", "not replied"). Once you change Message count's word, it is used for one message and for many alike. **Default word** (Alt+W) puts the shipped word back.

For example, to hear a conversation as "6 of 12 Budget review", with nothing unread just "12 Budget review": turn on **Unread count** and set it to "of", put it just before **Message count**, empty Message count's box, and choose **Space** under **Between fields**.

### Field labels

**Speak field labels** prefixes each text field with its name, so a row reads "From: Chris Lee. Subject: Budget review." rather than "Chris Lee. Budget review." It applies to all three row types. States and counts are never labelled, since "unread" and "3 messages" already say what they are.

### Between fields

**Between fields** chooses what separates the fields of a row:

- **Period** (the default): "Chris Lee. Budget review. 2:14 PM."
- **Comma**: "Chris Lee, Budget review, 2:14 PM"
- **Space**: "Chris Lee Budget review 2:14 PM"

If you listen at a slow rate, you may prefer a comma or a space between fields; how long each one pauses depends on your screen reader's settings. Only **Period** also ends the row with a period. Punctuation inside a field, such as the sentences of a preview, is never changed, and with **Comma** a field that already ends in punctuation (a preview ending "today." or a subject ending "?") is followed by a space rather than a second mark. The choice applies to all three row types.

You can also make this choice from the window's command palette (Ctrl+Shift+P): **Separate Fields with a Period**, **with a Comma**, or **with a Space**.

### Starting over

**Reset to Defaults** restores the shipped arrangement for the row type you are currently editing, words included, leaving the other two alone. It does not change **Speak field labels** or **Between fields**, which apply to every row type.

Until you change anything, rows read the way they always have. Empty fields are skipped rather than leaving a gap, so a message with no preview or no subject reads without a pause where it would have been.

This window replaces the old **Announce flag status** checkbox in Settings — the flag is now the **Flag** field here, which you can turn off, or move anywhere in the line. If you had that checkbox turned off, the Flag field starts out turned off to match; from then on this window owns the choice.

---

## Screen Reader Announcements

QuickMail uses UIA Notification events (the correct API for desktop screen readers on Windows 10 and later) rather than ARIA live regions, which only work in web browsers.

Every announcement is optional and controlled by the settings above. No custom screen reader scripting is required; the app works out of the box with any screen reader.

---

## Keyboard Shortcuts

### Main Window

| Shortcut | Action |
|----------|--------|
| `F6` / `Shift+F6` | Cycle panes forward / backward |
| `Ctrl+1` | Focus account list |
| `Ctrl+2` or `Ctrl+Y` | Focus folder tree |
| `Ctrl+3` | Focus message list |
| `Ctrl+4` | Focus the open message |
| `Ctrl+9` | Focus status bar |
| `Ctrl+Shift+P` | Command palette |
| `Ctrl+/` | Advanced search |
| `Ctrl+N` | New message |
| `Ctrl+Enter` | Open the selected message in a new window |
| `Ctrl+R` | Reply |
| `Ctrl+Shift+R` | Reply All |
| `Ctrl+Shift+F` | Forward |
| `Delete` | Delete |
| `Ctrl+Shift+M` | Move to Archive (the account's Archive folder) |
| `Ctrl+Q` | Mark as Read |
| `Ctrl+U` | Mark as Unread |
| `Ctrl+S` | Save the selected messages (default format and folder) |
| `F12` | Save As |
| `Ctrl+P` | Print |
| `Ctrl+A` | Select all messages (message list) |
| `Shift+Up` / `Shift+Down` | Extend the selection |
| `Ctrl+Shift+Home` / `Ctrl+Shift+End` | Extend the selection to the first / last message |
| `Ctrl+C` / `Ctrl+X` / `Ctrl+V` | Copy, cut, and paste messages |
| `Alt+Enter` | Message properties |
| `F5` | Refresh |
| `F9` | Send and Receive (send the Outbox, then check every Inbox) |
| `Ctrl+Shift+E` | Empty Trash |
| `Ctrl+Shift+W` | Watch / unwatch the selected message's conversation |
| `K` | Toggle flag |
| `Ctrl+Shift+K` | Pick flag |
| `Ctrl+Shift+S` | Search messages |
| `Ctrl+Shift+Y` | Search folders |
| `Ctrl+Shift+I` | Go to Startup Folder |
| `Ctrl+Shift+V` | View menu |
| `Ctrl+Shift+H` | Toggle Plain Text View |
| `Ctrl+Shift+U` | Load Pictures (from the web, for the open message) |
| `Ctrl+Shift+G` | Grab Addresses from Message |
| `Ctrl+Shift+B` | Address Book |
| `Ctrl+Shift+L` | Rules Manager |
| `Ctrl+,` | Settings |
| `F1` | User Guide |
| `Alt+Down` | Next unread message |
| `Alt+Up` | Previous unread message |
| `Ctrl+D` | Add the folder to Favorites, or remove it |
| `Alt+Up` / `Alt+Down` | Move the selected account, section or favorite (folder tree or Accounts list) |
| `Alt+Home` / `Alt+End` | Move it to the start / end |
| `Shift+,` | First message in group |
| `Shift+.` | Last message in group |
| `Escape` | Close the open message (from the message, its header fields or its attachments); clear the search (from the search box); go back to where you were (from the toolbar); otherwise, close search results or contact mail results |

**Move to Folder…** and **Copy to Folder…** are available from the context menu (Shift+F10) or the command palette; they have no default keyboard shortcut. **Manage Themes**, **Next Theme**, **Previous Theme**, **Message List Fields…**, **Density: Comfortable**, **Density: Compact**, **Manage Flags…**, **Expand Folder**, **Collapse Folder**, **Expand All Folders**, **Collapse All Folders**, and **Report a Bug** likewise have no default key — reach them from the menus or the command palette, or assign a shortcut yourself in File → Settings → Keyboard Shortcuts.

`Ctrl+1` to `Ctrl+4` and `Ctrl+9` go to the same pane in every **Message Open Mode**, with tabs open or not. When a message fills its tab, `Ctrl+3` shows the message list and leaves the tab open. `Ctrl+Alt+1`, `Ctrl+Alt+2`, and `Ctrl+Alt+3` go to the account list, folder tree, and message list too. `Ctrl+0` moves to the toolbar.

**Calendar** (`Ctrl+Shift+C` to open): `A`/`D`/`W`/`M` switch views, `T` goes to today, `Ctrl+Left`/`Ctrl+Right` move between periods, `Ctrl+G` goes to a date, `N`/`E`/`Delete` create/edit/delete appointments, and `Ctrl+Shift+S` searches. See the [Calendar](#calendar) section for the full list.

### Tabs

| Shortcut | Action |
|----------|--------|
| `Ctrl+Tab` | Next tab |
| `Ctrl+Shift+Tab` | Previous tab |
| `Ctrl+W` or `Ctrl+F4` | Close tab |
| `Ctrl+Shift+`` ` | Tab list |

### Compose Window

| Shortcut | Action |
|----------|--------|
| `Alt+U` | Focus Subject field |
| `Alt+M` | Focus From account |
| `Alt+Y` | Focus message body |
| `Alt+S` or `Ctrl+Enter` | Send |
| `Ctrl+S` | Save draft |
| `Ctrl+N` | Start another new message |
| `Ctrl+Shift+B` | Address Book (add to To, Cc, Bcc) |
| `Ctrl+Shift+1/2/3` | Switch to Plain Text / Markdown / HTML mode |
| `Ctrl+Down` / `Ctrl+Up` | Next paragraph / start of this or the previous paragraph, in the message body. A paragraph is a line ended by Enter; an empty line counts as one |
| `F7` | Check Spelling (full dialog) |
| `Ctrl+F7` / `Ctrl+Shift+F7` | Next / previous misspelling (inline) |
| `Alt+F7` | Repeat the spelling announcement |
| `Alt+1` / `Alt+2` / `Alt+3` | Accept first / second / third spelling suggestion |
| `F8` | Open preview (Markdown and HTML) |
| `Ctrl+B` | Bold |
| `Ctrl+I` | Italic |
| `Ctrl+U` | Underline |
| `Ctrl+Shift+X` | Strikethrough |
| `Ctrl+Alt+0` | Normal text |
| `Ctrl+Alt+1` to `Ctrl+Alt+6` | Heading 1 to 6 |
| `Ctrl+Shift+9` | Quote |
| `Ctrl+Shift+L` | Bullet list |
| `Ctrl+Shift+N` | Numbered list |
| `Ctrl+K` / `Ctrl+L` | Insert link (`Ctrl+K` in the message body) |
| `Ctrl+Shift+I` | Insert image |
| `Alt+Enter` | Image properties (on a picture) |
| `Ctrl+Space` | Clear formatting |
| `Ctrl+T` | Announce formatting at cursor |
| `Ctrl+Shift+T` | Show formatting in browsable list |
| `Ctrl+Shift+A` | Add attachment |
| `Alt+A` | Focus attachment list |
| `Ctrl+K` | Check addresses (outside the message body) |
| `Ctrl+Shift+P` | Command palette |
| `Escape` | Close window (when no menu or dropdown is open) |

**Insert Template…** and **Save as Template** are available from the command palette; they have no default keyboard shortcut.
