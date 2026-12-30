# German glossary

These are the choices behind `Strings.de.resx`. The translation was made by an AI (Claude) from the English in `Strings.resx`, not from the Dutch. No German speaker has read it yet. When a reader corrects a word, change it here and in every string that uses it.

## How it speaks to the reader

- **Form of address:** Sie. Windows, Outlook and Microsoft's German screen reader help all use it.
- **Commands and buttons:** the infinitive at the end (Ordner umbenennen, Nachricht speichern).
- **Questions:** "Möchten Sie … löschen?"
- **Names of controls inside a sentence:** in „ “ when the name is a verb phrase, because the sentence is hard to follow without them.
- **Quotation marks:** „ “. Dashes that join sentences in English became commas, semicolons or full stops.
- **Things that happened:** short forms a screen reader gets through quickly ("Nachricht gelöscht.").
- **Key names:** Ctrl, Shift, Alt, Enter, Escape, Delete, Tab, Home, End, Up and Down stay as they are, because the app builds shortcut text from those names. German keyboards say Strg, Umschalt and Entf, so this is worth revisiting in the app's code. Only Space is translated: Leertaste.
- **"New" buttons:** the button shows "Neu", and its screen reader name is "Neu: Konto", "Neu: Regel" and so on, so that speech input finds the word on the screen.

## Words

- account: Konto
- add, remove, delete, clear: hinzufügen, entfernen, löschen, leeren
- address book, contact, group: Adressbuch, Kontakt, Gruppe
- announcement, to announce: Ansage, ansagen
- appointment, calendar event: Termin
- meeting, invitation: Besprechung, Einladung
- archive (folder), to archive: Archiv, archivieren
- attachment: Anlage
- command palette: Befehlspalette
- compose window: Verfassen-Fenster
- conversation; to watch one: Unterhaltung; beobachten
- accept, tentative, decline (buttons): Zusagen, Mit Vorbehalt, Ablehnen; the commands say Einladung annehmen, because one does not "zusagen" an invitation
- Drafts, Inbox, Junk, Outbox, Sent, Trash, All Mail: Entwürfe, Posteingang, Junk-E-Mail, Postausgang, Gesendet, Papierkorb, Alle E-Mails
- email, mail: E-Mail, E-Mails
- event (something that plays a sound): Ereignis
- flag, flagged: Kennzeichnung, gekennzeichnet
- focus: Fokus
- header (of a message): Kopfzeile
- hint: Hinweis
- link: Link
- log: Protokoll
- mail server: Mailserver
- message list, folder list, folder tree: Nachrichtenliste, Ordnerliste, Ordnerstruktur
- password; app password: Passwort; App-Passwort
- read, unread: gelesen, ungelesen
- reading pane: Lesebereich
- rule; server-side, client-side: Regel; Serverregel, Clientregel
- screen reader: Screenreader
- settings: Einstellungen
- shared mailbox: freigegebenes Postfach
- shortcut: Tastenkombination
- signature: Signatur
- sound scheme: Soundschema (Windows' own term)
- status bar, toolbar: Statusleiste, Symbolleiste
- sync: synchronisieren, Synchronisierung
- tab (in a window): Registerkarte
- template: Vorlage
- theme: Design (Windows' own term)
- view: Ansicht; the From and To views are Absender and Empfänger, because "Ansicht: An" is heard as "View: On"

## Access keys

Every string that has an access key in English has one here, and no two in the same menu, window or Settings group share a letter unless the English pair does. The main menu avoids A, because Alt+A moves to the attachments. The compose window avoids S, A and Y, because Alt+S, Alt+A and Alt+Y are commands there.

## When the English changes

Each string records the English it was made from, in the "Translates:" line of its comment. After `main` is synced into `l10n/main`, run `python -I scripts/l10n-changed-list.py de`. It lists the strings that are missing or whose English has changed; only those need work.
