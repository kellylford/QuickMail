# Import and export settings: strings that still need Dutch

98 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: What to export, Export.

#### Translate together: What _to export: / What to export

- What _to export: →   `ExportSettings_WhatToExport`
  - Context: Export Settings window: label above the list of check boxes, one per kind of setting. The underscore marks the access key, which must be unique within the group listed above.
- What to export →   `ExportSettings_WhatToExportName`
  - Context: Export Settings window: screen reader name of the list of check boxes. The visible text is ExportSettings_WhatToExport; the same words without the underscore or the colon.

- _Export… →   `ExportSettings_Export`
  - Context: Export Settings window: button that asks where to save the file and writes it. The underscore marks the access key, which must be unique within the group listed above.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: What will be imported, Accounts, Import and Restart.

#### Translate together: _What will be imported: / What will be imported

- _What will be imported: →   `ImportSettings_WhatWillBeImported`
  - Context: Import Settings window: label above the list with a line for each kind of setting in the file. The underscore marks the access key, which must be unique within the group listed above.
- What will be imported →   `ImportSettings_WhatWillBeImportedName`
  - Context: Import Settings window: screen reader name of the list. The visible text is ImportSettings_WhatWillBeImported; the same words without the underscore or the colon.

#### Translate together: _Accounts: / Accounts

- _Accounts: →   `ImportSettings_Accounts`
  - Context: Import Settings window: label above the list of the accounts in the file and what will happen to each. The underscore marks the access key, which must be unique within the group listed above.
- Accounts →   `ImportSettings_AccountsName`
  - Context: Import Settings window: screen reader name of the accounts list. The visible text is ImportSettings_Accounts; the same words without the underscore or the colon.

#### Translate together: _Import and Restart / Import and Restart

- _Import and Restart →   `ImportSettings_ImportAndRestart`
  - Context: Import Settings window: button that keeps the file for QuickMail to apply and restarts it. The underscore marks the access key, which must be unique within the group listed above.
- Import and Restart →   `ImportSettings_CmdImportAndRestart`
  - Context: Import Settings window: command, as listed in the Command palette (Ctrl+Shift+P) of the Import Settings window. The same words as ImportSettings_ImportAndRestart, without the underscore.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Accounts to sign in, Password, Sign In, Copy Report.

#### Translate together: Accounts to _sign in: / Accounts to sign in

- Accounts to _sign in: →   `SettingsImported_AccountsToSignIn`
  - Context: Settings Imported window: label above the list of imported accounts that still need a password or sign-in. The underscore marks the access key, which must be unique within the group listed above.
- Accounts to sign in →   `SettingsImported_AccountsToSignInName`
  - Context: Settings Imported window: screen reader name of the accounts list. The visible text is SettingsImported_AccountsToSignIn; the same words without the underscore or the colon.

#### Translate together: _Password: / Password

- _Password: →   `SettingsImported_Password`
  - Context: Settings Imported window: label before the password box for the chosen account. The underscore marks the access key, which must be unique within the group listed above.
- Password →   `SettingsImported_PasswordName`
  - Context: Settings Imported window: screen reader name of the password box. The visible text is SettingsImported_Password; the same words without the underscore or the colon.

#### Translate together: Sign _In / Sign In

- Sign _In →   `SettingsImported_SignIn`
  - Context: Settings Imported window: button that signs the chosen account in. The underscore marks the access key, which must be unique within the group listed above.
- Sign In →   `SettingsImported_CmdSignIn`
  - Context: Settings Imported window: command, as listed in the Command palette (Ctrl+Shift+P) of the Settings Imported window. The same words as SettingsImported_SignIn, without the underscore.

#### Translate together: _Copy Report / Copy Report

- _Copy Report →   `SettingsImported_CopyReport`
  - Context: Settings Imported window: button that copies the report to the clipboard. The underscore marks the access key, which must be unique within the group listed above.
- Copy Report →   `SettingsImported_CmdCopyReport`
  - Context: Settings Imported window: command, as listed in the Command palette (Ctrl+Shift+P) of the Settings Imported window. The same words as SettingsImported_CopyReport, without the underscore.

### Other strings

- QuickMail settings →   `ExportSettings_FileType`
  - Context: Export Settings window, Save dialog: the description of the file type in the "Save as type" list, shown before "(*.qmsettings)". Word it as MainWindow_SettingsFileType.

