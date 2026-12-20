# Sounds: strings that still need Dutch

56 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Sound schemes, Add, Update, Reload.

#### Translate together: _Sound schemes: / Sound schemes

- _Sound schemes: →   `SoundGallery_SoundSchemes`
  - Context: Sound Scheme Gallery window: label of the list of the gallery's schemes. The underscore marks the access key, which must be unique within the group listed above.
- Sound schemes →   `SoundGallery_SoundSchemesName`
  - Context: Sound Scheme Gallery window: screen reader name of the list. Use the same words as SoundGallery_SoundSchemes, without the underscore and the colon.

#### Translate together: _Reload / Reload

- _Reload →   `SoundGallery_Reload`
  - Context: Sound Scheme Gallery window: button that reads the gallery again. The underscore marks the access key, which must be unique within the group listed above.
- Reload →   `SoundGallery_ReloadName`
  - Context: Sound Scheme Gallery window: screen reader name of the Reload button. Use the same words as SoundGallery_Reload, without the underscore. SoundGalleryVm_Unreachable tells people to choose it by this name.

#### Translate together: _Add / Add

- _Add →   `SoundGalleryVm_Add`
  - Context: Sound Scheme Gallery window: button that adds the selected scheme, shown when it is not added yet. SoundGalleryVm_Update takes its place for a scheme with a newer version. The underscore marks the access key, which must be unique within the group listed above.
- Add →   `SoundGalleryVm_AddName`
  - Context: Sound Scheme Gallery window: screen reader name of the Add button. Use the same words as SoundGalleryVm_Add, without the underscore.

#### Translate together: _Update / Update

- _Update →   `SoundGalleryVm_Update`
  - Context: Sound Scheme Gallery window: the Add button's text when the selected scheme is added already and the gallery has a newer version of it. The underscore marks the access key, which must be unique within the group listed above.
- Update →   `SoundGalleryVm_UpdateName`
  - Context: Sound Scheme Gallery window: screen reader name of the button when it reads Update. Use the same words as SoundGalleryVm_Update, without the underscore.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Name.

#### Translate together: _Name: / Name

- _Name: →   `SoundSchemeName_Name`
  - Context: Sound scheme name window (Settings, Sounds tab: New scheme, Copy scheme, Rename scheme): label of the name box. The underscore marks the access key, which must be unique within the group listed above.
- Name →   `SoundSchemeName_NameName`
  - Context: Sound scheme name window: screen reader name of the name box. Use the same words as SoundSchemeName_Name, without the underscore and the colon.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Add only what's missing, Replace everything.

- _Add only what's missing →   `SoundSchemeUpdate_AddMissing`
  - Context: Update Sound Scheme window: button that updates a scheme by adding only the events it lacks. SoundSchemeUpdate_AddMissingEvents and SoundSchemeUpdate_AddMissingNothing quote it. The underscore marks the access key, which must be unique within the group listed above.

#### Translate together: _Replace everything / Replace everything

- _Replace everything →   `SoundSchemeUpdate_Replace`
  - Context: Update Sound Scheme window: button that replaces every sound with the gallery's. SoundSchemeUpdate_ReplaceEverythingLoses quotes it. The underscore marks the access key, which must be unique within the group listed above.
- Replace everything →   `SoundSchemeUpdate_ReplaceName`
  - Context: Update Sound Scheme window: screen reader name of the Replace everything button. Use the same words as SoundSchemeUpdate_Replace, without the underscore.

### Other strings

- {0}, by {1}. →   `SoundGalleryVm_Entry`
  - Placeholders stay as they are: {0} is the scheme's name; {1} is its author.
  - Context: Sound Scheme Gallery window: a row of the list, its screen reader name and its text, when the gallery does not say how many events have a sound. {0} is the scheme's name; {1} is its author. Both come from the gallery, in the language they were written in.

#### Translate together: {1}, by {2}. {0} of {3} events have a sound. / {1}, by {2}. {0} of ...

- {1}, by {2}. {0} of {3} events have a sound. →   `SoundGalleryVm_EntryWithCount_One`
  - Singular: used when the count is 1. The plural is `SoundGalleryVm_EntryWithCount_Other`.
  - Placeholders stay as they are: {0} is how many events the scheme gives a sound (1); {1} is the scheme's name; {2} is its author; {3} is how many events QuickMail has.
  - Context: Sound Scheme Gallery window: a row of the list, its screen reader name and its text. {0} is how many events the scheme gives a sound (1); {1} is the scheme's name; {2} is its author; {3} is how many events QuickMail has. The English has always said "have" here; translate it as the singular.
