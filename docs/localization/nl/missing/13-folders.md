# Folders: strings that still need Dutch

42 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: OK, Cancel.

#### Translate together: _OK / Create folder

- _OK →   `NewFolder_Ok`
  - Context: New Folder dialog: button that creates the folder. The underscore marks the access key, which must be unique within the group listed above.
- Create folder →   `NewFolder_OkName`
  - Context: New Folder dialog: screen reader name of the OK button. The visible text is NewFolder_Ok; keep this a short label.

#### Translate together: _Cancel / Cancel

- _Cancel →   `NewFolder_Cancel`
  - Context: New Folder dialog: button that closes without creating a folder. The underscore marks the access key, which must be unique within the group listed above.
- Cancel →   `NewFolder_CancelName`
  - Context: New Folder dialog: screen reader name of the Cancel button. Use the same words as NewFolder_Cancel.

### Other strings

- _Rename →   `RenameFolder_Rename`
  - Context: Rename Folder window: button that renames the folder. The underscore marks the access key. It is the only one in the window; Escape cancels and Ctrl+Enter renames.

- New name for {0}: →   `RenameFolderVm_Prompt`
  - Placeholders stay as they are: {0} is the folder's current name.
  - Context: Rename Folder window, and the rename box in the folder picker: the label of the name box, which is also its screen reader name. {0} is the folder's current name. No access key: the box has focus when it opens.

- F2 →   `FolderPicker_RenameKeys`
  - Context: Folder picker, Folder actions menu: the shortcut shown beside Rename Folder. A key name, as Windows shows it. Keep it as written: other shortcuts are not translated yet.

- Top level of the account →   `FolderPicker_AccountRootHelp`
  - Context: Folder picker, when moving or copying a folder: screen reader help text of an account in the tree, which there stands for the top level of that account.

- N →   `FolderPicker_NewFolderLetter`
  - Context: Folder picker: the letter that, with Alt, presses New Folder. Usually the first letter of FolderPicker_NewFolder. One letter, A to Z, with no underscore. It must be unique among these: FolderPicker_NewFolderLetter, FolderPicker_OpenLetter, FolderPicker_CancelLetter.

- O →   `FolderPicker_OpenLetter`
  - Context: Folder picker: the letter that, with Alt, presses Open. Usually the first letter of FolderPicker_Open. One letter, A to Z, with no underscore. It must be unique among these: FolderPicker_NewFolderLetter, FolderPicker_OpenLetter, FolderPicker_CancelLetter.

- C →   `FolderPicker_CancelLetter`
  - Context: Folder picker: the letter that, with Alt, presses Cancel. Usually the first letter of Common_Cancel. One letter, A to Z, with no underscore. It must be unique among these: FolderPicker_NewFolderLetter, FolderPicker_OpenLetter, FolderPicker_CancelLetter.

- {0} - {1} →   `FolderPicker_ItemName`
  - Placeholders stay as they are: {0} is the account, {1} the folder's path.
  - Context: Folder picker, Go to Folder list: a folder's screen reader name. {0} is the account, {1} the folder's path. The list's filter also matches this text.

#### Translate together: {0} rule / {0} rules

- {0} rule →   `FolderRename_Rules_One`
  - Singular: used when the count is 1. The plural is `FolderRename_Rules_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Rename Folder: one part of FolderRename_Updated, the number of rules whose folder was changed to the new name.
- {0} rules →   `FolderRename_Rules_Other`
  - Plural: used for any other count. The singular is `FolderRename_Rules_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Rename Folder: one part of FolderRename_Updated, the number of rules whose folder was changed to the new name.

#### Translate together: {0} saved view / {0} saved views

- {0} saved view →   `FolderRename_SavedViews_One`
  - Singular: used when the count is 1. The plural is `FolderRename_SavedViews_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Rename Folder: one part of FolderRename_Updated, the number of saved views changed to the new name.
- {0} saved views →   `FolderRename_SavedViews_Other`
  - Plural: used for any other count. The singular is `FolderRename_SavedViews_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Rename Folder: one part of FolderRename_Updated, the number of saved views changed to the new name.

- the startup folder →   `FolderRename_StartupFolder`
  - Context: Rename Folder: one part of FolderRename_Updated, when the folder QuickMail opens at startup was the renamed one. Starts with a small letter: the program makes the sentence's first letter a capital.

