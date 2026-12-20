# Accounts: strings that still need Dutch

131 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: New, Import Settings, Delete, Set Default, Add shared mailbox, Convert to Microsoft 365, Account name, Sender display name, Email address, Notify me of new mail, Password, Sync contacts, Sync calendar, Advanced settings, Login username, IMAP host, POP3 host, Use SSL, Accept invalid certificates, Keep mail on the server, SMTP host, SMTP port, Implicit SSL, Signature, Sign in with Microsoft, Sign in with Google, Save, Test Connection.

- _Email address: →   `AddAccount_EmailLabel`
  - Context: Add Account: label of the email address box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

- Pass_word: →   `AddAccount_PasswordLabel`
  - Context: Add Account: label of the password box. Manage Accounts uses it too. In Manage Accounts its W is shared on purpose with Password, Sign in with Microsoft, Sign in with Google and Notify me of new mail: at most one of them shows at a time. A password account shows Password; a Microsoft or Google account shows its own sign-in button; a shared mailbox shows only Notify. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

#### Translate together: Sync _contacts from this account / Sync contacts from this account

- Sync _contacts from this account →   `AddAccount_SyncContacts`
  - Context: Add Account: check box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.
- Sync contacts from this account →   `AddAccount_SyncContactsName`
  - Context: Add Account: screen reader name of the Sync contacts check box. The same words as AddAccount_SyncContacts, without the underscore. Manage Accounts uses it too.

#### Translate together: Sync ca_lendar from this account / Sync calendar from this account

- Sync ca_lendar from this account →   `AddAccount_SyncCalendar`
  - Context: Add Account: check box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.
- Sync calendar from this account →   `AddAccount_SyncCalendarName`
  - Context: Add Account: screen reader name of the Sync calendar check box. The same words as AddAccount_SyncCalendar, without the underscore. Manage Accounts uses it too.

#### Translate together: Ad_vanced settings / Advanced settings

- Ad_vanced settings →   `AddAccount_Advanced`
  - Context: Add Account: heading of the section that opens to show server settings. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.
- Advanced settings →   `AddAccount_AdvancedName`
  - Context: Add Account: screen reader name of the Advanced settings section. The same words as AddAccount_Advanced, without the underscore. Manage Accounts uses it too.

- Login _username: →   `AddAccount_LoginUsernameLabel`
  - Context: Add Account, Advanced settings: label of the box for a server login that is not the email address. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

- IMAP _host: →   `AddAccount_ImapHostLabel`
  - Context: Add Account: label of the incoming server name box. Same access key as POP3 host: only one is shown at a time. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

#### Translate together: Use _SSL (port 993) / IMAP use SSL / Use SSL (port _993)

- Use _SSL (port 993) →   `AddAccount_ImapUseSsl`
  - Context: Add Account: check box. Same access key as the POP3 one: only one is shown at a time.
- IMAP use SSL →   `AddAccount_ImapUseSslName`
  - Context: Add Account: screen reader name of the IMAP SSL check box. The visible text is AddAccount_ImapUseSsl and AccountManager_ImapUseSsl, Manage Accounts' own; the name says which server it is for, without the port, so translate the two together. Manage Accounts uses it too.
- Use SSL (port _993) →   `AccountManager_ImapUseSsl`
  - Context: Manage Accounts, Advanced settings: check box for the IMAP server. The access key is on the 9. Its 9 is shared on purpose with the other Use SSL check box (IMAP port 993, POP3 port 995): only the IMAP or the POP3 section shows, by the account's connection method. The underscore marks the access key, which must be unique within the group listed above.

- POP3 _host: →   `AddAccount_Pop3HostLabel`
  - Context: Add Account: label of the incoming server name box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

#### Translate together: Use _SSL (port 995) / POP3 use SSL / Use SSL (port _995)

- Use _SSL (port 995) →   `AddAccount_Pop3UseSsl`
  - Context: Add Account: check box.
