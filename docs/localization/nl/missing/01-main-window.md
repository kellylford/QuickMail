# Main window: strings that still need Dutch

6 strings. Write the Dutch after the arrow and keep the key in backticks.

- No appointments →   `MainWindow_NoAppointments`
  - Context: Main window, calendar: shown over the event list when the view has no appointments.

- Removing discarded drafts →   `MainWindow_RemovingDiscardedDrafts`
  - Context: Spoken once when the app is closing and is still deleting, from the server, the drafts of new messages the user chose not to save. Said only when that takes more than a moment.

- {0}: no messages →   `MainVm_EmptyTrashLineNone`
  - Placeholders stay as they are: {0} is the account name.
  - Context: Empty Trash question: one line of the list of accounts, when the server says that account's Trash is empty. {0} is the account name.

- The Trash of {0} is already empty. →   `MainVm_TrashAlreadyEmptyOne`
  - Placeholders stay as they are: {0} is the account name.
  - Context: Status line and spoken in place of the Empty Trash question when the server says the Trash is already empty. {0} is the account name.

- The Trash of both accounts is already empty. →   `MainVm_TrashAlreadyEmptyBoth`
  - Context: Status line and spoken in place of the Empty Trash question, emptying two accounts, when the server says both Trash folders are already empty.

- The Trash of all {0} accounts is already empty. →   `MainVm_TrashAlreadyEmptyAll`
  - Placeholders stay as they are: {0} is the number of accounts (3 or more).
  - Context: Status line and spoken in place of the Empty Trash question, emptying several accounts, when the server says every Trash folder is already empty. {0} is the number of accounts (3 or more).