- {0} and {1} →   `FolderRename_ListAnd`
  - Placeholders stay as they are: {0} is the other items, separated by FolderRename_ListSeparator; {1} is the last.
  - Context: Joins the last item of a list to the rest, as in "2 rules, 1 saved view and the startup folder" (Rename Folder), the list of rule names in MainVmParts_RenameProblemRulesUnsaved_Other, or the list of problems after a rename in MainVmParts_RenameButProblems. {0} is the other items, separated by FolderRename_ListSeparator; {1} is the last.

- ,  →   `FolderRename_ListSeparator`
  - Context: Separates the items of a list before its last one, in FolderRename_ListAnd. Keep the space after the comma if your language puts one there.

- {0} already has that name. →   `FolderRename_AlreadyHasName`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Rename Folder: shown when the new name is the folder's name now. {0} is the folder's name.

#### Translate together: A folder name can be at most {0} character. / A folder name can be ...

- A folder name can be at most {0} character. →   `FolderRename_TooLong_One`
  - Singular: used when the count is 1. The plural is `FolderRename_TooLong_Other`.
  - Placeholders stay as they are: {0} is the most characters allowed.
  - Context: Rename Folder: shown when the new name is too long. {0} is the most characters allowed.
- A folder name can be at most {0} characters. →   `FolderRename_TooLong_Other`
  - Plural: used for any other count. The singular is `FolderRename_TooLong_One`.
  - Placeholders stay as they are: {0} is the most characters allowed.
  - Context: Rename Folder: shown when the new name is too long. {0} is the most characters allowed.

#### Translate together: {0} rule updated / {0} rules updated

- {0} rule updated →   `FolderRemap_RulesUpdated_One`
  - Singular: used when the count is 1. The plural is `FolderRemap_RulesUpdated_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Said and shown after an account's folders were matched up again (a move to Microsoft 365, a settings import): the number of rules whose folder was changed. Joined to the other parts by FolderRemap_Separator. No full stop: the program adds what follows.
- {0} rules updated →   `FolderRemap_RulesUpdated_Other`
  - Plural: used for any other count. The singular is `FolderRemap_RulesUpdated_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Said and shown after an account's folders were matched up again (a move to Microsoft 365, a settings import): the number of rules whose folder was changed. Joined to the other parts by FolderRemap_Separator. No full stop: the program adds what follows.

#### Translate together: {0} view updated / {0} views updated

- {0} view updated →   `FolderRemap_ViewsUpdated_One`
  - Singular: used when the count is 1. The plural is `FolderRemap_ViewsUpdated_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Said and shown after an account's folders were matched up again: the number of saved views changed. Joined to the other parts by FolderRemap_Separator. No full stop.
- {0} views updated →   `FolderRemap_ViewsUpdated_Other`
  - Plural: used for any other count. The singular is `FolderRemap_ViewsUpdated_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Said and shown after an account's folders were matched up again: the number of saved views changed. Joined to the other parts by FolderRemap_Separator. No full stop.

- startup folder updated →   `FolderRemap_StartupFolderUpdated`
  - Context: Said and shown after an account's folders were matched up again, when the folder QuickMail opens at startup was changed. Usually after other parts, so it starts with a small letter. No full stop.

- ,  →   `FolderRemap_Separator`
  - Context: Separates the parts said after an account's folders were matched up again (FolderRemap_RulesUpdated_One and the like), and the names of rules turned off in FolderRemap_TurnedOff_One. Keep the space after the comma if your language puts one there.

#### Translate together: Turned off rule whose folder could not be matched — set a folder to...

- Turned off rule whose folder could not be matched — set a folder to re-enable: {1} →   `FolderRemap_TurnedOff_One`
  - Singular: used when the count is 1. The plural is `FolderRemap_TurnedOff_Other`.
  - Placeholders stay as they are: {1} is the rule's name.
  - Context: Said and shown after an account's folders were matched up again, when a rule's folder had no match and the rule was turned off. {1} is the rule's name. {0}, the count, is left out. No full stop.
- Turned off rules whose folder could not be matched — set a folder to re-enable: {1} →   `FolderRemap_TurnedOff_Other`
  - Plural: used for any other count. The singular is `FolderRemap_TurnedOff_One`.
  - Placeholders stay as they are: {0} is how many (left out in English); {1} is their names, separated by FolderRemap_Separator.
  - Context: Said and shown after an account's folders were matched up again, when rules' folders had no match and the rules were turned off. {0} is how many (left out in English); {1} is their names, separated by FolderRemap_Separator. No full stop.