- POP3 use SSL →   `AddAccount_Pop3UseSslName`
  - Context: Add Account: screen reader name of the POP3 SSL check box. The visible text is AddAccount_Pop3UseSsl and AccountManager_Pop3UseSsl, Manage Accounts' own; the name says which server it is for, without the port, so translate the two together. Manage Accounts uses it too.
- Use SSL (port _995) →   `AccountManager_Pop3UseSsl`
  - Context: Manage Accounts, Advanced settings: check box for the POP3 server. The access key is on the 9. Its 9 is shared on purpose with the other Use SSL check box (IMAP port 993, POP3 port 995): only the IMAP or the POP3 section shows, by the account's connection method. The underscore marks the access key, which must be unique within the group listed above.

- _Keep mail on the server after downloading →   `AddAccount_Pop3KeepOnServer`
  - Context: Add Account: POP3 check box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

- SMTP h_ost: →   `AddAccount_SmtpHostLabel`
  - Context: Add Account: label of the outgoing server name box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

- SMTP po_rt: →   `AddAccount_SmtpPortLabel`
  - Context: Add Account: label of the outgoing port box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

#### Translate together: Implicit SSL on connect (port _465; uncheck for STARTTLS on port 58...

- Implicit SSL on connect (port _465; uncheck for STARTTLS on port 587) →   `AddAccount_SmtpImplicitSsl`
  - Context: Add Account: check box. The access key is on the 4 of 465. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.
- SMTP implicit SSL on connect →   `AddAccount_SmtpImplicitSslName`
  - Context: Add Account: screen reader name of the SMTP SSL check box. The ports are spoken as a hint. The visible text is AddAccount_SmtpImplicitSsl; the name says which server it is for, without the ports, so translate the two together. Manage Accounts uses it too.

- Si_gnature (plain text, appended to new messages): →   `AddAccount_SignatureLabel`
  - Context: Add Account: label of the signature box. Manage Accounts uses it too. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

#### Translate together: Sign in _with Microsoft… / Sign in with Microsoft

- Sign in _with Microsoft… →   `AddAccount_SignInMicrosoft`
  - Context: Add Account: button. Same access key as the Google one: only one is shown at a time. Manage Accounts uses it too. In Manage Accounts its W is shared on purpose with Password, Sign in with Microsoft, Sign in with Google and Notify me of new mail: at most one of them shows at a time. A password account shows Password; a Microsoft or Google account shows its own sign-in button; a shared mailbox shows only Notify. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.
- Sign in with Microsoft →   `AddAccount_SignInMicrosoftName`
  - Context: Add Account: screen reader name of the Microsoft sign-in button. The same words as AddAccount_SignInMicrosoft, without the underscore or the ellipsis. Manage Accounts uses it too.

#### Translate together: Sign in _with Google… / Sign in with Google

- Sign in _with Google… →   `AddAccount_SignInGoogle`
  - Context: Add Account: button. Manage Accounts uses it too. In Manage Accounts its W is shared on purpose with Password, Sign in with Microsoft, Sign in with Google and Notify me of new mail: at most one of them shows at a time. A password account shows Password; a Microsoft or Google account shows its own sign-in button; a shared mailbox shows only Notify. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.
- Sign in with Google →   `AddAccount_SignInGoogleName`
  - Context: Add Account: screen reader name of the Google sign-in button. The same words as AddAccount_SignInGoogle, without the underscore or the ellipsis. Manage Accounts uses it too.

#### Translate together: _New / New account

- _New →   `AccountManager_New`
  - Context: Manage Accounts, under the account list: button that opens Add Account. The underscore marks the access key, which must be unique within the group listed above.
- New account →   `AccountManager_NewName`
  - Context: Manage Accounts: screen reader name of the New button. The visible text is AccountManager_New; the name says what is new, so translate the two together.

#### Translate together: _Delete / Delete account

- _Delete →   `AccountManager_Delete`
  - Context: Manage Accounts, under the account list: button that removes the selected account. The underscore marks the access key, which must be unique within the group listed above.
- Delete account →   `AccountManager_DeleteName`
  - Context: Manage Accounts: screen reader name of the Delete button. The visible text is AccountManager_Delete; the name says what is deleted, so translate the two together.