- Rules, saved views, flags and watched conversations →   `ExportSettingsVm_CategoryRulesAndViews`
  - Context: Export Settings window: check box for one kind of setting. Also the name of that kind at the start of a line in the Import Settings preview and the Settings Imported report.

#### Translate together: {0} of {1} selected. / {0} of {1} selected.

- {0} of {1} selected. →   `ExportSettingsVm_Selected_One`
  - Singular: used when the count is 1. The plural is `ExportSettingsVm_Selected_Other`.
  - Placeholders stay as they are: {0} is how many kinds of setting are checked, {1} how many there are.
  - Context: Export Settings window, summary: the first sentence. {0} is how many kinds of setting are checked, {1} how many there are. The rest of the summary follows after a space.
- {0} of {1} selected. →   `ExportSettingsVm_Selected_Other`
  - Plural: used for any other count. The singular is `ExportSettingsVm_Selected_One`.
  - Placeholders stay as they are: {0} is how many kinds of setting are checked, {1} how many there are.
  - Context: Export Settings window, summary: the first sentence. {0} is how many kinds of setting are checked, {1} how many there are. The rest of the summary follows after a space.

- The file will contain {0}. →   `ExportSettingsVm_FileWillContain`
  - Placeholders stay as they are: {0} is a list of ExportSettingsVm_HoldsAccounts, ExportSettingsVm_HoldsAddressBook and ExportSettingsVm_HoldsLocalCalendar, joined by ExportSettingsVm_ListAnd.
  - Context: Export Settings window, summary: the personal information the file will hold. {0} is a list of ExportSettingsVm_HoldsAccounts, ExportSettingsVm_HoldsAddressBook and ExportSettingsVm_HoldsLocalCalendar, joined by ExportSettingsVm_ListAnd.

- email addresses, server names and signatures →   `ExportSettingsVm_HoldsAccounts`
  - Context: Export Settings window, summary: one item in ExportSettingsVm_FileWillContain, when Accounts is checked. Lower case: it sits inside a sentence.

- your address book →   `ExportSettingsVm_HoldsAddressBook`
  - Context: Export Settings window, summary: one item in ExportSettingsVm_FileWillContain, when Address book is checked. Lower case: it sits inside a sentence.

- your Local Calendar →   `ExportSettingsVm_HoldsLocalCalendar`
  - Context: Export Settings window, summary: one item in ExportSettingsVm_FileWillContain, when Local Calendar is checked. It sits inside a sentence.

- {0} and {1} →   `ExportSettingsVm_ListAnd`
  - Placeholders stay as they are: {0} is the earlier items, separated by commas; {1} is the last one.
  - Context: Export Settings window, summary: joins the last item of a list to the others. {0} is the earlier items, separated by commas; {1} is the last one.

- It never contains passwords or sign-ins. Mail is not included: it comes back from your mail servers, apart from POP3 mail that is not left on the server, and unsent mail in the Outbox. →   `ExportSettingsVm_NeverContains`
  - Context: Export Settings window, summary: always the last sentences.

#### Translate together: {0} kilobytes / {0} kilobytes

- {0} kilobytes →   `ExportSettingsVm_Kilobytes_One`
  - Singular: used when the count is 1. The plural is `ExportSettingsVm_Kilobytes_Other`.
  - Placeholders stay as they are: {0} is a whole number of kilobytes, at least 1.
  - Context: Export Settings window: the size of the file written, inside ExportSettingsVm_Exported_One or _Other. {0} is a whole number of kilobytes, at least 1. English says "kilobytes" for 1 too.
- {0} kilobytes →   `ExportSettingsVm_Kilobytes_Other`
  - Plural: used for any other count. The singular is `ExportSettingsVm_Kilobytes_One`.
  - Placeholders stay as they are: {0} is a whole number of kilobytes.
  - Context: Export Settings window: the size of the file written, inside ExportSettingsVm_Exported_One or _Other. {0} is a whole number of kilobytes.

#### Translate together: Settings exported. {0} category, {1}. / Settings exported. {0} cate...

- Settings exported. {0} category, {1}. →   `ExportSettingsVm_Exported_One`
  - Singular: used when the count is 1. The plural is `ExportSettingsVm_Exported_Other`.
  - Placeholders stay as they are: {0} is how many kinds of setting went in; {1} is the size (ExportSettingsVm_Kilobytes_One or _Other).
  - Context: Spoken in the main window once Export Settings has written the file. {0} is how many kinds of setting went in; {1} is the size (ExportSettingsVm_Kilobytes_One or _Other).
