# Spell check: strings that still need Dutch

29 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Not in dictionary, Change to, Suggestions, Change, Change All, Ignore, Ignore All, Add to Dictionary, Read in Context, Close.

#### Translate together: _Not in dictionary: / Not in dictionary / Not in dictionary: {0}.

- _Not in dictionary: →   `SpellCheck_NotInDictionaryLabel`
  - Context: Spelling window: label above the line that holds the misspelled word. The underscore marks the access key, which must be unique within the group listed above.
- Not in dictionary →   `SpellCheck_NotInDictionaryName`
  - Context: Spelling window: screen reader name of the line that holds the misspelled word. Use the same words as SpellCheck_NotInDictionaryLabel, without the underscore or the colon.
- Not in dictionary: {0}. →   `SpellCheckVm_NotInDictionary`
  - Placeholders stay as they are: {0} is the word.
  - Context: Spelling window: announced for each misspelled word. {0} is the word. Start it with the same words as SpellCheck_NotInDictionaryName.

#### Translate together: Change _to: / Change to

- Change _to: →   `SpellCheck_ChangeToLabel`
  - Context: Spelling window: label above the box with the replacement word. The underscore marks the access key, which must be unique within the group listed above.
- Change to →   `SpellCheck_ChangeToName`
  - Context: Spelling window: screen reader name of the replacement box. Use the same words as SpellCheck_ChangeToLabel, without the underscore or the colon.

#### Translate together: _Suggestions: / Suggestions

- _Suggestions: →   `SpellCheck_SuggestionsLabel`
  - Context: Spelling window: label above the list of suggested spellings. The underscore marks the access key, which must be unique within the group listed above.
- Suggestions →   `SpellCheck_SuggestionsName`
  - Context: Spelling window: screen reader name of the suggestions list. Use the same words as SpellCheck_SuggestionsLabel, without the underscore or the colon.

#### Translate together: _Change / Change

- _Change →   `SpellCheck_Change`
  - Context: Spelling window: button that replaces the word with the Change to text. The underscore marks the access key, which must be unique within the group listed above.
- Change →   `SpellCheck_CommandChange`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_Change, without the underscore.

#### Translate together: Change Al_l / Change All

- Change Al_l →   `SpellCheck_ChangeAll`
  - Context: Spelling window: button that replaces this word everywhere in the message. The underscore marks the access key, which must be unique within the group listed above.
- Change All →   `SpellCheck_CommandChangeAll`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_ChangeAll, without the underscore.

#### Translate together: _Ignore / Ignore

- _Ignore →   `SpellCheck_Ignore`
  - Context: Spelling window: button that skips this occurrence of the word. The underscore marks the access key, which must be unique within the group listed above.
- Ignore →   `SpellCheck_CommandIgnore`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_Ignore, without the underscore.

#### Translate together: I_gnore All / Ignore All

- I_gnore All →   `SpellCheck_IgnoreAll`
  - Context: Spelling window: button that skips the word for the rest of the check. The underscore marks the access key, which must be unique within the group listed above.
- Ignore All →   `SpellCheck_CommandIgnoreAll`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_IgnoreAll, without the underscore.

#### Translate together: _Add to Dictionary / Add to Dictionary

- _Add to Dictionary →   `SpellCheck_AddToDictionary`
  - Context: Spelling window: button that adds the word to the user's dictionary. The underscore marks the access key, which must be unique within the group listed above.
- Add to Dictionary →   `SpellCheck_CommandAddToDictionary`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_AddToDictionary, without the underscore.

#### Translate together: _Read in Context / Read in Context

- _Read in Context →   `SpellCheck_ReadInContext`
  - Context: Spelling window: button that reads the line holding the word aloud. The underscore marks the access key, which must be unique within the group listed above.
- Read in Context →   `SpellCheck_CommandReadInContext`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_ReadInContext, without the underscore.

#### Translate together: Cl_ose / Close

- Cl_ose →   `SpellCheck_Close`
  - Context: Spelling window: button that ends the check. The underscore marks the access key, which must be unique within the group listed above.
- Close →   `SpellCheck_CommandClose`
  - Context: Spelling window, command palette (Ctrl+Shift+P): command title. The same words as SpellCheck_Close, without the underscore.

### Other strings

- Checking body. →   `SpellCheckVm_CheckingBody`
  - Context: Spelling window: announced when the check moves into the message body.

- Checking subject. →   `SpellCheckVm_CheckingSubject`
  - Context: Spelling window: announced when the check moves from the message body into the subject line.

#### Translate together: The spelling check is complete. {0} word changed. / The spelling ch...

- The spelling check is complete. {0} word changed. →   `SpellCheckVm_CompleteChanged_One`
  - Singular: used when the count is 1. The plural is `SpellCheckVm_CompleteChanged_Other`.
  - Placeholders stay as they are: {0} is the number of words changed, here 1.
  - Context: Spelling: message box shown when the check ends. {0} is the number of words changed, here 1.
- The spelling check is complete. {0} words changed. →   `SpellCheckVm_CompleteChanged_Other`
  - Plural: used for any other count. The singular is `SpellCheckVm_CompleteChanged_One`.
  - Placeholders stay as they are: {0} is the number of words changed.
  - Context: Spelling: message box shown when the check ends. {0} is the number of words changed.

#### Translate together: Spelling check complete. {0} word changed. / Spelling check complet...

- Spelling check complete. {0} word changed. →   `SpellCheckVm_CompleteChangedAnnouncement_One`
  - Singular: used when the count is 1. The plural is `SpellCheckVm_CompleteChangedAnnouncement_Other`.
  - Placeholders stay as they are: {0} is the number of words changed, here 1.
  - Context: Spelling: announced when the check ends. {0} is the number of words changed, here 1.
- Spelling check complete. {0} words changed. →   `SpellCheckVm_CompleteChangedAnnouncement_Other`
  - Plural: used for any other count. The singular is `SpellCheckVm_CompleteChangedAnnouncement_One`.
  - Placeholders stay as they are: {0} is the number of words changed.
  - Context: Spelling: announced when the check ends. {0} is the number of words changed.

#### Translate together: Spelling check canceled. {0} change kept. / Spelling check canceled...

- Spelling check canceled. {0} change kept. →   `SpellCheckVm_CanceledKept_One`
  - Singular: used when the count is 1. The plural is `SpellCheckVm_CanceledKept_Other`.
  - Placeholders stay as they are: {0} is the number of corrections already made, which stay in the message.
  - Context: Spelling: announced when the Spelling window is closed before the check ends. {0} is the number of corrections already made, which stay in the message; here 1.
- Spelling check canceled. {0} changes kept. →   `SpellCheckVm_CanceledKept_Other`
  - Plural: used for any other count. The singular is `SpellCheckVm_CanceledKept_One`.
  - Placeholders stay as they are: {0} is the number of corrections already made, which stay in the message.
  - Context: Spelling: announced when the Spelling window is closed before the check ends. {0} is the number of corrections already made, which stay in the message.