#### Translate together: Set De_fault / Set as default

- Set De_fault →   `AccountManager_SetDefault`
  - Context: Manage Accounts, under the account list: button that makes the selected account the default. The underscore marks the access key, which must be unique within the group listed above.
- Set as default →   `AccountManager_SetDefaultName`
  - Context: Manage Accounts: screen reader name of the Set Default button. The visible text is AccountManager_SetDefault.

#### Translate together: Add shared mail_box… / Add shared mailbox

- Add shared mail_box… →   `AccountManager_AddShared`
  - Context: Manage Accounts, under the account list: button that opens Add shared mailbox. The underscore marks the access key, which must be unique within the group listed above.
- Add shared mailbox →   `AccountManager_AddSharedName`
  - Context: Manage Accounts: screen reader name of the Add shared mailbox button. Use the same words as AccountManager_AddShared, without the underscore or the ellipsis.

#### Translate together: Convert to Microsoft _365 / Convert to Microsoft 365

- Convert to Microsoft _365 →   `AccountManager_ConvertToGraph`
  - Context: Manage Accounts, under the account list: button that moves a Microsoft account from IMAP to Microsoft 365 (Graph). The access key is on the 3. The underscore marks the access key, which must be unique within the group listed above.
- Convert to Microsoft 365 →   `AccountManager_ConvertToGraphName`
  - Context: Manage Accounts: screen reader name of the Convert button. Use the same words as AccountManager_ConvertToGraph, without the underscore.

- Account na_me: →   `AccountManager_AccountNameLabel`
  - Context: Manage Accounts: label of the box for the account's name in QuickMail's folder list. The underscore marks the access key, which must be unique within the group listed above.

- Sender displa_y name: →   `AccountManager_DisplayNameLabel`
  - Context: Manage Accounts: label of the box for the name recipients see. The underscore marks the access key, which must be unique within the group listed above.

- Notify me of ne_w mail in this shared mailbox →   `AccountManager_SharedNotify`
  - Context: Manage Accounts, for a shared mailbox: check box. In Manage Accounts its W is shared on purpose with Password, Sign in with Microsoft, Sign in with Google and Notify me of new mail: at most one of them shows at a time. A password account shows Password; a Microsoft or Google account shows its own sign-in button; a shared mailbox shows only Notify. In Manage Accounts, the underscore marks the access key, which must be unique within the group listed above.

#### Translate together: Accept _invalid certificates / IMAP accept invalid SSL certificates...

- Accept _invalid certificates →   `AccountManager_AcceptInvalidCerts`
  - Context: Manage Accounts, Advanced settings: check box for the incoming server, IMAP or POP3 (only one is shown at a time). The screen reader names are AccountManager_ImapAcceptInvalidName and AccountManager_Pop3AcceptInvalidName. In Manage Accounts its I is shared on purpose between Import Settings and Accept invalid certificates: Import Settings shows only while there are no accounts, when the settings form is empty and disabled. The underscore marks the access key, which must be unique within the group listed above.
- IMAP accept invalid SSL certificates →   `AccountManager_ImapAcceptInvalidName`
  - Context: Manage Accounts: screen reader name of the IMAP certificate check box. The visible text is AccountManager_AcceptInvalidCerts; the name says which server it is for, so translate the two together. Add Account says the same in AddAccount_ImapAcceptInvalidName.
- POP3 accept invalid SSL certificates →   `AccountManager_Pop3AcceptInvalidName`
  - Context: Manage Accounts: screen reader name of the POP3 certificate check box. The visible text is AccountManager_AcceptInvalidCerts; the name says which server it is for, so translate the two together. Add Account says the same in AddAccount_Pop3AcceptInvalidName.

#### Translate together: _Save / Save

- _Save →   `AccountManager_Save`
  - Context: Manage Accounts: button that saves the selected account's settings. The underscore marks the access key, which must be unique within the group listed above.
- Save →   `AccountManager_SaveName`
  - Context: Manage Accounts: screen reader name of the Save button. Use the same words as AccountManager_Save, without the underscore.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Shared mailbox address, Parent account, Add, Cancel.