- Settings exported. {0} categories, {1}. →   `ExportSettingsVm_Exported_Other`
  - Plural: used for any other count. The singular is `ExportSettingsVm_Exported_One`.
  - Placeholders stay as they are: {0} is how many kinds of setting went in; {1} is the size (ExportSettingsVm_Kilobytes_One or _Other).
  - Context: Spoken in the main window once Export Settings has written the file. {0} is how many kinds of setting went in; {1} is the size (ExportSettingsVm_Kilobytes_One or _Other).

- {0}, already on this computer, settings will be updated →   `ImportSettingsVm_RowMatched`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Import Settings window, accounts list: an item, also its screen reader name. {0} is the account's name.

- {0}, will be added →   `ImportSettingsVm_RowAdded`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Import Settings window, accounts list: an item, also its screen reader name. {0} is the account's name.

- {0}, will be added; {1} →   `ImportSettingsVm_RowAddedBecause`
  - Placeholders stay as they are: {0} is the account's name; {1} is ImportSettingsVm_ReasonOtherKind.
  - Context: Import Settings window, accounts list: an item, also its screen reader name. {0} is the account's name; {1} is ImportSettingsVm_ReasonOtherKind.

- {0}, not on this computer and not in the file →   `ImportSettingsVm_RowNotInFile`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Import Settings window, accounts list: an item for an account the file mentions but does not carry. {0} is the account's name.

- {0}, skipped: {1} →   `ImportSettingsVm_RowSkipped`
  - Placeholders stay as they are: {0} is the account's name; {1} is ImportSettingsVm_ReasonParentNotImported or ImportSettingsVm_ReasonAmbiguous.
  - Context: Import Settings window, accounts list: an item, also its screen reader name. {0} is the account's name; {1} is ImportSettingsVm_ReasonParentNotImported or ImportSettingsVm_ReasonAmbiguous.

- the account it belongs to is not being imported →   `ImportSettingsVm_ReasonParentNotImported`
  - Context: Import Settings: why a shared mailbox is skipped. Lower case, no full stop: it follows a colon in ImportSettingsVm_RowSkipped and SettingsImportedVm_AccountNotImported.

- it matches more than one account on this computer →   `ImportSettingsVm_ReasonAmbiguous`
  - Context: Import Settings: why an account is skipped. Lower case, no full stop: it follows a colon in ImportSettingsVm_RowSkipped and SettingsImportedVm_AccountNotImported.

- this computer also has this address as a different kind of account →   `ImportSettingsVm_ReasonOtherKind`
  - Context: Import Settings: said of an account that will be added although this computer has its address as another kind of account (one moved to Microsoft 365, say). Lower case, no full stop: it ends ImportSettingsVm_RowAddedBecause.

- another computer →   `ImportSettingsVm_AnotherComputer`
  - Context: Import Settings preview and Settings Imported report: stands for the computer the file came from when it has no name. Fills {0} in ImportSettingsVm_SettingsFrom, ImportSettingsVm_SettingsFromSaved and SettingsImportedVm_ImportedFrom.

- Settings from {0}. →   `ImportSettingsVm_SettingsFrom`
  - Placeholders stay as they are: {0} is the name of the computer the file came from, or ImportSettingsVm_AnotherComputer.
  - Context: Import Settings window, preview: the first sentence. {0} is the name of the computer the file came from, or ImportSettingsVm_AnotherComputer.

- Settings from {0}, saved {1}. →   `ImportSettingsVm_SettingsFromSaved`
  - Placeholders stay as they are: {0} is the name of the computer the file came from, or ImportSettingsVm_AnotherComputer; {1} is the date the file was made, in the Windows long date format.
  - Context: Import Settings window, preview: the first sentence. {0} is the name of the computer the file came from, or ImportSettingsVm_AnotherComputer; {1} is the date the file was made, in the Windows long date format.

#### Translate together: {0} account / {0} accounts

- {0} account →   `ImportSettingsVm_Accounts_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Accounts_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of accounts, to sit inside a sentence: ImportSettingsVm_AccountsWillChange, ImportSettingsVm_AccountsDetail and SettingsImportedVm_AccountsLine.
- {0} accounts →   `ImportSettingsVm_Accounts_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Accounts_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of accounts, to sit inside a sentence: ImportSettingsVm_AccountsWillChange, ImportSettingsVm_AccountsDetail and SettingsImportedVm_AccountsLine.