- {1}, by {2}. {0} of {3} events have a sound. →   `SoundGalleryVm_EntryWithCount_Other`
  - Plural: used for any other count. The singular is `SoundGalleryVm_EntryWithCount_One`.
  - Placeholders stay as they are: {0} is how many events the scheme gives a sound; {1} is the scheme's name; {2} is its author; {3} is how many events QuickMail has.
  - Context: Sound Scheme Gallery window: a row of the list, its screen reader name and its text. {0} is how many events the scheme gives a sound; {1} is the scheme's name; {2} is its author; {3} is how many events QuickMail has.

- {0} Added. →   `SoundGalleryVm_RowAdded`
  - Placeholders stay as they are: {0} is the row as SoundGalleryVm_Entry or SoundGalleryVm_EntryWithCount words it, ending with its full stop.
  - Context: Sound Scheme Gallery window: a row of the list for a scheme already added. {0} is the row as SoundGalleryVm_Entry or SoundGalleryVm_EntryWithCount words it, ending with its full stop.

- {0} Update available. →   `SoundGalleryVm_RowUpdateAvailable`
  - Placeholders stay as they are: {0} is the row as SoundGalleryVm_Entry or SoundGalleryVm_EntryWithCount words it, ending with its full stop.
  - Context: Sound Scheme Gallery window: a row of the list for a scheme added already that the gallery has a newer version of. {0} is the row as SoundGalleryVm_Entry or SoundGalleryVm_EntryWithCount words it, ending with its full stop.

- {0} Licence: {1}. →   `SoundGalleryVm_EntryHelp`
  - Placeholders stay as they are: {0} is the scheme's description, from the gallery, ending with its own full stop; {1} is the licence's short name, such as CC-BY-4.
  - Context: Sound Scheme Gallery window: help text of a row of the list. {0} is the scheme's description, from the gallery, ending with its own full stop; {1} is the licence's short name, such as CC-BY-4.0.

- Licence: {0}. →   `SoundGalleryVm_EntryHelpNoDescription`
  - Placeholders stay as they are: {0} is the licence's short name, such as CC-BY-4.
  - Context: Sound Scheme Gallery window: help text of a row of the list, for a scheme with no description. {0} is the licence's short name, such as CC-BY-4.0.

- {0} By {1}. Licence: {2}. →   `SoundGalleryVm_Details`
  - Placeholders stay as they are: {0} is the selected scheme's description, from the gallery, ending with its own full stop; {1} is its author; {2} is the licence's short name, such as CC-BY-4.
  - Context: Sound Scheme Gallery window: the Details box under the list (SoundGallery_DetailsName). {0} is the selected scheme's description, from the gallery, ending with its own full stop; {1} is its author; {2} is the licence's short name, such as CC-BY-4.0.

- That scheme's listing is not valid. →   `SoundGalleryVm_ListingNotValid`
  - Context: Sound Scheme Gallery window: status line, also spoken, when the selected scheme's entry in the gallery is damaged.

- The scheme could not be saved to a temporary folder. {0} →   `SoundGalleryVm_NotSaved`
  - Placeholders stay as they are: {0} is the reason, from Windows.
  - Context: Sound Scheme Gallery window: status line, also spoken, when a downloaded scheme could not be written to disk. {0} is the reason, from Windows.

#### Translate together: {0} event gets the new version's sound / {0} events get the new ver...

- {0} event gets the new version's sound →   `SoundSchemeUpdate_Updated_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_Updated_Other`.
  - Placeholders stay as they are: {0} is how many events (1).
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events (1).
- {0} events get the new version's sounds →   `SoundSchemeUpdate_Updated_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_Updated_One`.
  - Placeholders stay as they are: {0} is how many events.
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events.

#### Translate together: {0} new event is added / {0} new events are added

- {0} new event is added →   `SoundSchemeUpdate_Added_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_Added_Other`.
  - Placeholders stay as they are: {0} is how many events (1).
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events (1).
- {0} new events are added →   `SoundSchemeUpdate_Added_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_Added_One`.
  - Placeholders stay as they are: {0} is how many events.
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events.

#### Translate together: {0} event the new version no longer has goes silent / {0} events th...

- {0} event the new version no longer has goes silent →   `SoundSchemeUpdate_Silenced_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_Silenced_Other`.
  - Placeholders stay as they are: {0} is how many events (1).
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events (1).
- {0} events the new version no longer has go silent →   `SoundSchemeUpdate_Silenced_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_Silenced_One`.
  - Placeholders stay as they are: {0} is how many events.
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events.

#### Translate together: {0} event you changed is kept / {0} events you changed are kept