- Shared mailbox _address: →   `SharedMailbox_AddressLabel`
  - Context: Add shared mailbox: label of the address box. The underscore marks the access key, which must be unique within the group listed above.

- _Parent account: →   `SharedMailbox_ParentLabel`
  - Context: Add shared mailbox: label of the box choosing the account the shared mailbox reads through. The underscore marks the access key, which must be unique within the group listed above.

- _Add →   `SharedMailbox_Add`
  - Context: Add shared mailbox: button. The underscore marks the access key, which must be unique within the group listed above.

- _Cancel →   `SharedMailbox_Cancel`
  - Context: Add shared mailbox: button. The underscore marks the access key, which must be unique within the group listed above.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Cancel.

- _Cancel →   `AdminConsent_Cancel`
  - Context: Admin consent window: the button while signing in. When the sign-in finishes it becomes AdminConsent_Close. The underscore marks the access key, which must be unique within the group listed above.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Close.

- _Close →   `AdminConsent_Close`
  - Context: Admin consent window: the button once the sign-in has finished. The underscore marks the access key, which must be unique within the group listed above.

### Other strings

#### Translate together: _Provider: / Provider

- _Provider: →   `AddAccount_ProviderLabel`
  - Context: Add Account: label of the mail provider box (Gmail, Outlook.com and so on).
- Provider →   `AddAccount_ProviderName`
  - Context: Add Account: screen reader name of the mail provider box. The same words as AddAccount_ProviderLabel, without the underscore or the colon.

- Account _name: →   `AddAccount_AccountNameLabel`
  - Context: Add Account: label of the box for the account's name in QuickMail's folder list.

- Sender _display name: →   `AddAccount_DisplayNameLabel`
  - Context: Add Account: label of the box for the name recipients see.

#### Translate together: Connection _method: / Connection method

- Connection _method: →   `AddAccount_ConnectionMethodLabel`
  - Context: Add Account, Advanced settings: label of the box choosing IMAP, Microsoft 365 (Graph) or POP3.
- Connection method →   `AddAccount_ConnectionMethodName`
  - Context: Add Account: screen reader name of the Connection method box. The same words as AddAccount_ConnectionMethodLabel, without the underscore or the colon.

- Microsoft OAuth2 (Outlook.com) →   `AddAccount_AuthMicrosoft`
  - Context: Add Account, Authentication box: sign in through Microsoft's sign-in page. Manage Accounts uses it too.

- Google OAuth (Gmail) →   `AddAccount_AuthGoogle`
  - Context: Add Account, Authentication box: sign in through Google's sign-in page. Manage Accounts uses it too.

#### Translate together: Accept invalid certi_ficates / SMTP accept invalid SSL certificates

- Accept invalid certi_ficates →   `AddAccount_SmtpAcceptInvalid`
  - Context: Add Account: check box for the outgoing server.
- SMTP accept invalid SSL certificates →   `AddAccount_SmtpAcceptInvalidName`
  - Context: Add Account: screen reader name of the SMTP certificate check box. The visible text is AddAccount_SmtpAcceptInvalid; the name says which server it is for, so translate the two together.

- {0} settings applied. →   `AddAccount_ProviderAppliedHint`
  - Placeholders stay as they are: {0} is the provider's name, for example Gmail.
  - Context: Spoken when a provider is chosen. {0} is the provider's name, for example Gmail.

- {0}. →   `AddAccount_BackendHint`
  - Placeholders stay as they are: {0} is the method, for example AddAccount_BackendImapSmtp.
  - Context: Spoken when the connection method changes. {0} is the method, for example AddAccount_BackendImapSmtp.

- "{0}" is not an email address. Enter the full address, including the domain. If your mail server logs in under a different name, put that in Advanced settings, Login username. →   `AccountEditor_NotAnAddress`
  - Placeholders stay as they are: {0} is what was typed.
  - Context: Shown when an account is saved. {0} is what was typed. "Login username" names AddAccount_LoginUsernameLabel.