- {0} will be added and {1} updated; no account is removed. →   `ImportSettingsVm_AccountsWillChange`
  - Placeholders such as {0} stay as they are.
  - Context: Import Settings window, preview: the second sentence, when the file carries accounts. {0} and {1} are ImportSettingsVm_Accounts_One or _Other: how many accounts are new here and how many are already here.

- Importing replaces the other settings listed with the ones in the file. A copy of your current settings is kept, and QuickMail restarts to finish. →   `ImportSettingsVm_ImportingReplaces`
  - Context: Import Settings window, preview: always the last sentences.

- {0}: {1} →   `ImportSettingsVm_CategoryLine`
  - Placeholders stay as they are: {0} is the kind of setting (ExportSettingsVm_CategoryAccounts and the like).
  - Context: Import Settings window, a line in the What will be imported list, and the matching line in the Settings Imported report. {0} is the kind of setting (ExportSettingsVm_CategoryAccounts and the like); {1} says what happens to it.

- {0}, none removed →   `ImportSettingsVm_AccountsDetail`
  - Placeholders stay as they are: {0} is ImportSettingsVm_Accounts_One or _Other.
  - Context: Import Settings window, the Accounts line: what happens. {0} is ImportSettingsVm_Accounts_One or _Other.

- {0}, replacing the {1} here →   `ImportSettingsVm_Replacing`
  - Placeholders stay as they are: {0} is how many the file has, with its noun (ImportSettingsVm_Templates_One and the like); {1} is a bare number, how many there are on this computer now.
  - Context: Import Settings window, a line such as Message templates: what happens. {0} is how many the file has, with its noun (ImportSettingsVm_Templates_One and the like); {1} is a bare number, how many there are on this computer now. ImportSettingsVm_InPlaceOf says the same once done.

- {0}, in place of the {1} here →   `ImportSettingsVm_InPlaceOf`
  - Placeholders stay as they are: {0} is how many the file had, with its noun; {1} is a bare number, how many there were on this computer.
  - Context: Settings Imported report: ImportSettingsVm_Replacing, said once it is done. {0} is how many the file had, with its noun; {1} is a bare number, how many there were on this computer.

- {0} and {1}, replacing the {2} and {3} here →   `ImportSettingsVm_ReplacingTwo`
  - Placeholders such as {0} stay as they are.
  - Context: Import Settings window, the Rules and saved views line: what happens. {0} and {1} are how many rules and saved views the file has, with their nouns; {2} and {3} are bare numbers, how many rules and saved views there are on this computer now. ImportSettingsVm_InPlaceOfTwo says the same once done.

- {0} and {1}, in place of the {2} and {3} here →   `ImportSettingsVm_InPlaceOfTwo`
  - Placeholders such as {0} stay as they are.
  - Context: Settings Imported report: ImportSettingsVm_ReplacingTwo, said once it is done. {0} and {1} are how many rules and saved views the file had, with their nouns; {2} and {3} are bare numbers, how many there were on this computer.

- {0} and {1}, replacing the {2} and {3} here; synced contacts are kept →   `ImportSettingsVm_AddressBookDetail`
  - Placeholders such as {0} stay as they are.
  - Context: Import Settings window, the Address book line: what happens. {0} and {1} are how many contacts and groups the file has, with their nouns; {2} and {3} are bare numbers, how many contacts kept on this computer and groups there are now.

- {0}, added or updated, never removed →   `ImportSettingsVm_CalendarDetail`
  - Placeholders stay as they are: {0} is ImportSettingsVm_Appointments_One or _Other.
  - Context: Import Settings window, the Local Calendar line: what happens. {0} is ImportSettingsVm_Appointments_One or _Other.

- replaced, including every sound scheme here, apart from settings that belong to this computer →   `ImportSettingsVm_PreferencesDetail`
  - Context: Import Settings window, the Preferences line: what happens. Lower case: it follows the kind of setting and a colon.

- replaced, apart from settings that belong to this computer →   `ImportSettingsVm_OtherDetail`
  - Context: Import Settings window: what happens to a kind of setting with no wording of its own. Lower case: it follows the kind of setting and a colon.