- {0} event you changed is kept →   `SoundSchemeUpdate_Kept_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_Kept_Other`.
  - Placeholders stay as they are: {0} is how many events (1).
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events (1).
- {0} events you changed are kept →   `SoundSchemeUpdate_Kept_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_Kept_One`.
  - Placeholders stay as they are: {0} is how many events.
  - Context: Update Sound Scheme question: an item of the list of changes (SoundSchemeUpdate_Changes), with no full stop. {0} is how many events.

- ,  →   `SoundSchemeUpdate_ListSeparator`
  - Context: Update Sound Scheme question: separates the items of the list of changes, as in "3 events get the new version's sounds, 2 events you changed are kept". Keep the space after it if your language uses one.

- {0}. →   `SoundSchemeUpdate_Changes`
  - Placeholders stay as they are: {0} is the items, such as SoundSchemeUpdate_Updated and SoundSchemeUpdate_Kept, separated by SoundSchemeUpdate_ListSeparator.
  - Context: Update Sound Scheme question: the sentence listing what an update changes. {0} is the items, such as SoundSchemeUpdate_Updated and SoundSchemeUpdate_Kept, separated by SoundSchemeUpdate_ListSeparator.

#### Translate together: {0} sound file the new version doesn't use is deleted when you save...

- {0} sound file the new version doesn't use is deleted when you save. →   `SoundSchemeUpdate_FilesNewVersionDoesNotUse_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_FilesNewVersionDoesNotUse_Other`.
  - Placeholders stay as they are: {0} is how many files (1).
  - Context: Update Sound Scheme question: said when the update leaves sound files unused. {0} is how many files (1).
- {0} sound files the new version doesn't use are deleted when you save. →   `SoundSchemeUpdate_FilesNewVersionDoesNotUse_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_FilesNewVersionDoesNotUse_One`.
  - Placeholders stay as they are: {0} is how many files.
  - Context: Update Sound Scheme question: said when the update leaves sound files unused. {0} is how many files.

- You added it before QuickMail kept track of the changes you make, so it can't tell yours from the gallery's. →   `SoundSchemeUpdate_Untracked`
  - Context: Update Sound Scheme window: second sentence of the explanation, for a scheme added from the gallery by an older version of QuickMail.

#### Translate together: Add only what's missing: {0} event your copy doesn't have gets a so...

- Add only what's missing: {0} event your copy doesn't have gets a sound, and nothing else changes. →   `SoundSchemeUpdate_AddMissingEvents_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_AddMissingEvents_Other`.
  - Placeholders stay as they are: {0} is how many events (1).
  - Context: Update Sound Scheme window: what the Add only what's missing button would do. Starts with the button's words, SoundSchemeUpdate_AddMissingName. {0} is how many events (1).
- Add only what's missing: {0} events your copy doesn't have get a sound, and nothing else changes. →   `SoundSchemeUpdate_AddMissingEvents_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_AddMissingEvents_One`.
  - Placeholders stay as they are: {0} is how many events.
  - Context: Update Sound Scheme window: what the Add only what's missing button would do. Starts with the button's words, SoundSchemeUpdate_AddMissingName. {0} is how many events.

- Replace everything: every event gets the new version's sound, so any changes you made are lost. →   `SoundSchemeUpdate_ReplaceEverythingLoses`
  - Context: Update Sound Scheme window: what the Replace everything button would do. Starts with the button's words, SoundSchemeUpdate_ReplaceName.

#### Translate together: {0} sound file it doesn't use is deleted when you save. / {0} sound...

- {0} sound file it doesn't use is deleted when you save. →   `SoundSchemeUpdate_FilesReplacedDoesNotUse_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_FilesReplacedDoesNotUse_Other`.
  - Placeholders stay as they are: {0} is how many files (1).
  - Context: Update Sound Scheme window: follows SoundSchemeUpdate_ReplaceEverythingLoses when replacing everything would leave sound files unused. "It" is the new version. {0} is how many files (1).
- {0} sound files it doesn't use are deleted when you save. →   `SoundSchemeUpdate_FilesReplacedDoesNotUse_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_FilesReplacedDoesNotUse_One`.
  - Placeholders stay as they are: {0} is how many files.
  - Context: Update Sound Scheme window: follows SoundSchemeUpdate_ReplaceEverythingLoses when replacing everything would leave sound files unused. "It" is the new version. {0} is how many files.

- Cancel leaves your copy as it is. →   `SoundSchemeUpdate_CancelLeaves`
  - Context: Update Sound Scheme window: what the Cancel button would do. Cancel is the button's words, Common_Cancel.