- No server settings for this address. Enter the POP3 and SMTP hosts under Advanced settings. →   `AccountEditor_NoServerSettingsPop3`
  - Context: Shown when an account is saved without servers.

- {0}: {1} SMTP: {2} →   `AccountEditor_TestResult`
  - Placeholders stay as they are: {0} is IMAP or POP3.
  - Context: Test Connection result. {0} is IMAP or POP3; {1} and {2} are each one of AccountEditor_Probe*, AccountEditor_SmtpNotConfigured or AccountEditor_SmtpNotChecked.

- timed out. →   `AccountEditor_ProbeTimedOut`
  - Context: Part of AccountEditor_TestResult, after "IMAP:" or "SMTP:".

- failed — {0} →   `AccountEditor_ProbeFailed`
  - Placeholders stay as they are: {0} is the error.
  - Context: Part of AccountEditor_TestResult, after "IMAP:" or "SMTP:". {0} is the error.

- If an administrator just approved QuickMail for your organization here, that approval is saved. →   `SignIn_IdentityMismatchAdmin`
  - Context: Middle paragraph of the same message box, for Microsoft sign-in only.

- Sign in again as {0} to finish? →   `SignIn_IdentityMismatchRetry`
  - Placeholders stay as they are: {0} is the account's address.
  - Context: Last paragraph of the same message box, a Yes or No question. {0} is the account's address.

- Outlook.com / Microsoft 365 →   `Providers_Microsoft`
  - Context: Provider box. Product names.

- Yahoo Mail →   `Providers_Yahoo`
  - Context: Provider box. Product name.

- iCloud Mail →   `Providers_ICloud`
  - Context: Provider box. Product name.

- iCloud requires an app-specific password, not your Apple ID password. Generate one under Sign-In & Security, App-Specific Passwords. →   `Providers_ICloudAppPasswordHint`
  - Context: Shown above the password box and spoken when iCloud Mail is chosen. Use Apple's own names for its settings in your language.

#### Translate together:  - default / {0} - default

-  - default →   `AccountManager_DefaultMarker`
  - Context: Manage Accounts, account list: shown after the default account's name. Keep the leading space.
- {0} - default →   `AccountManager_RowDefault`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Manage Accounts, account list: the default account, as typed to find it and as a screen reader reads it. {0} is the account's name. Use the same words as AccountManager_DefaultMarker. Keep {0} at the start: typing the account's name finds it in the list.

- {0}, shared mailbox →   `AccountManager_RowShared`
  - Placeholders stay as they are: {0} is its name.
  - Context: Manage Accounts, account list: screen reader name of a shared mailbox. {0} is its name.

- {0}, shared mailbox - default →   `AccountManager_RowSharedDefault`
  - Placeholders stay as they are: {0} is its name.
  - Context: Manage Accounts, account list: screen reader name of a shared mailbox that is the default account. {0} is its name. Combine AccountManager_RowShared and AccountManager_RowDefault.

- Reads through {0}. Mail only — no separate sign-in. →   `AccountManager_SharedSummary`
  - Placeholders stay as they are: {0} is the name of the account it reads through, or AccountManagerVm_AnotherAccount.
  - Context: Manage Accounts, for a shared mailbox: the read-only box under AccountManager_SharedLabel. {0} is the name of the account it reads through, or AccountManagerVm_AnotherAccount.

- another account →   `AccountManagerVm_AnotherAccount`
  - Context: Manage Accounts: fills {0} in AccountManager_SharedSummary when the account a shared mailbox reads through is not found.

- Account added. Contact sync enabled — new contact data will be available in QuickMail. →   `AccountManagerVm_AddedContactSyncEnabled`
  - Context: Manage Accounts status.

- {0} was added, but contact sync couldn't be enabled: {1} →   `AccountManagerVm_NamedContactSyncFailed`
  - Placeholders stay as they are: {0} is the account's name; {1} is the error.
  - Context: Spoken after adding accounts, from Manage Accounts or the main window. {0} is the account's name; {1} is the error.