- Custom sounds: {0}, added; any with the same name as one here keeps the one here →   `ImportSettingsVm_CustomSoundsLine`
  - Placeholders stay as they are: {0} is ImportSettingsVm_Sounds_One or _Other.
  - Context: Import Settings window, a line in the What will be imported list, when the file brings sounds. {0} is ImportSettingsVm_Sounds_One or _Other.

#### Translate together: {0} rule / {0} rules

- {0} rule →   `ImportSettingsVm_Rules_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Rules_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of rules, to sit inside ImportSettingsVm_ReplacingTwo.
- {0} rules →   `ImportSettingsVm_Rules_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Rules_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of rules, to sit inside ImportSettingsVm_ReplacingTwo.

#### Translate together: {0} saved view / {0} saved views

- {0} saved view →   `ImportSettingsVm_SavedViews_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_SavedViews_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of saved views, to sit inside ImportSettingsVm_ReplacingTwo.
- {0} saved views →   `ImportSettingsVm_SavedViews_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_SavedViews_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of saved views, to sit inside ImportSettingsVm_ReplacingTwo.

#### Translate together: {0} contact / {0} contacts

- {0} contact →   `ImportSettingsVm_Contacts_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Contacts_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of contacts, to sit inside ImportSettingsVm_AddressBookDetail and SettingsImportedVm_AddressBookLine.
- {0} contacts →   `ImportSettingsVm_Contacts_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Contacts_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of contacts, to sit inside ImportSettingsVm_AddressBookDetail and SettingsImportedVm_AddressBookLine.

#### Translate together: {0} group / {0} groups

- {0} group →   `ImportSettingsVm_Groups_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Groups_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of groups, to sit inside ImportSettingsVm_AddressBookDetail and SettingsImportedVm_AddressBookLine.
- {0} groups →   `ImportSettingsVm_Groups_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Groups_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of groups, to sit inside ImportSettingsVm_AddressBookDetail and SettingsImportedVm_AddressBookLine.

#### Translate together: {0} template / {0} templates

- {0} template →   `ImportSettingsVm_Templates_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Templates_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of templates, to sit inside ImportSettingsVm_Replacing.
- {0} templates →   `ImportSettingsVm_Templates_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Templates_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of templates, to sit inside ImportSettingsVm_Replacing.

#### Translate together: {0} customized shortcut / {0} customized shortcuts

- {0} customized shortcut →   `ImportSettingsVm_Shortcuts_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Shortcuts_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of customized shortcuts, to sit inside ImportSettingsVm_Replacing.
- {0} customized shortcuts →   `ImportSettingsVm_Shortcuts_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Shortcuts_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of customized shortcuts, to sit inside ImportSettingsVm_Replacing.

#### Translate together: {0} custom theme / {0} custom themes

- {0} custom theme →   `ImportSettingsVm_Themes_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Themes_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of custom themes, to sit inside ImportSettingsVm_Replacing.
- {0} custom themes →   `ImportSettingsVm_Themes_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Themes_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of custom themes, to sit inside ImportSettingsVm_Replacing.

#### Translate together: {0} sound / {0} sounds