- scheme →   `SoundTutorialVm_SchemeWord`
  - Context: Sound Tutorial window: the word SoundTutorialVm_Intro puts after the scheme's name. A scheme whose name ends with a space and this word has it taken off before the name goes into SoundTutorialVm_Intro. Use the same word as in SoundTutorialVm_Intro.

- Message sent →   `SoundCatalog_EventMessageSent`
  - Context: Settings, Sounds: an event in the list of things that can make a sound.

- {0} ({1}) →   `SoundCatalog_SoundInPack`
  - Placeholders stay as they are: {0} is the sound (SoundCatalog_SoundArrived and the like); {1} is its pack (SoundCatalog_PackGlass and the like).
  - Context: Settings, Sounds: a built-in sound in a scheme of the user's own, which can take any pack's. {0} is the sound (SoundCatalog_SoundArrived and the like); {1} is its pack (SoundCatalog_PackGlass and the like).

- QuickMail sound scheme →   `SoundSchemeFile_FileType`
  - Context: Import and export sound scheme dialogs: the file type's name in the Files of type list. The pattern (*.qmsounds) follows it. Don't use the | character.

- This file could not be read as a sound scheme for {0}. →   `SoundSchemeFile_Unreadable`
  - Placeholders stay as they are: {0} is the app's name, QuickMail.
  - Context: Settings, Sounds: error importing a sound scheme file. {0} is the app's name, QuickMail.

- This sound scheme was made by a newer version of {0}. Update {0} and try again. →   `SoundSchemeFile_NewerVersion`
  - Placeholders stay as they are: {0} is the app's name, QuickMail.
  - Context: Settings, Sounds: error importing a sound scheme file from a newer version. {0} is the app's name, QuickMail.

- This is a sound scheme for {0}, so {1} can't use it. →   `SoundSchemeFile_ForAnotherApp`
  - Placeholders stay as they are: {0} is that app's name, or SoundSchemeFile_AnotherApp; {1} is QuickMail.
  - Context: Settings, Sounds: error importing a sound scheme file made for another app. {0} is that app's name, or SoundSchemeFile_AnotherApp; {1} is QuickMail.

- another app →   `SoundSchemeFile_AnotherApp`
  - Context: Settings, Sounds: takes the place of the app's name in SoundSchemeFile_ForAnotherApp when the file doesn't name it. Lowercase in English because it falls inside a sentence.

- The scheme's sounds could not be copied into QuickMail. {0} →   `SoundSchemeFile_NotCopied`
  - Placeholders stay as they are: {0} is the reason, a sentence from Windows.
  - Context: Settings, Sounds: error importing a sound scheme file. {0} is the reason, a sentence from Windows.

- The file could not be opened. {0} →   `SoundSchemeFile_NotOpened`
  - Placeholders stay as they are: {0} is the reason, a sentence from Windows.
  - Context: Settings, Sounds: error importing a sound scheme file. {0} is the reason, a sentence from Windows.

#### Translate together: An update is available for the {2} sound scheme. Settings, Sounds, ...

- An update is available for the {2} sound scheme. Settings, Sounds, Browse schemes. →   `SoundSchemeUpdate_Notice_One`
  - Singular: used when the count is 1. The plural is `SoundSchemeUpdate_Notice_Other`.
  - Placeholders stay as they are: {2} is its name; {0} is 1.
  - Context: Status bar and spoken: one sound scheme from the gallery has a newer version. {2} is its name; {1}, which this one leaves out, is empty; {0} is 1. The end names where to find it: the Settings window, its Sounds tab (Settings_Sounds) and the Browse schemes button (Settings_BrowseSchemesName); use those words.
- Updates are available for the {1} and {2} sound schemes. Settings, Sounds, Browse schemes. →   `SoundSchemeUpdate_Notice_Other`
  - Plural: used for any other count. The singular is `SoundSchemeUpdate_Notice_One`.
  - Placeholders stay as they are: {1} is every name but the last, joined by SoundSchemeUpdate_NoticeSeparator; {2} is the last; {0} is how many.
  - Context: Status bar and spoken: several sound schemes from the gallery have newer versions. {1} is every name but the last, joined by SoundSchemeUpdate_NoticeSeparator; {2} is the last; {0} is how many. The end names where to find them, as in SoundSchemeUpdate_Notice_One.

- ,  →   `SoundSchemeUpdate_NoticeSeparator`
  - Context: Status bar: what goes between the scheme names in {1} of SoundSchemeUpdate_Notice_Other. In English a comma and a space.

- {0} could not be removed. It may be open in another program; try again later. →   `SoundService_NotRemoved`
  - Placeholders stay as they are: {0} is the sound file's name.
  - Context: Settings, Sounds: error after Remove file. {0} is the sound file's name.
