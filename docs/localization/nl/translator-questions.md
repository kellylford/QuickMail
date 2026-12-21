# QuickMail Dutch: questions for the translator

> **Answered (2026-12-21).** The translator answered these on #1288 and filled in every missing
> string. Their answers are applied in `Strings.nl.resx`, and section 8 is resolved: nothing is
> set aside now. This file is kept as a record.

Your Dutch translation is now built into a preview version of QuickMail, PR #1345. Strings were taken only from your files. Nothing was translated by machine. A string you haven't translated yet shows in English.

Thank you for the translation. The questions below are the places where we need a choice from you before more of it can be used.

## 1. Access keys still to choose

An access key is the underlined letter you press with Alt, or on its own in an open menu. When the English has one, the Dutch needs one too. We didn't want to guess, so the strings below stay in English until you pick a letter.

For each string, please give the letter, for example "Accountnaam:, toegangstoets N". Within one window or menu, each letter can be used only once. On a Settings tab, the Save and Cancel buttons count as part of every tab. The tab names have no access key; you move between tabs with Ctrl+Tab.

A control's screen reader name has to be in the same language as its visible label. So when a label stays in English, its name stays in English too, even where your files translate the name. Once you choose a letter, both switch to Dutch together.

The Dutch shown here is your own proposal from the files.

### Add Account window
- Provider: → Provider:
- Email address: → E-mailadres:
- Password: → Wachtwoord:
- Account name: → Accountnaam:
- Sender display name: → Weergavenaam afzender:
- Sync contacts from this account → Contactpersonen van dit account synchroniseren
- Sync calendar from this account → Agenda van dit account synchroniseren
- Advanced settings → Geavanceerde instellingen
- Connection method: → Verbindingsmethode:
- Login username: → Gebruikersnaam voor aanmelden:
- IMAP host: → IMAP-server:
- POP3 host: → POP3-server:
  - Only one of the IMAP and POP3 host boxes is shown at a time, so they may share a letter.
- Use SSL (port 993) and Use SSL (port 995) → SSL gebruiken (poort 993 / 995)
  - These two are also never shown together.
- Keep mail on the server after downloading → E-mail na downloaden op de server laten staan
- SMTP host: → SMTP-server:
- SMTP port: → SMTP-poort:
- Implicit SSL on connect (port 465; uncheck for STARTTLS on port 587) → Direct SSL bij verbinden (poort 465; uitvinken voor STARTTLS op poort 587)
  - The English uses the 4 of 465 as its key.
- Accept invalid certificates → Ongeldige certificaten accepteren
- Signature (plain text, appended to new messages): → Handtekening (platte tekst, onder nieuwe berichten):
- Sign in with Microsoft… and Sign in with Google… → Aanmelden met Microsoft… / Aanmelden met Google…
  - Never shown together.

### Main window: calendar toolbar
These buttons share letters with each other: Agenda, Dag, Week, Maand, Naar datum gaan, Nieuw, Bewerken, Verwijderen.
- Go To Date… → Naar datum gaan…
- New → Nieuw
- Edit → Bewerken

### Main window: menu on an account (Shift+F10 on an account)
- Delete Account → Account verwijderen
- Account Settings… → Accountinstellingen…
- Move Up, Move Down, Move to Start, Move to End → Omhoog, Omlaag, Naar begin, Naar einde
  - The same four items are also in the Reorder submenu on folders and calendars.

### Main window: menu on a calendar
- Clear Default Calendar → Standaardagenda wissen

### Main window: menus on a message, conversation, sender group or recipient group
- Save All Attachments… → Alle bijlagen opslaan…
- Flags → Vlaggen

### Main window: menu on a folder
- Set as Startup Folder → Instellen als startmap
- Clear Startup Folder → Startmap wissen
- Delete Folder → Map verwijderen

### Main window: View > Sync Range
- Last 1 Year → Afgelopen jaar
  - Your proposed letter was "1", but "Afgelopen jaar" has no 1. Which letter should it be?

### Main window: menu on an attachment in the reading pane
- Save… → Opslaan…
- Save All… → Alles opslaan…
- Open → Openen
- Copy → Kopiëren
- Copy All → Alles kopiëren