- Account added. Calendar sync enabled — this account's events will appear in the Calendar. →   `AccountManagerVm_AddedCalendarSyncEnabled`
  - Context: Manage Accounts status. "Calendar" is the main window's Calendar view.

- {0} was added, but calendar sync couldn't be enabled: {1} →   `AccountManagerVm_NamedCalendarSyncFailed`
  - Placeholders stay as they are: {0} is the account's name; {1} is the error.
  - Context: Spoken after adding accounts, from Manage Accounts or the main window. {0} is the account's name; {1} is the error.

- {0} is converting to Microsoft 365; a step didn't finish ({1}). It will resume on the next restart. →   `AccountManagerVm_ConvertUnfinished`
  - Placeholders stay as they are: {0} is the account's name; {1} is the error.
  - Context: Manage Accounts status. {0} is the account's name; {1} is the error.

#### Translate together: Account deleted, along with {0} shared mailbox. / Account deleted, ...

- Account deleted, along with {0} shared mailbox. →   `AccountManagerVm_DeletedWithShared_One`
  - Singular: used when the count is 1. The plural is `AccountManagerVm_DeletedWithShared_Other`.
  - Placeholders stay as they are: {0} is the number of shared mailboxes removed with the account (1).
  - Context: Manage Accounts status. {0} is the number of shared mailboxes removed with the account (1).
- Account deleted, along with {0} shared mailboxes. →   `AccountManagerVm_DeletedWithShared_Other`
  - Plural: used for any other count. The singular is `AccountManagerVm_DeletedWithShared_One`.
  - Placeholders stay as they are: {0} is the number of shared mailboxes removed with the account.
  - Context: Manage Accounts status. {0} is the number of shared mailboxes removed with the account.

- No password is available for account {0}. →   `MailService_NoPassword`
  - Placeholders stay as they are: {0} is the account's address.
  - Context: Error shown when an account's saved password is missing. {0} is the account's address.

- This account cannot provide the original message. →   `MailService_NoOriginal`
  - Context: Error when View Source or Save As is used on an account that can't give the original.

- This account cannot provide the message's headers. →   `MailService_NoHeaders`
  - Context: Error when the message's headers are asked for on an account that can't give them.

- This account cannot take messages from another account. →   `MailService_NoCrossAccount`
  - Context: Error when messages are moved or copied to an account that can't take them.

- This account cannot move folders. →   `MailService_NoFolderMove`
  - Context: Error when Move Folder is used on an account that can't move them.

- Account is not connected. →   `MailService_NotConnected`
  - Context: Error when something needs an account that has no live connection.

- No Drafts folder found for this account. →   `Imap_NoDraftsFolder`
  - Context: Error saving a draft to an account with no Drafts folder.

- This is one of the account's standard folders, so it can't be deleted. →   `Imap_StandardFolderCannotBeDeleted`
  - Context: Delete Folder: refused for Sent, Drafts, Junk, Archive and the like.

- This is one of the account's standard folders, so it can't be renamed. →   `Imap_StandardFolderCannotBeRenamed`
  - Context: Rename Folder: refused for the Inbox, Sent, Drafts and the like.

- This is the account's Trash folder, so it can't be deleted. →   `Imap_TrashCannotBeDeleted`
  - Context: Delete Folder: refused for the Trash.

- Couldn't check this account for a Trash folder, so the folder wasn't deleted. →   `Imap_TrashNotChecked`
  - Context: Delete Folder: refused when the server's folder list could not be read.

- Couldn't check this account's folders, so the folder wasn't deleted. →   `Imap_FoldersNotChecked`
  - Context: Delete Folder: refused when the server's folder list could not be read.

- This account has no Trash folder, so the folder's messages would be deleted permanently. →   `Imap_NoTrashFolderForDelete`
  - Context: Delete Folder: the reason the folder's mail can't be moved to Trash first.

- This mail server did not say where the folder is, so it cannot be renamed. →   `Imap_FolderPlaceUnknown`
  - Context: Rename Folder: error from a server that gave no place for the folder.

