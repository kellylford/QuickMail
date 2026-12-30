# Spanish glossary

These are the choices behind `Strings.es.resx`. The translation was made by an AI (Claude) from the English in `Strings.resx`, not from the Dutch. No Spanish speaker has read it yet. When a reader corrects a word, change it here and in every string that uses it.

## How it speaks to the reader

- **Form of address:** usted. Microsoft's Spanish help for Outlook and screen readers uses it ("Presione", "Seleccione"), and it suits both Spain and Latin America.
- **Commands and buttons:** the infinitive (Guardar, Eliminar, Mover a carpeta).
- **Questions:** "¿Quiere eliminar…?"
- **Capitals:** only the first word, as Spanish software does.
- **Quotation marks:** “ ”. Dashes that join sentences in English became commas, semicolons or full stops.
- **Things that happened:** short forms a screen reader gets through quickly ("Mensaje eliminado.").
- **Key names:** Ctrl, Shift, Alt, Enter, Escape, Delete, Tab, Home, End, Up and Down stay as they are, because the app builds shortcut text from those names. Only Space is translated: Barra espaciadora.

## Words

- account: cuenta
- add, remove, delete, clear: agregar, quitar, eliminar, borrar
- address book, contact, group: libreta de direcciones, contacto, grupo
- announcement, to announce: anuncio, anunciar
- appointment, event, meeting: cita, evento, reunión
- archive (folder), to archive: Archivados, archivar
- attachment: archivo adjunto
- command palette: Paleta de comandos
- compose window: ventana de redacción
- computer: equipo
- conversation; to watch one: conversación; seguir
- decline, tentative, accept: rechazar, provisional, aceptar
- Drafts, Inbox, Junk, Outbox, Sent, Trash, All Mail: Borradores, Bandeja de entrada, Correo no deseado, Bandeja de salida, Enviados, Papelera, Todo el correo
- email, mail: correo electrónico, correo
- flag, flagged: marca, marcado
- focus: foco
- hint: indicación
- link: vínculo
- log: registro
- mail server: servidor de correo
- message list, folder list, folder tree: lista de mensajes, lista de carpetas, árbol de carpetas
- password; app password: contraseña; contraseña de aplicación (Apple: contraseña específica para apps)
- read, unread: leído, no leído
- reading pane: panel de lectura
- rule; server-side, client-side: regla; del servidor, del cliente
- screen reader: lector de pantalla
- settings: Configuración
- shared mailbox: buzón compartido
- shortcut: atajo de teclado
- signature: firma
- sound scheme: combinación de sonidos (Windows' own term)
- status bar, toolbar: barra de estado, barra de herramientas
- sync: sincronizar, sincronización
- tab (in a window): pestaña
- template: plantilla
- theme: tema
- view: vista (the View menu is Ver, as in Office)

## Access keys

Every string that has an access key in English has one here, and no two in the same menu, window or Settings group share a letter unless the English pair does. The main menu avoids A, because Alt+A moves to the attachments. The compose window avoids S, A and Y, because Alt+S, Alt+A and Alt+Y are commands there.

## When the English changes

Each string records the English it was made from, in the "Translates:" line of its comment. After `main` is synced into `l10n/main`, run `python -I scripts/l10n-changed-list.py es`. It lists the strings that are missing or whose English has changed; only those need work.