- {0} sound →   `ImportSettingsVm_Sounds_One`
  - Singular: used when the count is 1. The plural is `ImportSettingsVm_Sounds_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of sounds, to sit inside ImportSettingsVm_CustomSoundsLine and SettingsImportedVm_SoundsAdded.
- {0} sounds →   `ImportSettingsVm_Sounds_Other`
  - Plural: used for any other count. The singular is `ImportSettingsVm_Sounds_One`.
  - Placeholders such as {0} stay as they are.
  - Context: A number of sounds, to sit inside ImportSettingsVm_CustomSoundsLine and SettingsImportedVm_SoundsAdded.

- This settings file is damaged: {0} could not be read. →   `ImportSettingsVm_Damaged`
  - Placeholders stay as they are: {0} is the name of a file inside it, such as rules.
  - Context: Message box when a settings file is opened to import. {0} is the name of a file inside it, such as rules.json.

- The file could not be opened. {0} →   `ImportSettingsVm_CouldNotOpen`
  - Placeholders stay as they are: {0} is the reason from Windows, a sentence of its own.
  - Context: Message box when a settings file chosen to import cannot be read. {0} is the reason from Windows, a sentence of its own.

- This file could not be read as a QuickMail settings file. →   `ImportSettingsVm_NotASettingsFile`
  - Context: Message box when the file chosen to import is not a settings file, or is damaged.

- This file was made by a newer version of QuickMail. Update QuickMail and try again. →   `ImportSettingsVm_MadeByNewer`
  - Context: Message box when the file chosen to import was made by a newer QuickMail, whose version it does not record.

- This file was made by a newer version of QuickMail ({0}). Update QuickMail and try again. →   `ImportSettingsVm_MadeByNewerVersion`
  - Placeholders stay as they are: {0} is that version number, such as 0.
  - Context: Message box when the file chosen to import was made by a newer QuickMail. {0} is that version number, such as 0.9.2.

- Settings imported from {0}. →   `SettingsImportedVm_ImportedFrom`
  - Placeholders stay as they are: {0} is the name of the computer the file came from, or ImportSettingsVm_AnotherComputer.
  - Context: Settings Imported window: the report's first line after an import that worked. {0} is the name of the computer the file came from, or ImportSettingsVm_AnotherComputer.

- The import failed, and these could not be put back: {0}. Copy them back by hand from the folder {1} in your QuickMail data folder, with QuickMail closed. {2} →   `SettingsImportedVm_FailedNotRestored`
  - Placeholders stay as they are: {0} is a list of file names, separated by SettingsImportedVm_ListSeparator; {1} is the name of the backup folder; {2} is the reason, a sentence of its own.
  - Context: Settings Imported report: a failed import that could not undo everything. {0} is a list of file names, separated by SettingsImportedVm_ListSeparator; {1} is the name of the backup folder; {2} is the reason, a sentence of its own.

- The import could not be completed. {0} →   `SettingsImportedVm_CouldNotComplete`
  - Placeholders stay as they are: {0} is the reason, a sentence of its own.
  - Context: Settings Imported report: a failed import. {0} is the reason, a sentence of its own.

- Accounts: {0} added, {1} updated. →   `SettingsImportedVm_AccountsLine`
  - Placeholders such as {0} stay as they are.
  - Context: Settings Imported report: a line. {0} and {1} are ImportSettingsVm_Accounts_One or _Other.

- {0} was not imported: {1}. →   `SettingsImportedVm_AccountNotImported`
  - Placeholders stay as they are: {0} is the account's name; {1} is ImportSettingsVm_ReasonParentNotImported or ImportSettingsVm_ReasonAmbiguous.
  - Context: Settings Imported report: a line for an account left out. {0} is the account's name; {1} is ImportSettingsVm_ReasonParentNotImported or ImportSettingsVm_ReasonAmbiguous. When the reason is not known, SettingsImportedVm_AccountNotImportedNoReason is used instead.

- Custom sounds: {0} added. →   `SettingsImportedVm_SoundsAdded`
  - Placeholders stay as they are: {0} is ImportSettingsVm_Sounds_One or _Other.
  - Context: Settings Imported report: a line. {0} is ImportSettingsVm_Sounds_One or _Other.

#### Translate together: Custom sounds: {1} added, {0} already here kept. / Custom sounds: {...

- Custom sounds: {1} added, {0} already here kept. →   `SettingsImportedVm_SoundsAddedKept_One`
  - Singular: used when the count is 1. The plural is `SettingsImportedVm_SoundsAddedKept_Other`.
  - Placeholders stay as they are: {0} is how many were kept; {1} is ImportSettingsVm_Sounds_One or _Other, how many were added.
  - Context: Settings Imported report: a line, when some sounds had the same name as one here. {0} is how many were kept; {1} is ImportSettingsVm_Sounds_One or _Other, how many were added.
- Custom sounds: {1} added, {0} already here kept. →   `SettingsImportedVm_SoundsAddedKept_Other`
  - Plural: used for any other count. The singular is `SettingsImportedVm_SoundsAddedKept_One`.
  - Placeholders stay as they are: {0} is how many were kept; {1} is ImportSettingsVm_Sounds_One or _Other, how many were added.
  - Context: Settings Imported report: a line, when some sounds had the same name as one here. {0} is how many were kept; {1} is ImportSettingsVm_Sounds_One or _Other, how many were added.

#### Translate together: Turned off a rule for an account that is not on this computer: {1}....

- Turned off a rule for an account that is not on this computer: {1}. →   `SettingsImportedVm_RulesTurnedOff_One`
  - Singular: used when the count is 1. The plural is `SettingsImportedVm_RulesTurnedOff_Other`.
  - Placeholders stay as they are: {0} is how many rules (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.
  - Context: Settings Imported report: a line. {0} is how many rules (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.
- Turned off rules for an account that is not on this computer: {1}. →   `SettingsImportedVm_RulesTurnedOff_Other`
  - Plural: used for any other count. The singular is `SettingsImportedVm_RulesTurnedOff_One`.
  - Placeholders stay as they are: {0} is how many rules (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.
  - Context: Settings Imported report: a line. {0} is how many rules (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.

#### Translate together: Removed folders of an account that is not on this computer from the...

- Removed folders of an account that is not on this computer from the saved view: {1}. →   `SettingsImportedVm_ViewFoldersRemoved_One`
  - Singular: used when the count is 1. The plural is `SettingsImportedVm_ViewFoldersRemoved_Other`.
  - Placeholders stay as they are: {0} is how many saved views (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.
  - Context: Settings Imported report: a line. {0} is how many saved views (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.
- Removed folders of an account that is not on this computer from the saved views: {1}. →   `SettingsImportedVm_ViewFoldersRemoved_Other`
  - Plural: used for any other count. The singular is `SettingsImportedVm_ViewFoldersRemoved_One`.
  - Placeholders stay as they are: {0} is how many saved views (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.
  - Context: Settings Imported report: a line. {0} is how many saved views (not shown in English); {1} is their names, separated by SettingsImportedVm_ListSeparator.

- Address book: {0}, {1}. →   `SettingsImportedVm_AddressBookLine`
  - Placeholders stay as they are: {0} is ImportSettingsVm_Contacts_One or _Other; {1} is ImportSettingsVm_Groups_One or _Other.
  - Context: Settings Imported report: a line. {0} is ImportSettingsVm_Contacts_One or _Other; {1} is ImportSettingsVm_Groups_One or _Other. SettingsImportedVm_MembersLeftOut_One or _Other may follow after a space.

#### Translate together: {0} group member synced from a server could not be found here and w...

- {0} group member synced from a server could not be found here and was left out. →   `SettingsImportedVm_MembersLeftOut_One`
  - Singular: used when the count is 1. The plural is `SettingsImportedVm_MembersLeftOut_Other`.
  - Placeholders stay as they are: {0} is how many group members were left out.
  - Context: Settings Imported report: follows SettingsImportedVm_AddressBookLine after a space. {0} is how many group members were left out.
- {0} group members synced from a server could not be found here and were left out. →   `SettingsImportedVm_MembersLeftOut_Other`
  - Plural: used for any other count. The singular is `SettingsImportedVm_MembersLeftOut_One`.
  - Placeholders stay as they are: {0} is how many group members were left out.
  - Context: Settings Imported report: follows SettingsImportedVm_AddressBookLine after a space. {0} is how many group members were left out.

#### Translate together: Local Calendar: {1} added, {0} updated. / Local Calendar: {1} added...

- Local Calendar: {1} added, {0} updated. →   `SettingsImportedVm_CalendarLine_One`
  - Singular: used when the count is 1. The plural is `SettingsImportedVm_CalendarLine_Other`.
  - Placeholders stay as they are: {0} is how many appointments were updated; {1} is ImportSettingsVm_Appointments_One or _Other, how many were added.
  - Context: Settings Imported report: a line, written once the Local Calendar has been added. {0} is how many appointments were updated; {1} is ImportSettingsVm_Appointments_One or _Other, how many were added.
- Local Calendar: {1} added, {0} updated. →   `SettingsImportedVm_CalendarLine_Other`
  - Plural: used for any other count. The singular is `SettingsImportedVm_CalendarLine_One`.
  - Placeholders stay as they are: {0} is how many appointments were updated; {1} is ImportSettingsVm_Appointments_One or _Other, how many were added.
  - Context: Settings Imported report: a line, written once the Local Calendar has been added. {0} is how many appointments were updated; {1} is ImportSettingsVm_Appointments_One or _Other, how many were added.

- Local Calendar: the appointments could not be added. →   `SettingsImportedVm_CalendarFailed`
  - Context: Settings Imported report: a line.

- ,  →   `SettingsImportedVm_ListSeparator`
  - Context: Settings Imported report: separates the names in a list, such as rule names, saved view names or file names. Keep the space after it if your language uses one.

- {0} was not imported. →   `SettingsImportedVm_AccountNotImportedNoReason`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Settings Imported report: a line for an account left out, for a reason this version of QuickMail cannot name. {0} is the account's name. Word it as SettingsImportedVm_AccountNotImported without the reason.