- Failed to create destination folder '{0}'. →   `Imap_DestinationNotCreated`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Copy Folder: error when the copy could not be made on the server. {0} is the folder's name.

- The mail server sent this attachment in a form that could not be read. →   `Imap_AttachmentUnreadable`
  - Context: Error opening or saving an attachment.

- No password is available for POP3 account {0}. →   `Pop3_NoPasswordAvailable`
  - Placeholders stay as they are: {0} is its user name.
  - Context: Error connecting a POP3 account whose saved password is missing. {0} is its user name.

- POP3 message {0} is not in the local store. POP3 messages are only readable after they have been downloaded by a sync. →   `Pop3_NotInStore`
  - Placeholders stay as they are: {0} is the message's id.
  - Context: Error opening a POP3 message that has not been downloaded. {0} is the message's id.

- No stored message bytes for POP3 message {0} in {1}, so its attachment cannot be extracted. POP3 cannot re-fetch a single part from the server. →   `Pop3_NoStoredBytes`
  - Placeholders stay as they are: {0} is the message's id.
  - Context: Error opening an attachment of a POP3 message. {0} is the message's id; {1} the folder.

- '{0}' cannot be moved into itself or into a folder inside it. →   `Pop3_CannotMoveIntoItself`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Move Folder on a POP3 account: refused. {0} is the folder's name.

- '{0}' cannot be copied into itself or into a folder inside it. →   `Pop3_CannotCopyIntoItself`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Copy Folder on a POP3 account: refused. {0} is the folder's name.

- {0} is one of the four built-in folders of a POP3 account, so it cannot be renamed or moved. →   `Pop3_BuiltInCannotBeRenamed`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Rename Folder on a POP3 account: refused for Inbox, Sent, Drafts or Trash. {0} is the folder's name.

- {0} is one of the four built-in folders of a POP3 account, so it cannot be moved. →   `Pop3_BuiltInCannotBeMoved`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Move Folder on a POP3 account: refused for Inbox, Sent, Drafts or Trash. {0} is the folder's name.

- {0} is one of the four built-in folders of a POP3 account, so it cannot be deleted. →   `Pop3_BuiltInCannotBeDeleted`
  - Placeholders stay as they are: {0} is the folder's name.
  - Context: Delete Folder on a POP3 account: refused for Inbox, Sent, Drafts or Trash. {0} is the folder's name.

- That folder no longer exists on this account. →   `Pop3_FolderGone`
  - Context: Error from a folder command on a POP3 account whose folder has gone.

- A folder needs a name. →   `Pop3_FolderNeedsName`
  - Context: New Folder and Rename Folder on a POP3 account: error for a blank name.

- A folder name cannot contain a slash (/). →   `Pop3_FolderNameSlash`
  - Context: New Folder and Rename Folder on a POP3 account: error for a name with a slash.

- There is already a folder named '{0}' there. →   `Pop3_FolderNameTaken`
  - Placeholders stay as they are: {0} is the name.
  - Context: New Folder, Rename Folder, Move Folder and Copy Folder on a POP3 account: error for a name a folder beside it already has. {0} is the name.

- {0} The server replied: {1} →   `Pop3_ServerReplied`
  - Placeholders stay as they are: {0} is the sign-in error, in English, from the mail library; {1} is the server's reply, as it sent it.
  - Context: Error signing in to a POP3 account. {0} is the sign-in error, in English, from the mail library; {1} is the server's reply, as it sent it.

- POP3 accounts store their mail locally, and --online mode runs without the local store. Restart QuickMail without --online to use this account. →   `Pop3_OnlineMode`
  - Context: Error using a POP3 account when QuickMail was started with --online. Keep "--online" as it is; it is a command-line switch.

- No Google credentials stored for {0}. Sign in first. →   `GoogleOAuth_NoCredentials`
  - Placeholders stay as they are: {0} is its address.
  - Context: Error connecting a Google account that has not signed in. {0} is its address.

- Google sign-in completed but the signed-in address could not be determined. →   `GoogleOAuth_NoAddress`
  - Context: Error after signing in to Google.

