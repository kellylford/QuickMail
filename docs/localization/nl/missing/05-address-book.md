# Address book: strings that still need Dutch

95 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Filter, To, Cc, Bcc, Name, Email, Add, Edit, Delete, Sync Now, Save. (Save shows while a contact is added or edited.

#### Translate together: _Filter: {0} / Filter: {0}

- _Filter: {0} →   `AddressBook_FilterButton`
  - Placeholders stay as they are: {0} is the filter in effect (AddressBookVm_AllAccounts, AddressBookVm_LocalAddressBook, or an account's name).
  - Context: Address book, Contacts tab: button that opens the account filter menu. {0} is the filter in effect (AddressBookVm_AllAccounts, AddressBookVm_LocalAddressBook, or an account's name). The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.) Keep the words those of AddressBookVm_FilterName, which is its screen reader name.
- Filter: {0} →   `AddressBookVm_FilterName`
  - Placeholders stay as they are: {0} is the filter in effect.
  - Context: Address book, Contacts tab: screen reader name of the Filter button. {0} is the filter in effect. The visible text is AddressBook_FilterButton; keep the words the same, without the access key.

#### Translate together: _To / Add to To field / _To

- _To →   `AddressBook_To`
  - Context: Address book, Contacts tab: button that adds the selected contact to the To field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Add to To field →   `AddressBook_AddToToName`
  - Context: Address book, Contacts and People I've Sent To tabs: screen reader name of the To button. The visible text is AddressBook_To and AddressBook_SentToTo; keep this a short label.
- _To →   `AddressBook_SentToTo`
  - Context: Address book, People I've Sent To tab: button that adds the selected person to the To field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above.

#### Translate together: _Cc / Add to Cc field / _Cc

- _Cc →   `AddressBook_Cc`
  - Context: Address book, Contacts tab: button that adds the selected contact to the Cc field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Add to Cc field →   `AddressBook_AddToCcName`
  - Context: Address book, Contacts and People I've Sent To tabs: screen reader name of the Cc button. The visible text is AddressBook_Cc and AddressBook_SentToCc; keep this a short label.
- _Cc →   `AddressBook_SentToCc`
  - Context: Address book, People I've Sent To tab: button that adds the selected person to the Cc field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above.

#### Translate together: _Bcc / Add to Bcc field / _Bcc

- _Bcc →   `AddressBook_Bcc`
  - Context: Address book, Contacts tab: button that adds the selected contact to the Bcc field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Add to Bcc field →   `AddressBook_AddToBccName`
  - Context: Address book, Contacts and People I've Sent To tabs: screen reader name of the Bcc button. The visible text is AddressBook_Bcc and AddressBook_SentToBcc; keep this a short label.
- _Bcc →   `AddressBook_SentToBcc`
  - Context: Address book, People I've Sent To tab: button that adds the selected person to the Bcc field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above.

#### Translate together: _Name: / Contact name

- _Name: →   `AddressBook_NameLabel`
  - Context: Address book, Contacts tab: label of the contact's name box. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Contact name →   `AddressBook_ContactNameName`
  - Context: Address book, Contacts tab: screen reader name of the contact's name box. The visible text is AddressBook_NameLabel; keep this a short label.

#### Translate together: _Email: / Contact email

- _Email: →   `AddressBook_EmailLabel`
  - Context: Address book, Contacts tab: label of the contact's email address box. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Contact email →   `AddressBook_ContactEmailName`
  - Context: Address book, Contacts tab: screen reader name of the contact's email address box. The visible text is AddressBook_EmailLabel; keep this a short label.

#### Translate together: _Add / Add contact

- _Add →   `AddressBook_Add`
  - Context: Address book, Contacts tab: button that starts a new contact. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Add contact →   `AddressBook_AddContactName`
  - Context: Address book, Contacts tab: screen reader name of the Add button. The visible text is AddressBook_Add; keep this a short label.

#### Translate together: _Edit / Edit contact

- _Edit →   `AddressBook_Edit`
  - Context: Address book, Contacts tab: button that edits the selected contact. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Edit contact →   `AddressBook_EditContactName`
  - Context: Address book, Contacts tab: screen reader name of the Edit button. The visible text is AddressBook_Edit; keep this a short label.

#### Translate together: _Delete / Delete selected contact

- _Delete →   `AddressBook_Delete`
  - Context: Address book, Contacts tab: button that deletes the selected contacts. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Delete selected contact →   `AddressBook_DeleteContactName`
  - Context: Address book, Contacts tab: screen reader name of the Delete button. The visible text is AddressBook_Delete; keep this a short label.

#### Translate together: Sync _Now / Sync contacts now

- Sync _Now →   `AddressBook_SyncNow`
  - Context: Address book, Contacts tab: button that fetches contacts from the accounts that sync them. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Sync contacts now →   `AddressBook_SyncNowName`
  - Context: Address book, Contacts tab: screen reader name of the Sync Now button. The visible text is AddressBook_SyncNow; keep this a short label.

#### Translate together: _Save / Save contact

- _Save →   `AddressBook_Save`
  - Context: Address book, Contacts tab, while a contact is being added or edited: button that saves it. The underscore marks the access key, which must be unique within the group listed above. In English, Email and Edit share E, and Name and Sync Now share N; pressing the key again moves between them.)
- Save contact →   `AddressBook_SaveContactName`
  - Context: Address book, Contacts tab: screen reader name of the Save button. The visible text is AddressBook_Save; keep this a short label.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: To, Cc, Bcc, New, Rename, Delete, Manage.

#### Translate together: _To / Add all group members to To

- _To →   `AddressBook_GroupTo`
  - Context: Address book, Groups tab: button that adds every member of the selected group to the To field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above.
- Add all group members to To →   `AddressBook_AddGroupToToName`
  - Context: Address book, Groups tab: screen reader name of the To button. The visible text is AddressBook_GroupTo; keep this a short label.

#### Translate together: _Cc / Add all group members to Cc

- _Cc →   `AddressBook_GroupCc`
  - Context: Address book, Groups tab: button that adds every member of the selected group to the Cc field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above.
- Add all group members to Cc →   `AddressBook_AddGroupToCcName`
  - Context: Address book, Groups tab: screen reader name of the Cc button. The visible text is AddressBook_GroupCc; keep this a short label.

#### Translate together: _Bcc / Add all group members to Bcc

- _Bcc →   `AddressBook_GroupBcc`
  - Context: Address book, Groups tab: button that adds every member of the selected group to the Bcc field of the message. Shown only when the address book is opened from a message being written. Name the field as the message window does. The underscore marks the access key, which must be unique within the group listed above.
- Add all group members to Bcc →   `AddressBook_AddGroupToBccName`
  - Context: Address book, Groups tab: screen reader name of the Bcc button. The visible text is AddressBook_GroupBcc; keep this a short label.

#### Translate together: _New / New group

- _New →   `AddressBook_NewGroup`
  - Context: Address book, Groups tab: button that creates a group. The underscore marks the access key, which must be unique within the group listed above.
- New group →   `AddressBook_NewGroupName`
  - Context: Address book, Groups tab: screen reader name of the New button. The visible text is AddressBook_NewGroup; keep this a short label.

#### Translate together: _Rename / Rename selected group

- _Rename →   `AddressBook_RenameGroup`
  - Context: Address book, Groups tab: button that renames the selected group. The underscore marks the access key, which must be unique within the group listed above.
- Rename selected group →   `AddressBook_RenameGroupName`
  - Context: Address book, Groups tab: screen reader name of the Rename button. The visible text is AddressBook_RenameGroup; keep this a short label.

#### Translate together: _Delete / Delete selected group

- _Delete →   `AddressBook_DeleteGroup`
  - Context: Address book, Groups tab: button that deletes the selected group. The underscore marks the access key, which must be unique within the group listed above.
- Delete selected group →   `AddressBook_DeleteGroupName`
  - Context: Address book, Groups tab: screen reader name of the Delete button. The visible text is AddressBook_DeleteGroup; keep this a short label.

#### Translate together: _Manage… / Open Group Manager

- _Manage… →   `AddressBook_Manage`
  - Context: Address book, Groups tab: button that opens the Group Manager window. The ellipsis means it opens a window. The underscore marks the access key, which must be unique within the group listed above.
- Open Group Manager →   `AddressBook_ManageName`
  - Context: Address book, Groups tab: screen reader name of the Manage button. The visible text is AddressBook_Manage; keep this a short label. Name the window as GroupManager_Title does.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: To, Cc, Bcc, Save to Contacts, Forget, Forget All.

#### Translate together: _Save to Contacts / Save selected person to contacts

- _Save to Contacts →   `AddressBook_SaveToContacts`
  - Context: Address book, People I've Sent To tab: button that saves the selected person as a contact. The underscore marks the access key, which must be unique within the group listed above.
- Save selected person to contacts →   `AddressBook_SaveToContactsName`
  - Context: Address book, People I've Sent To tab: screen reader name of the Save to Contacts button. The visible text is AddressBook_SaveToContacts; keep this a short label.

#### Translate together: _Forget / Forget selected person

- _Forget →   `AddressBook_Forget`
  - Context: Address book, People I've Sent To tab: button that forgets the selected person. The underscore marks the access key, which must be unique within the group listed above.
- Forget selected person →   `AddressBook_ForgetName`
  - Context: Address book, People I've Sent To tab: screen reader name of the Forget button. The visible text is AddressBook_Forget; keep this a short label.

#### Translate together: Forget _All… / Forget everyone

- Forget _All… →   `AddressBook_ForgetAll`
  - Context: Address book, People I've Sent To tab: button that forgets everyone in the list, after asking. The ellipsis means it asks first. The underscore marks the access key, which must be unique within the group listed above.
- Forget everyone →   `AddressBook_ForgetAllName`
  - Context: Address book, People I've Sent To tab: screen reader name of the Forget All button. The visible text is AddressBook_ForgetAll; keep this a short label.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: New group, Rename, Delete.

#### Translate together: _New group / New group

- _New group →   `GroupManager_NewGroup`
  - Context: Group Manager window: button that creates a group with the name typed above it. The underscore marks the access key, which must be unique within the group listed above.
- New group →   `GroupManager_NewGroupName`
  - Context: Group Manager window: screen reader name of the New group button. The visible text is GroupManager_NewGroup; keep this a short label.

#### Translate together: _Rename / Rename group

- _Rename →   `GroupManager_Rename`
  - Context: Group Manager window: button that renames the selected group to the name typed in the box. The underscore marks the access key, which must be unique within the group listed above.
- Rename group →   `GroupManager_RenameName`
  - Context: Group Manager window: screen reader name of the Rename button. The visible text is GroupManager_Rename; keep this a short label.

#### Translate together: _Delete / Delete group

- _Delete →   `GroupManager_Delete`
  - Context: Group Manager window: button that deletes the selected group. The underscore marks the access key, which must be unique within the group listed above.
- Delete group →   `GroupManager_DeleteName`
  - Context: Group Manager window: screen reader name of the Delete button. The visible text is GroupManager_Delete; keep this a short label.

### Other strings

- Members of {0} →   `AddressBook_MembersOf`
  - Placeholders stay as they are: {0} is the selected group's name.
  - Context: Address book, Groups tab: heading above the members list. {0} is the selected group's name.

- Add to "{0}" →   `AddressBook_AddToGroupMenu`
  - Placeholders stay as they are: {0} is the group's name.
  - Context: Address book, contact list's context menu: item that adds the selected contact to a group. {0} is the group's name. Use your language's quotation marks.

#### Translate together: {0} contact selected. / {0} contacts selected.

- {0} contact selected. →   `AddressBook_ContactsSelected_One`
  - Singular: used when the count is 1. The plural is `AddressBook_ContactsSelected_Other`.
  - Placeholders stay as they are: {0} is the number.
  - Context: Address book, Contacts tab: announced after Ctrl+A selects every contact. {0} is the number.
- {0} contacts selected. →   `AddressBook_ContactsSelected_Other`
  - Plural: used for any other count. The singular is `AddressBook_ContactsSelected_One`.
  - Placeholders stay as they are: {0} is the number.
  - Context: Address book, Contacts tab: announced after Ctrl+A selects every contact. {0} is the number.

- Rename "{0}". Type a new name and press Enter. Press Escape to cancel. →   `AddressBook_RenameGroupHint`
  - Placeholders stay as they are: {0} is the group's current name.
  - Context: Address book, Groups tab: hint announced when the box for renaming a group opens. {0} is the group's current name. Use your language's quotation marks.

#### Translate together: {1}, {0} contact / {1}, {0} contacts

- {1}, {0} contact →   `AddressBookVm_FilterResult_One`
  - Singular: used when the count is 1. The plural is `AddressBookVm_FilterResult_Other`.
  - Placeholders stay as they are: {1} is the filter's name; {0} is how many contacts it shows.
  - Context: Address book, Contacts tab: announced after a filter is chosen. {1} is the filter's name; {0} is how many contacts it shows.
- {1}, {0} contacts →   `AddressBookVm_FilterResult_Other`
  - Plural: used for any other count. The singular is `AddressBookVm_FilterResult_One`.
  - Placeholders stay as they are: {1} is the filter's name; {0} is how many contacts it shows.
  - Context: Address book, Contacts tab: announced after a filter is chosen. {1} is the filter's name; {0} is how many contacts it shows.

- {0}, {1}, {2} →   `AddressBookVm_Row`
  - Placeholders stay as they are: {0} is the name, {1} the email address, {2} where it comes from.
  - Context: Address book, contact list: what a screen reader reads for a contact. {0} is the name, {1} the email address, {2} where it comes from. Change only the separators, if your language uses others.

- {0}, {1} →   `AddressBookVm_RowNoName`
  - Placeholders stay as they are: {0} is the email address, {1} where it comes from.
  - Context: Address book, contact list: as AddressBookVm_Row, for a contact with no name. {0} is the email address, {1} where it comes from.

#### Translate together: Inserted {0} address from group '{1}' / Inserted {0} addresses from...

- Inserted {0} address from group '{1}' →   `AddressBookVm_InsertedFromGroup_One`
  - Singular: used when the count is 1. The plural is `AddressBookVm_InsertedFromGroup_Other`.
  - Placeholders stay as they are: {0} is the number of addresses; {1} is the group's name.
  - Context: Address book, Groups tab: announced after To, Cc or Bcc adds a group's members to the message. {0} is the number of addresses; {1} is the group's name.
- Inserted {0} addresses from group '{1}' →   `AddressBookVm_InsertedFromGroup_Other`
  - Plural: used for any other count. The singular is `AddressBookVm_InsertedFromGroup_One`.
  - Placeholders stay as they are: {0} is the number of addresses; {1} is the group's name.
  - Context: Address book, Groups tab: announced after To, Cc or Bcc adds a group's members to the message. {0} is the number of addresses; {1} is the group's name.

#### Translate together: {1} is synced from an account. Synced contacts are read-only and ca...

- {1} is synced from an account. Synced contacts are read-only and can't be deleted here. →   `AddressBookVm_SyncedCannotDelete_One`
  - Singular: used when the count is 1. The plural is `AddressBookVm_SyncedCannotDelete_Other`.
  - Placeholders stay as they are: {1} is its name or address.
  - Context: Address book, Contacts tab: shown and announced when Delete is pressed on a synced contact. {1} is its name or address; the number, {0}, is 1 and is left out.
- All {0} selected contacts are synced from an account. Synced contacts are read-only and can't be deleted here. →   `AddressBookVm_SyncedCannotDelete_Other`
  - Plural: used for any other count. The singular is `AddressBookVm_SyncedCannotDelete_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Address book, Contacts tab: shown and announced when Delete is pressed on several contacts that are all synced. {0} is how many.

#### Translate together: {0} selected contact is synced from an account and read-only, so it...

- {0} selected contact is synced from an account and read-only, so it will be kept. →   `AddressBookVm_DeleteKeepsSynced_One`
  - Singular: used when the count is 1. The plural is `AddressBookVm_DeleteKeepsSynced_Other`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Address book, Contacts tab: added after the delete question (AddressBookVm_DeleteContacts_One or _Other) when some of the selection is synced. {0} is how many.
- {0} selected contacts are synced from an account and read-only, so they will be kept. →   `AddressBookVm_DeleteKeepsSynced_Other`
  - Plural: used for any other count. The singular is `AddressBookVm_DeleteKeepsSynced_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Address book, Contacts tab: added after the delete question (AddressBookVm_DeleteContacts_One or _Other) when some of the selection is synced. {0} is how many.

#### Translate together: {0} synced contact was not deleted. Synced contacts are read-only. ...

- {0} synced contact was not deleted. Synced contacts are read-only. →   `AddressBookVm_SyncedNotDeleted_One`
  - Singular: used when the count is 1. The plural is `AddressBookVm_SyncedNotDeleted_Other`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Address book, Contacts tab: shown under the contact's fields after a delete that left synced contacts in place. {0} is how many.
- {0} synced contacts were not deleted. Synced contacts are read-only. →   `AddressBookVm_SyncedNotDeleted_Other`
  - Plural: used for any other count. The singular is `AddressBookVm_SyncedNotDeleted_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Address book, Contacts tab: shown under the contact's fields after a delete that left synced contacts in place. {0} is how many.

#### Translate together: {0} contact is missing and was skipped. / {0} contacts are missing ...

- {0} contact is missing and was skipped. →   `AddressBookVm_MissingSkipped_One`
  - Singular: used when the count is 1. The plural is `AddressBookVm_MissingSkipped_Other`.
  - Placeholders stay as they are: {0} is how many of the group's contacts no longer exist.
  - Context: Address book, Groups tab: follows AddressBookVm_GroupMemberCount_One or _Other. {0} is how many of the group's contacts no longer exist.
- {0} contacts are missing and were skipped. →   `AddressBookVm_MissingSkipped_Other`
  - Plural: used for any other count. The singular is `AddressBookVm_MissingSkipped_One`.
  - Placeholders stay as they are: {0} is how many of the group's contacts no longer exist.
  - Context: Address book, Groups tab: follows AddressBookVm_GroupMemberCount_One or _Other. {0} is how many of the group's contacts no longer exist.

- Confirm →   `Groups_ConfirmTitle`
  - Context: Address book Groups tab and Group Manager: title of the box that asks before a group is deleted.

#### Translate together: Delete group '{1}'? Its {0} member will not be deleted. / Delete gr...

- Delete group '{1}'? Its {0} member will not be deleted. →   `Groups_DeleteWithMembers_One`
  - Singular: used when the count is 1. The plural is `Groups_DeleteWithMembers_Other`.
  - Placeholders stay as they are: {1} is its name; {0} is how many members it has.
  - Context: Address book Groups tab and Group Manager: the question before a group is deleted. {1} is its name; {0} is how many members it has. The contacts themselves are kept.
- Delete group '{1}'? Its {0} members will not be deleted. →   `Groups_DeleteWithMembers_Other`
  - Plural: used for any other count. The singular is `Groups_DeleteWithMembers_One`.
  - Placeholders stay as they are: {1} is its name; {0} is how many members it has.
  - Context: Address book Groups tab and Group Manager: the question before a group is deleted. {1} is its name; {0} is how many members it has. The contacts themselves are kept.

- no members →   `Groups_NoMembers`
  - Context: Address book and Group Manager, groups list: a group's member count when it has none. Follows the group's name (Groups_Display).

#### Translate together: {0} member / {0} members

- {0} member →   `Groups_MemberCount_One`
  - Singular: used when the count is 1. The plural is `Groups_MemberCount_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Address book and Group Manager, groups list: a group's member count. Follows the group's name (Groups_Display).
- {0} members →   `Groups_MemberCount_Other`
  - Plural: used for any other count. The singular is `Groups_MemberCount_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Address book and Group Manager, groups list: a group's member count. Follows the group's name (Groups_Display).

#### Translate together: {1} ({0} missing) / {1} ({0} missing)

- {1} ({0} missing) →   `Groups_MemberCountMissing_One`
  - Singular: used when the count is 1. The plural is `Groups_MemberCountMissing_Other`.
  - Placeholders stay as they are: {1} is the member count (Groups_NoMembers, or Groups_MemberCount_One or _Other); {0} is how many are missing.
  - Context: Address book and Group Manager, groups list: a group's member count with the contacts that no longer exist. {1} is the member count (Groups_NoMembers, or Groups_MemberCount_One or _Other); {0} is how many are missing.
- {1} ({0} missing) →   `Groups_MemberCountMissing_Other`
  - Plural: used for any other count. The singular is `Groups_MemberCountMissing_One`.
  - Placeholders stay as they are: {1} is the member count (Groups_NoMembers, or Groups_MemberCount_One or _Other); {0} is how many are missing.
  - Context: Address book and Group Manager, groups list: a group's member count with the contacts that no longer exist. {1} is the member count (Groups_NoMembers, or Groups_MemberCount_One or _Other); {0} is how many are missing.

- {0}, {1} →   `Groups_Display`
  - Placeholders stay as they are: {0} is its name.
  - Context: Address book and Group Manager, groups list: a group as shown and read. {0} is its name; {1} its member count. Change only the separator, if your language uses another.

- {0}, {1} →   `PeopleSentTo_Row`
  - Placeholders stay as they are: {0} is the name.
  - Context: Address book, People I've Sent To list: what a screen reader reads for a person. {0} is the name; {1} the email address. Change only the separator, if your language uses another.

- {0}, last sent {1} →   `PeopleSentTo_RowLastSent`
  - Placeholders stay as they are: {0} is the row so far (a name and address, or the address alone, with or without field labels); {1} is a date.
  - Context: Address book, People I've Sent To list: a person's row with when they were last sent to. {0} is the row so far (a name and address, or the address alone, with or without field labels); {1} is a date.

- {0} was already forgotten. →   `PeopleSentToVm_AlreadyForgotten`
  - Placeholders stay as they are: {0} is their name or address.
  - Context: Address book, People I've Sent To tab: shown when the person had already been forgotten elsewhere. {0} is their name or address.

#### Translate together: Forgot {0} person. / Forgot {0} people.

- Forgot {0} person. →   `PeopleSentToVm_ForgotPeople_One`
  - Singular: used when the count is 1. The plural is `PeopleSentToVm_ForgotPeople_Other`.
  - Placeholders stay as they are: {0} is how many were forgotten.
  - Context: Address book, People I've Sent To tab: shown and announced after Forget All. {0} is how many were forgotten.
- Forgot {0} people. →   `PeopleSentToVm_ForgotPeople_Other`
  - Plural: used for any other count. The singular is `PeopleSentToVm_ForgotPeople_One`.
  - Placeholders stay as they are: {0} is how many were forgotten.
  - Context: Address book, People I've Sent To tab: shown and announced after Forget All. {0} is how many were forgotten.

- Forget everyone QuickMail remembered sending to? →   `PeopleSentToVm_ForgetAllEveryone`
  - Context: Address book, People I've Sent To tab: the Forget All question when the list shows no one (everyone remembered is now a contact). Followed by PeopleSentToVm_ForgetAllAlso_One or _Other, then PeopleSentToVm_ForgetAllBookUnchanged.

#### Translate together: Forget the {0} person in this list? / Forget all {0} people in this...

- Forget the {0} person in this list? →   `PeopleSentToVm_ForgetAllListed_One`
  - Singular: used when the count is 1. The plural is `PeopleSentToVm_ForgetAllListed_Other`.
  - Placeholders stay as they are: {0} is how many people the list shows.
  - Context: Address book, People I've Sent To tab: the Forget All question. {0} is how many people the list shows. Followed by PeopleSentToVm_ForgetAllAlso_One or _Other when there are more, then PeopleSentToVm_ForgetAllBookUnchanged.
- Forget all {0} people in this list? →   `PeopleSentToVm_ForgetAllListed_Other`
  - Plural: used for any other count. The singular is `PeopleSentToVm_ForgetAllListed_One`.
  - Placeholders stay as they are: {0} is how many people the list shows.
  - Context: Address book, People I've Sent To tab: the Forget All question. {0} is how many people the list shows. Followed by PeopleSentToVm_ForgetAllAlso_One or _Other when there are more, then PeopleSentToVm_ForgetAllBookUnchanged.

#### Translate together: This also forgets {0} person who is in your address book; they stay...

- This also forgets {0} person who is in your address book; they stay in it. →   `PeopleSentToVm_ForgetAllAlso_One`
  - Singular: used when the count is 1. The plural is `PeopleSentToVm_ForgetAllAlso_Other`.
  - Placeholders stay as they are: {0} is how many remembered people are now contacts, and so not in the list.
  - Context: Address book, People I've Sent To tab: part of the Forget All question. {0} is how many remembered people are now contacts, and so not in the list. They stay in the address book.
- This also forgets {0} people who are in your address book; they stay in it. →   `PeopleSentToVm_ForgetAllAlso_Other`
  - Plural: used for any other count. The singular is `PeopleSentToVm_ForgetAllAlso_One`.
  - Placeholders stay as they are: {0} is how many remembered people are now contacts, and so not in the list.
  - Context: Address book, People I've Sent To tab: part of the Forget All question. {0} is how many remembered people are now contacts, and so not in the list. They stay in the address book.

- Your address book is not changed. →   `PeopleSentToVm_ForgetAllBookUnchanged`
  - Context: Address book, People I've Sent To tab: the last sentence of the Forget All question.

- Members of {0} →   `GroupManager_MembersOf`
  - Placeholders stay as they are: {0} is the selected group's name.
  - Context: Group Manager window: heading above the members list. {0} is the selected group's name.

- The server did not report an address-book home for this account. →   `CardDav_NoAddressBookHome`
  - Context: Contact sync (CardDAV): error when the server didn't say where the account's address books are.

- No address book was found for this account. →   `CardDav_NoAddressBook`
  - Context: Contact sync (CardDAV): error when the account has no address book.

- CardDAV request failed: too many redirects. →   `CardDav_TooManyRedirects`
  - Context: Contact sync: error when the server kept sending QuickMail elsewhere. CardDAV is the name of the protocol.

- no app-specific password saved for {0} — re-enter it in Manage Accounts. →   `ICloudContacts_NoPassword`
  - Placeholders stay as they are: {0} is the account's address.
  - Context: Contacts: why iCloud contacts could not be read. {0} is the account's address. Starts in lowercase in English because it follows the name of what failed. Manage Accounts is the name of the window.