You chose letters for this menu in the message window: O, A, P, K and L. Can the main window use the same letters?

### Main window: other
- Delete View → Weergave verwijderen
- Manage Flags… → Vlaggen beheren…

### Settings, General tab
- Message List → Berichtenlijst
- Preview lines: → Voorbeeldregels:
- Read messages as plain text → Berichten lezen als platte tekst
- View → Beeld
- Remember view settings for each folder → Weergave per map onthouden
- Sync → Synchronisatie
- Sync range: → Synchronisatieperiode:
- Initial fetch count: → Aantal berichten bij eerste keer ophalen:
- Check for new mail every: → Elke zoveel tijd op nieuwe e-mail controleren:
- Download messages for offline reading: → Berichten downloaden om offline te lezen:
- Include other folders, not just the Inbox → Ook andere mappen, niet alleen Postvak IN
- Mail Actions → E-mailacties
- Confirm before emptying trash → Bevestiging vragen voor het legen van de prullenbak
- Save format: → Indeling:
- Notifications → Meldingen
- Show a notification when new mail arrives → Melding tonen bij nieuwe e-mail
- Show a notification when a watched conversation gets a reply → Melding tonen als een gevolgd gesprek een antwoord krijgt
- Keep running in the notification area when I close the window → In het systeemvak blijven draaien als ik het venster sluit
- Desktop Shortcut → Snelkoppeling op het bureaublad
- Keep a QuickMail shortcut on the desktop → Snelkoppeling naar QuickMail op het bureaublad houden
- Composing → Opstellen
- Confirm before sending a message → Bevestiging vragen voor het verzenden van een bericht
- Automatically save drafts while composing → Concepten automatisch opslaan tijdens het schrijven
- Auto-save interval: → Automatisch opslaan elke:
- Default compose mode: → Standaard schrijfmodus:
- Check spelling as I type → Spelling controleren terwijl ik typ
- Screen Reader Announcements → Schermlezermeldingen
- Enable custom announcements → Eigen meldingen van QuickMail inschakelen
- Announce hints and instructions → Tips en instructies melden
- Announce loading and sync status → Laad- en synchronisatiestatus melden
- Announce action results → Resultaten van acties melden
- Announce delete, archive and move actions → Verwijderen, archiveren en verplaatsen melden
- Announce spelling errors when typing → Spelfouten melden tijdens het typen
- Announce spelling errors while navigating → Spelfouten melden tijdens het navigeren
- Announce spelling suggestions → Spellingsuggesties melden
- Numbers with suggestions → Suggesties met nummers
- Just suggestions → Alleen suggesties
- Announce formatting while navigating in HTML compose → Opmaak melden tijdens het navigeren in een HTML-bericht
- Show field labels in the contact list → Veldnamen tonen in de lijst met contactpersonen
- Show field labels in the calendar event list → Veldnamen tonen in de lijst met afspraken
- Show field labels in the rules list → Veldnamen tonen in de lijst met regels
- Remind me before appointments → Herinnering voor afspraken
- Language: → (not in your files yet)
  - This is new since your files were written. The English uses G.

### Settings, Advanced tab
- Updates → Updates
- Download and install updates automatically → Updates automatisch downloaden en installeren
- Show a message after an update has been installed → Bericht tonen nadat een update is geïnstalleerd
- NVDA Typing Fix → NVDA-typoplossing
- Account Sign-In → Aanmelden bij accounts
- Sign in with Google for Gmail accounts → Aanmelden met Google voor Gmail-accounts
- Account Types → Soorten accounts
- Offer POP3 when adding an account → POP3 aanbieden bij het toevoegen van een account
- Moving Settings Between Computers → Instellingen naar een andere computer
- Allow exporting and importing settings → Exporteren en importeren van instellingen toestaan
- QuickMail Logging → Logboek van QuickMail
- Enable logging → Logboek bijhouden
- Delete QuickMail logs → Logboeken van QuickMail verwijderen
- Connection Diagnostics → Verbindingsdiagnose
- Record connection diagnostics → Verbindingsdiagnose vastleggen
- Log Format → Opmaak van het logboek
- Action first (recommended) → Actie eerst (aanbevolen)
- Time first → Tijd eerst
- Diagnostics (debug) → Diagnose (foutopsporing)
- Capture screenshots of new windows → Schermafbeeldingen maken van nieuwe vensters
- Open screenshots folder → Map met schermafbeeldingen openen