#### Translate together: Disconnected / {0}, disconnected / {0}, shared mailbox, disconnected

- Disconnected →   `Account_StatusDisconnected`
  - Context: Main window, account list: shown under an account's name when it is not connected, and as its tooltip.
- {0}, disconnected →   `Account_NameDisconnected`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Main window, account list: screen reader name of an account that is not connected. {0} is the account's name. The visible text is Account_StatusDisconnected.
- {0}, shared mailbox, disconnected →   `Account_NameSharedDisconnected`
  - Placeholders stay as they are: {0} is its name.
  - Context: Main window, account list: screen reader name of a shared mailbox that is not connected. {0} is its name. The visible text is Account_StatusDisconnected.

#### Translate together: Connected / {0}, connected / {0}, shared mailbox, connected

- Connected →   `Account_StatusConnected`
  - Context: Main window, account list: shown under an account's name when it is connected and has no unread mail, and as its tooltip.
- {0}, connected →   `Account_NameConnected`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Main window, account list: screen reader name of a connected account with no unread mail. {0} is the account's name. The visible text is Account_StatusConnected.
- {0}, shared mailbox, connected →   `Account_NameSharedConnected`
  - Placeholders stay as they are: {0} is its name.
  - Context: Main window, account list: screen reader name of a connected shared mailbox with no unread mail. {0} is its name. The visible text is Account_StatusConnected.

#### Translate together: Connected — {0:N0} unread / Connected — {0:N0} unread / {1}, connec...

- Connected — {0:N0} unread →   `Account_StatusConnectedUnread_One`
  - Singular: used when the count is 1. The plural is `Account_StatusConnectedUnread_Other`.
  - Context: Main window, account list: shown under an account's name when it is connected, and as its tooltip. {0} is how much mail is unread in all its folders (1). Translate it together with Account_StatusConnectedUnread_Other.
- Connected — {0:N0} unread →   `Account_StatusConnectedUnread_Other`
  - Plural: used for any other count. The singular is `Account_StatusConnectedUnread_One`.
  - Context: Main window, account list: shown under an account's name when it is connected, and as its tooltip. {0} is how much mail is unread in all its folders.
- {1}, connected, {0} unread →   `Account_NameConnectedUnread_One`
  - Singular: used when the count is 1. The plural is `Account_NameConnectedUnread_Other`.
  - Placeholders stay as they are: {1} is the account's name; {0} is how much mail is unread in all its folders (1).
  - Context: Main window, account list: screen reader name of a connected account. {1} is the account's name; {0} is how much mail is unread in all its folders (1). The visible text is Account_StatusConnectedUnread_One.
- {1}, connected, {0} unread →   `Account_NameConnectedUnread_Other`
  - Plural: used for any other count. The singular is `Account_NameConnectedUnread_One`.
  - Placeholders stay as they are: {1} is the account's name; {0} is how much mail is unread in all its folders.
  - Context: Main window, account list: screen reader name of a connected account. {1} is the account's name; {0} is how much mail is unread in all its folders. The visible text is Account_StatusConnectedUnread_Other.
- {1}, shared mailbox, connected, {0} unread →   `Account_NameSharedConnectedUnread_One`
  - Singular: used when the count is 1. The plural is `Account_NameSharedConnectedUnread_Other`.
  - Placeholders stay as they are: {1} is its name; {0} is how much mail is unread in it (1).
  - Context: Main window, account list: screen reader name of a connected shared mailbox. {1} is its name; {0} is how much mail is unread in it (1). The visible text is Account_StatusConnectedUnread_One.
- {1}, shared mailbox, connected, {0} unread →   `Account_NameSharedConnectedUnread_Other`
  - Plural: used for any other count. The singular is `Account_NameSharedConnectedUnread_One`.
  - Placeholders stay as they are: {1} is its name; {0} is how much mail is unread in it.
  - Context: Main window, account list: screen reader name of a connected shared mailbox. {1} is its name; {0} is how much mail is unread in it. The visible text is Account_StatusConnectedUnread_Other.