- {0}. {1} →   `FolderRemap_TwoSentences`
  - Placeholders such as {0} stay as they are.
  - Context: Joins what was updated (FolderRemap_RulesUpdated_One and the like) and FolderRemap_TurnedOff_One when an account's folders were matched up again. No full stop at the end: the program adds what follows.

#### Translate together: {1}, {0} unread / {1}, {0} unread / {1}, {0} waiting / {1}, {0} wai...

- {1}, {0} unread →   `Folder_NameUnread_One`
  - Singular: used when the count is 1. The plural is `Folder_NameUnread_Other`.
  - Placeholders stay as they are: {1} is the folder's name; {0} is how many messages are unread (1).
  - Context: Folder tree and folder pickers: screen reader name of a folder with unread mail. {1} is the folder's name; {0} is how many messages are unread (1). Translate it together with Folder_NameUnread_Other.
- {1}, {0} unread →   `Folder_NameUnread_Other`
  - Plural: used for any other count. The singular is `Folder_NameUnread_One`.
  - Placeholders stay as they are: {1} is the folder's name; {0} is how many messages are unread.
  - Context: Folder tree and folder pickers: screen reader name of a folder with unread mail. {1} is the folder's name; {0} is how many messages are unread.
- {1}, {0} waiting →   `Folder_NameWaiting_One`
  - Singular: used when the count is 1. The plural is `Folder_NameWaiting_Other`.
  - Placeholders stay as they are: {1} is the folder's name; {0} is how many messages are waiting (1).
  - Context: Folder tree: screen reader name of the Outbox with mail waiting to be sent. {1} is the folder's name; {0} is how many messages are waiting (1). Translate it together with Folder_NameWaiting_Other.
- {1}, {0} waiting →   `Folder_NameWaiting_Other`
  - Plural: used for any other count. The singular is `Folder_NameWaiting_One`.
  - Placeholders stay as they are: {1} is the folder's name; {0} is how many messages are waiting.
  - Context: Folder tree: screen reader name of the Outbox with mail waiting to be sent. {1} is the folder's name; {0} is how many messages are waiting. Translate it together with Folder_NameUnread_Other.
- {0}, shared mailbox →   `Folder_NameSharedMailbox`
  - Placeholders stay as they are: {0} is its name.
  - Context: Folder tree: screen reader name of a shared mailbox's node. {0} is its name. Translate it together with Folder_NameUnread_Other.
- {0} unread →   `Folder_StatusUnread_One`
  - Singular: used when the count is 1. The plural is `Folder_StatusUnread_Other`.
  - Placeholders stay as they are: {0} is how many messages are unread (1).
  - Context: Folder tree: the status a screen reader may read after a folder's name. {0} is how many messages are unread (1). Use the same words as Folder_NameUnread_One for the count.
- {0} unread →   `Folder_StatusUnread_Other`
  - Plural: used for any other count. The singular is `Folder_StatusUnread_One`.
  - Placeholders stay as they are: {0} is how many messages are unread.
  - Context: Folder tree: the status a screen reader may read after a folder's name. {0} is how many messages are unread. Use the same words as Folder_NameUnread_Other for the count.
- {0} waiting →   `Folder_StatusWaiting_One`
  - Singular: used when the count is 1. The plural is `Folder_StatusWaiting_Other`.
  - Placeholders stay as they are: {0} is how many messages are waiting to be sent (1).
  - Context: Folder tree: the status a screen reader may read after the Outbox's name. {0} is how many messages are waiting to be sent (1). Use the same words as Folder_NameWaiting_One for the count.
- {0} waiting →   `Folder_StatusWaiting_Other`
  - Plural: used for any other count. The singular is `Folder_StatusWaiting_One`.
  - Placeholders stay as they are: {0} is how many messages are waiting to be sent.
  - Context: Folder tree: the status a screen reader may read after the Outbox's name. {0} is how many messages are waiting to be sent. Use the same words as Folder_NameWaiting_Other for the count.

#### Translate together: {0}, default calendar / (default)

- {0}, default calendar →   `Folder_NameDefaultCalendar`
  - Placeholders stay as they are: {0} is its name.
  - Context: Calendar list: screen reader name of the calendar new appointments go on. {0} is its name. The visible text is Folder_DefaultCalendarMarker.
- (default) →   `Folder_DefaultCalendarMarker`
  - Context: Calendar list: shown after the name of the calendar new appointments go on.