### Settings, Startup tab
- Startup Folder → Startmap
- Opens in: → Opent in:
- Choose… → Kiezen…
- Clear → Wissen
- Startup Sync → Synchroniseren bij opstarten
- Just my startup folder (recommended) → Alleen mijn startmap (aanbevolen)
- Every account's inbox → Postvak IN van elk account
- Every folder → Alle mappen
- Windows Sign-In → Aanmelden bij Windows
- Start QuickMail automatically when I sign in to Windows → QuickMail automatisch starten als ik me aanmeld bij Windows
- Start minimized → Geminimaliseerd starten

### Settings, Windowing tab
- Message Open Mode → Berichten openen in
- Reading pane (default) → Leesvenster (standaard)
- Tab → Tabblad
- Window → Venster

### Settings, Sounds tab
- Play sounds for mail events → Geluiden afspelen bij e-mailgebeurtenissen
- Mute all sounds → Alle geluiden dempen
- Volume: → Volume:
- Sound scheme: → Geluidsschema:
- New scheme…, Copy scheme…, Delete scheme…, Reset scheme…, Export scheme…, Browse schemes… → Nieuw schema…, Schema kopiëren…, Schema verwijderen…, Schema herstellen…, Schema exporteren…, Schema's bekijken…
- Sound events: → Geluidsgebeurtenissen:
- Sound for this event: → Geluid bij deze gebeurtenis:
- Preview → Beluisteren
- Choose File… → Bestand kiezen…
- Remove file… → Bestand verwijderen…

### Settings, Appearance tab
- Theme (the group) and Theme: (the box) → Thema / Thema:
- Text → Tekst
- Font: → Lettertype:
- Text size: → Tekstgrootte:
- Message List Density → Dichtheid van de berichtenlijst
- Vision → Zicht
- Always underline links → Koppelingen altijd onderstrepen
- Thicker keyboard focus indicators → Dikkere focusaanduiding voor het toetsenbord
- Apply theme colors to message content → Themakleuren toepassen op de inhoud van berichten

### Screen reader names still to translate
These names have no Dutch in your files. Each one keeps its visible label in English too, so the label and the name stay in the same language.

- "General settings", "Startup settings", "Windowing settings", "Screen reader typing settings": the Settings tabs and group. Because of these, the tabs Algemeen, Opstarten and Vensters, and the group Typen met een schermlezer, show in English for now.
- "Move Sender Group to Folder" and "Copy Sender Group to Folder": because of these, Naar map verplaatsen… and Naar map kopiëren… show in English in every message menu for now.
- "Import Calendar File": File > Agendabestand importeren (.ics)….
- "Delete message": the Delete button on the toolbar.
- "Manage email accounts": the Accounts button on the toolbar. The Accounts heading above the account list shares its text, so it stays in English too.
- "View User Guide": the User Guide button on the toolbar.
- "Clear search": the Wissen button next to the search box.

## 2. Access keys used twice

Two pairs of Dutch strings use the same letter in one menu, the menu on a message (Shift+F10 in the message list):

- Allen beantwoorden (A) and Opslaan als… (A)
- Doorsturen (D) and Afdrukken… (D)

These letters work in the File and Message menus, but the message menu has all four items. Which letters should these items use there? The letter is the same in every menu an item appears in.

There are also 23 clashes between a Dutch string and one still in English. Most of them go away once the letters in section 1 are chosen. The main patterns:

- **Save and Cancel against labels on each Settings tab:** for example "A_nnuleren" (N) against "_Notifications"; "_Opslaan" (O) against "Keep a QuickMail shortcut _on the desktop".
- **Message, conversation and group menus:** "_Doorsturen" (D) against "_Delete Conversation", "_Delete All from Sender" and "_Delete All to Recipient"; "B_erichten knippen" (E) against "_Expand All Groups" and "_Expand All Conversations".
- **Folder menu:** "_Alle mappen uitvouwen" (A) against "Set as _Archive Folder"; "Map _uitvouwen" (U) against "Use A_utomatic Archive Folder"; "Map _samenvouwen" (S) against "Set as _Startup Folder"; "_Favoriete map" (F) against "Clear Startup _Folder".
- **Add Account:** "_Klaar" (K) against "_Keep mail on the server after downloading".

The full list is in mixed-clashes.txt.

## 3. "Forget People I've Sent To"

Your files give two different wordings:

- Settings, General tab, the button: "Vergeten naar wie ik heb gemaild…" (ui-04, line 105).
- The window that button opens, its title: "Mensen vergeten aan wie ik stuurde" (ui-20, line 158).

Should the button and the window use the same words? If so, which wording?

## 4. "View Properties"

In the command list (ui-06, line 241), "View Properties" is translated "Eigenschappen van weergave". In QuickMail this command shows the properties of the selected item, such as a message or an attachment: "view" is the verb. Could you give a wording such as "Eigenschappen tonen"?

## 5. The same Dutch for different things

In these places, two different things have the same Dutch. Could you give words that tell them apart, or say the same words are fine?

- **"Agenda":** "Calendar" (the calendar itself, in the View menu and the command list) and "Agenda" (one of the calendar's views, beside Day, Week and Month) are both "Agenda".
- **"Weergavemodus":** "Display mode:" on the Settings General tab, View group, and "View mode" in the main window (how the message list is shown) are both "Weergavemodus". They are different settings.
- **"Map:":** "Save folder:" on the Settings General tab, Saving Messages group, is "Map:". On its own, "Map:" doesn't say what the folder is for. Could it be something like "Opslagmap:"?

## 6. Other places to check

**Different Dutch for the same English (8 strings).** The earlier file was used, as your files say. Please confirm, or say which you prefer:

- Mark as Read: "Markeren als gelezen" (ui-06) or "Als gelezen markeren" (ui-19).
- Tutorial complete…: "Rondleiding voltooid…" (ui-13) or "Rondleiding klaar…" (ui-21).
- Tutorial cancelled: "Rondleiding geannuleerd." (ui-13) or "Rondleiding gestopt." (ui-21).
- Choose startup folder: "Startmap kiezen" (ui-05) or "Opstartmap kiezen" (ui-20). The Startup tab elsewhere uses "Startmap".
- Preview on the Sounds tab: "Beluisteren" was used, as your note in ui-05 says.
- Forget People I've Sent To: three strings, see question 3.

**English that changed since your files were written (about 127 strings).** For these, your files have a very close English text that no longer matches exactly, so they stay in English for now. Most are:

- messages where the English now ends with a period, or says "message" and "messages" in two separate strings where your files have one;
- small changes in wording, for example "copied into" where your files say "copied to", or "Messages: all {0} downloaded".

The list is in near-misses.txt. The simplest fix is to check these against the current English when the files are updated, rather than one by one now.

**Shortened lines (33).** Some lines in your files shorten the text, such as `"This will permanently delete {aantal} message / messages ..."`, or give only the changed words for the second plural form. These can't be used as they are. A full sentence for each would let us include them; the list is in truncated-pairs.txt.

**Repeated placeholder name.** "Client-side rules: {aantal} active, {aantal} disabled — Last run: {aantal} matched ({tijd})" uses {aantal} for three different numbers. Could you number them, or give them different names, so we know which is which?

## 7. New strings since your files

The Language setting was added after your files were written, so it has no Dutch yet and shows in English in the Dutch version. Settings, General tab, first group:

- Language (the group name)
- Lan_guage: (the label of the box; G is the access key, and nothing else on the General tab uses G)
- Same as Windows (the first choice in the box)
- QuickMail uses the new language the next time it starts. (the note under the box)

The language names in the box come from Windows' own language data, so they need no translation: in Dutch the box lists "English (Engels)" and "Nederlands".

## 8. Dutch taken out until the rest of its control is translated

A control's visible text, its screen reader name, its help text (the longer description a screen reader reads after it), its tooltip and the heading above it should all be in one language. Where your files had Dutch for one part of a control but not the others, the control spoke one language and showed another. Your Dutch for those parts has been set aside, so each of these controls is wholly English for now. Nothing is lost: the Dutch is below, and it goes back in as soon as the rest of the control has Dutch.

For each control, the strings it still needs come first, then the Dutch that was set aside.

### Main window: sync range (toolbar button, its menu, and View > Sync Range)

The toolbar button is named "Sync range" and shows "Sync: 30 Days" and so on. Pressing it opens a menu of ranges, the same choices as the View menu's Sync Range submenu. All of these are kept in one language together. Still needed:

- Sync: 30 Days
- Sync: 6 Months
- Sync: 1 Year
- Sync: All
- Choose how many days of mail to sync (the button's tooltip, read as help text)
- Last _1 Year (View > Sync Range)
- Last _6 Months (180 Days) (the toolbar button's menu)
- Last _1 Year (365 Days) (the toolbar button's menu)

Set aside:

- Sync range (the button's name, and the name of its menu): Synchronisatieperiode
- Sync: 7 Days (the button's text when 7 days are synced): Synchroniseren: 7 dagen
- S_ync Range (View menu): S_ynchronisatieperiode
- Last _7 Days (both menus): Afgelopen _7 dagen
- Last _30 Days (both menus): Afgelopen _30 dagen
- Last _6 Months (View > Sync Range): Afgelopen _6 maanden
- _All Mail (both menus): _Alle e-mail

### Main window, toolbar: the view mode button

Its name is "View mode"; the text it shows is "View: Messages" and so on. Still needed:

- View: Messages
- View: From
- View: To
- Select message view mode (its help text and tooltip)

Set aside:

- View mode (its name): Weergavemodus
- View: Conversations (its text in the conversations view): Weergave: Gesprekken

### Main window, toolbar: the Delete button

Still needed:

- Delete (the button's text)
- Delete message (its screen reader name)

Set aside:

- Delete (its tooltip): Verwijderen

### Main window: the folder list and its heading

The folder tree is named "Folder list" and sits under the heading "Folders". The heading had Dutch and the tree's name didn't, so the heading is back in English to match. Still needed:

- Folder list (the tree's screen reader name)

Set aside:

- Folders (the heading): Mappen

### Main window: the heading above the message list

This heading shows the open folder's name and is named "Current folder". Neither its name nor the text it shows when no folder is open had Dutch, so nothing was taken out. Still needed:

- Current folder (the heading's screen reader name)
- No folder selected (its text when no folder is open)

### Main window, status bar: the update button

The button shows whether an update is available. Still needed:

- Press Enter to open the release page in your browser (its tooltip, read as help text)

Set aside:

- No updates available — running version {0}: Geen updates beschikbaar. Je gebruikt versie {0}.
- Update available: v{0}: Update beschikbaar: v{0}

### Main window, status bar: the rules button

The button's text is also its name, and it changes with the rules. Three of its texts had Dutch; the others and its help text did not. Still needed:

- Open Rules Manager (its help text and tooltip)
- Client-side rules: {0} active, {1} disabled — Last run: {2}
- Client-side rules: {0} active, {1} disabled — Last run: {2} matched ({3})
- Client-side rules: {0} active, {1} disabled — Last run: {2} matched (not yet run)
- Client-side rules: {0} active, {1} disabled — Last run: not yet run

Set aside:

- No active client-side rules: Geen actieve regels in QuickMail
- Client-side rules can't be read: Regels die alleen in QuickMail werken kunnen niet worden gelezen
- Rules for this shared mailbox are managed in Outlook: Regels voor dit gedeelde postvak beheer je in Outlook

### Main window: the Close button on the search results bar and the contact mail bar

Still needed:

- Close these results and go back (its help text and tooltip)

Set aside:

- Close search results (its name): Zoekresultaten sluiten
- Close (its visible text): Sluiten

### Main window: the search box

Still needed:

- Search the messages in this folder. Escape to clear. (its tooltip, read as help text)

Set aside:

- Search messages (its name): Berichten zoeken

### Settings, Startup tab: start automatically when I sign in

When Windows has turned this setting off in its startup apps list, the check box gets a help text saying so, which also shows under it. Still needed:

- Start QuickMail aut_omatically when I sign in to Windows (the check box; its screen reader name is the same words without the underscore)

Set aside:

- Turned off in Windows startup apps settings, so Windows will not start QuickMail. Checking this turns it back on.: Uitgezet in de Windows-instellingen voor opstart-apps, dus Windows start QuickMail niet. Als je dit aanvinkt, gaat het weer aan.

### Settings: the spelling suggestions choices and their heading

The heading above the two choices had Dutch; the choices themselves didn't. Still needed: the two choices, "_Numbers with suggestions" (name: Numbers with suggestions) and "_Just suggestions" (name: Just suggestions), listed again with their help texts below.

Set aside:

- Spelling Suggestions Verbosity (the heading): Hoeveel er bij spellingsuggesties wordt voorgelezen

### Settings: check boxes and choices whose help text had Dutch

Here the help text had Dutch and the check box or choice itself didn't. Each line gives the English still needed (the visible text, and the screen reader name where the control has its own), then the help text set aside.

- Check spelling as I t_ype. Help text: Zet dit uit als het bericht hapert of een schermlezer regels verkeerd voorleest nadat je lange tekst hebt geplakt. Spelling controleren (F7) en Volgende spelfout (Ctrl+F7) blijven werken. Geldt voor berichten die je daarna opent.
- Enable custom _announcements. Help text: Alle eigen schermlezermeldingen van QuickMail. Als dit uit staat, hoor je alleen wat de schermlezer zelf over de bedieningselementen zegt.
- Announce _hints and instructions. Help text: Uitleg, bijvoorbeeld hoe je het zoekvak gebruikt
- Announce loading and sync _status. Help text: Voortgang van laden en synchroniseren op de achtergrond
- Announce action _results. Help text: Uitkomsten zoals het aantal zoekresultaten, bevestigingen van kopiëren, en het begin of einde van de berichtenlijst
- Announce spelling errors while _navigating. Help text: Als de cursor in een verkeerd gespeld woord komt. Ctrl+F7 en Ctrl+Shift+F7 melden spelling altijd, wat deze instelling ook is.
- Announce spelling _suggestions. Help text: Suggesties worden voorgelezen als een spelfout wordt gemeld
- _Numbers with suggestions (name: Numbers with suggestions). Help text: Elke suggestie begint met een nummer, bijvoorbeeld: 1: de, 2: den, 3: dan
- _Just suggestions (name: Just suggestions). Help text: Suggesties worden zonder nummers voorgelezen, bijvoorbeeld: de, den, dan
- _Action first (recommended) (name: Action first). Help text: Eerst de melding, dan het tijdstip. Makkelijker te doorzoeken, omdat het logboek al op tijd staat.
- _Time first (name: Time first). Help text: Eerst het tijdstip, dan de melding. De oorspronkelijke opmaak.
- Startup tab, _Just my startup folder (recommended) (name: Just my startup folder). Help text: Snelste start. Controleert alleen de mappen die je startmap toont. Is dat Alle e-mail, dan wordt alles gecontroleerd.
- Startup tab, Every account's inbo_x (name: Every account's inbox). Help text: Controleert bij het starten het Postvak IN van elk account, in welke map je ook opent.
- Startup tab, Every fol_der (name: Every folder). Help text: Controleert alle mappen van alle accounts. Langzaamste start; zo werkte QuickMail voordat deze instelling bestond.
- Windowing tab, Reading _pane (default) (name: Reading pane). Help text: Opent berichten in het leesvenster onder de berichtenlijst. Dit is de standaard.
- Windowing tab, _Tab (name: Tab). Help text: Opent berichten in tabbladen boven de berichtenlijst.
- Windowing tab, _Window (name: Window). Help text: Opent elk bericht in een eigen venster.

The underscore marks the access key, as elsewhere in these questions.
