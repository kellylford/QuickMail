# Dutch set aside: strings that still need Dutch

Each control below has Dutch for some of its strings but not all. A control's text, name, help text and heading stay in one language together, so the Dutch for these was set aside until the rest of the control has Dutch. Where there is an earlier proposal, it is shown under the string. Please check it and write the Dutch for the whole control.

186 strings. Write the Dutch after the arrow and keep the key in backticks.

### Compose: Bold

- Bold →   `Compose_BoldName`
  - Context: Compose window, formatting toolbar: screen reader name of the Bold button. The visible text is Compose_BoldButton, one letter.
- Bold →   `Compose_BoldTip`
  - Context: Compose window, formatting toolbar: tooltip of the Bold button. Windows adds the shortcut after it in parentheses.
  - Earlier proposal: Vet

### Compose: Bullet List

- Bullet list →   `Compose_BulletListName`
  - Context: Compose window, formatting toolbar: screen reader name of the Bullet list button. The visible text is Compose_BulletListButton.
- Bullet List →   `Compose_BulletListTip`
  - Context: Compose window, formatting toolbar: tooltip of the Bullet list button. Windows adds the shortcut after it in parentheses.
  - Earlier proposal: Lijst met opsommingstekens

### Compose: Italic

- Italic →   `Compose_ItalicName`
  - Context: Compose window, formatting toolbar: screen reader name of the Italic button. The visible text is Compose_ItalicButton, one letter.
- Italic →   `Compose_ItalicTip`
  - Context: Compose window, formatting toolbar: tooltip of the Italic button. Windows adds the shortcut after it in parentheses.
  - Earlier proposal: Cursief

### Compose: Numbered List

- Numbered list →   `Compose_NumberedListName`
  - Context: Compose window, formatting toolbar: screen reader name of the Numbered list button. The visible text is Compose_NumberedListButton.
- Numbered List →   `Compose_NumberedListTip`
  - Context: Compose window, formatting toolbar: tooltip of the Numbered list button. Windows adds the shortcut after it in parentheses.
  - Earlier proposal: Genummerde lijst

### Compose: Paragraph style

- Paragraph style (Ctrl+Alt+0 to 6, Ctrl+Shift+9) →   `Compose_ParagraphStyleTip`
  - Context: Compose window, formatting toolbar: tooltip of the Paragraph style box, with its shortcuts. Keep the key names as written.
- Paragraph style →   `Compose_ParagraphStyleName`
  - Context: Compose window, formatting toolbar: screen reader name of the box choosing the paragraph style.
  - Earlier proposal: Alineastijl

### Compose: Strikethrough

- Strikethrough →   `Compose_StrikethroughName`
  - Context: Compose window, formatting toolbar: screen reader name of the Strikethrough button. The visible text is Compose_StrikethroughButton, one letter.
- Strikethrough →   `Compose_StrikethroughTip`
  - Context: Compose window, formatting toolbar: tooltip of the Strikethrough button. Windows adds the shortcut after it in parentheses.
  - Earlier proposal: Doorhalen

### Compose: Underline

- Underline →   `Compose_UnderlineName`
  - Context: Compose window, formatting toolbar: screen reader name of the Underline button. The visible text is Compose_UnderlineButton, one letter.
- Underline →   `Compose_UnderlineTip`
  - Context: Compose window, formatting toolbar: tooltip of the Underline button. Windows adds the shortcut after it in parentheses.
  - Earlier proposal: Onderstrepen

### MainVm: No active client-side rules

- Open Rules Manager →   `MainWindow_OpenRulesManagerHelp`
  - Context: Main window: screen reader help text. Used in: MainStatusBar, Button. HelpText for the control labeled MainVm_NoActiveRules, MainVm_RulesCantBeRead, MainVm_SharedMailboxRulesStatus, MainVm_RulesStatus, MainVm_RulesStatusMatched, MainVm_RulesStatusMatchedNotRun or MainVm_RulesStatusNotRun: the status bar button's text and name, set from code.
- No active client-side rules →   `MainVm_NoActiveRules`
  - Context: Status bar: rules summary when no rule is turned on.
  - Earlier proposal: Geen actieve regels in QuickMail
- Client-side rules can't be read →   `MainVm_RulesCantBeRead`
  - Context: Status bar: rules summary when the rules file can't be read.
  - Earlier proposal: Regels die alleen in QuickMail werken kunnen niet worden gelezen
- Rules for this shared mailbox are managed in Outlook →   `MainVm_SharedMailboxRulesStatus`
  - Context: Status bar: rules summary in a shared mailbox's folders.
  - Earlier proposal: Regels voor dit gedeelde postvak beheer je in Outlook

### MainVm: No updates available — running version {0}

- Press Enter to open the release page in your browser →   `MainWindow_PressEnterToOpenTheReleaseTip`
  - Context: Main window: tooltip. Used in: MainStatusBar, Button. HelpText for the control labeled MainVm_NoUpdates or MainVm_UpdateAvailable: the status bar's update button, whose text is set from code.
- No updates available — running version {0} →   `MainVm_NoUpdates`
  - Placeholders stay as they are: {0} is the running version number.
  - Context: Help menu item when no update is available. {0} is the running version number.
  - Earlier proposal: Geen updates beschikbaar. Je gebruikt versie {0}.
- Update available: v{0} →   `MainVm_UpdateAvailable`
  - Placeholders stay as they are: {0} is the new version number.
  - Context: Help menu item and status bar button when an update is available. {0} is the new version number.
  - Earlier proposal: Update beschikbaar: v{0}

### MainWindow: Sync: 7 Days

- Sync: 1 Year →   `MainVm_Sync1Year`
  - Context: Main window: label showing how much mail is synced.
- Sync: 30 Days →   `MainVm_Sync30Days`
  - Context: Main window: label showing how much mail is synced.
- Sync: 6 Months →   `MainVm_Sync6Months`
  - Context: Main window: label showing how much mail is synced.
- Sync: All →   `MainVm_SyncAll`
  - Context: Main window: label showing how much mail is synced (all of it).
- Choose how many days of mail to sync →   `MainWindow_ChooseHowManyDaysOfMailTip`
  - Context: Main window: tooltip. Used in: Main toolbar, Button.
- Last _1 Year →   `MainWindow_Last1Year`
  - Context: Main window. Used in: Main menu > View > Sync Range, MenuItem. The underscore marks the access key; it must be unique among its neighbors. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
- Last _1 Year (365 Days) →   `MainWindow_Last1Year365Days`
  - Context: Main window. Used in: Main toolbar > Sync range, MenuItem. The underscore marks the access key; it must be unique among its neighbors. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
- Last _6 Months (180 Days) →   `MainWindow_Last6Months180Days`
  - Context: Main window. Used in: Main toolbar > Sync range, MenuItem. The underscore marks the access key; it must be unique among its neighbors. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
- Sync: 7 Days →   `MainVm_Sync7Days`
  - Context: Main window: label showing how much mail is synced.
  - Earlier proposal: Synchroniseren: 7 dagen
- _All Mail →   `MainWindow_AllMail`
  - Context: Main window. Used in: Main menu > View > Sync Range, MenuItem; Main toolbar > Sync range, MenuItem. The underscore marks the access key; it must be unique in every menu listed. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
  - Earlier proposal: _Alle e-mail
- Last _30 Days →   `MainWindow_Last30Days`
  - Context: Main window. Used in: Main menu > View > Sync Range, MenuItem; Main toolbar > Sync range, MenuItem. The underscore marks the access key; it must be unique in every menu listed. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
  - Earlier proposal: Afgelopen _30 dagen
- Last _6 Months →   `MainWindow_Last6Months`
  - Context: Main window. Used in: Main menu > View > Sync Range, MenuItem. The underscore marks the access key; it must be unique among its neighbors. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
  - Earlier proposal: Afgelopen _6 maanden
- Last _7 Days →   `MainWindow_Last7Days`
  - Context: Main window. Used in: Main menu > View > Sync Range, MenuItem; Main toolbar > Sync range, MenuItem. The underscore marks the access key; it must be unique in every menu listed. Its heading is MainWindow_SyncRange or MainWindow_SyncRangeName: the View menu's Sync Range submenu and the toolbar button's menu, which are one language together.
  - Earlier proposal: Afgelopen _7 dagen
- S_ync Range →   `MainWindow_SyncRange`
  - Context: Main window. Used in: Main menu > View, MenuItem. The underscore marks the access key; it must be unique among its neighbors.
  - Earlier proposal: S_ynchronisatieperiode
- Sync range →   `MainWindow_SyncRangeName`
  - Context: Main window: screen reader name. Used in: Main toolbar, Button; Main toolbar, ContextMenu. The button's visible text is MainVm_Sync7Days, MainVm_Sync30Days, MainVm_Sync6Months, MainVm_Sync1Year or MainVm_SyncAll, set from code.
  - Earlier proposal: Synchronisatieperiode

### MainWindow: View: Conversations

- View mode →   `MainWindow_ViewModeName`
  - Context: Main window: screen reader name. Used in: Main toolbar, Button; Main toolbar, ContextMenu. The button's visible text is MainVm_ViewMessages, MainVm_ViewConversations, MainVm_ViewFrom or MainVm_ViewTo, set from code.
- View: Conversations →   `MainVm_ViewConversations`
  - Context: Main window: label of the current view mode.
  - Earlier proposal: Weergave: Gesprekken

### MainWindow: Close

- Close these results and go back →   `MainWindow_CloseTheseResultsAndGoBackHelp`
  - Context: Main window: screen reader help text. Used in: Button.
- Close these results and go back →   `MainWindow_CloseTheseResultsAndGoBackTip`
  - Context: Main window: tooltip. Used in: Button.
- Close →   `MainWindow_Close`
  - Context: Main window. Used in: Button.
  - Earlier proposal: Sluiten
- Close search results →   `MainWindow_CloseSearchResultsName`
  - Context: Main window: screen reader name. Used in: Button. The same words as MainWindow_Close, without the underscore or the ellipsis.
  - Earlier proposal: Zoekresultaten sluiten

### MainWindow: Delete

- Delete message →   `MainWindow_DeleteMessageName`
  - Context: Main window: screen reader name. Used in: Main toolbar, Button. The same words as MainWindow_Delete2, without the underscore or the ellipsis.
- Delete →   `MainWindow_DeleteTip`
  - Context: Main window: tooltip. Used in: Main toolbar, Button.
  - Earlier proposal: Verwijderen

### MainWindow: Folders

- Folder list →   `MainWindow_FolderListName`
  - Context: Main window: screen reader name. Used in: TreeView. Its heading is MainWindow_Folders, shown just above the tree.
- Folders →   `MainWindow_Folders`
  - Context: Main window. Used in: TextBlock.
  - Earlier proposal: Mappen

### MainWindow: Search messages

- Search the messages in this folder. Escape to clear. →   `MainWindow_SearchTheMessagesInThisFolderTip`
  - Context: Main window: tooltip. Used in: TextBox.
- Search messages →   `MainWindow_SearchMessagesName`
  - Context: Main window: screen reader name. Used in: TextBox.
  - Earlier proposal: Berichten zoeken

### MessageSaveUi: Save

- Yes replaces them. No keeps both, saving new copies beside them. Cancel saves nothing. →   `MessageSaveUi_ReplaceChoices`
  - Context: Save, question box: the last paragraph. Yes, No and Cancel name the box's buttons, which Windows labels in its own display language; use the words Windows uses for them in your language. Translate it together with MessageSaveUi_Caption.
- You can save them as a text file, web page, or PDF instead. Choose another format? →   `MessageSaver_TryAnotherFormat_Other`
  - Plural: used for any other count. The singular is `MessageSaver_TryAnotherFormat_One`.
  - Context: Save in the original format, question box: the last paragraph, when more than one original could not be saved. It leaves the number out. Translate it together with MessageSaveUi_Caption.
- Save →   `MessageSaveUi_Caption`
  - Context: Save and Save As: title of the question boxes about copies already saved and about choosing another format.
  - Earlier proposal: Opslaan

### MessageSaver: The original of this message could not be saved.

- The server returned an empty message. →   `MessageSaver_EmptyMessage`
  - Context: Save in the original format: the reason the original could not be saved when the server sent nothing, in MessageSaver_ExplainOriginalFailure's question and the status line. Translate it together with MessageSaver_OriginalNotSaved.
- You can save it as a text file, web page, or PDF instead. Choose another format? →   `MessageSaver_TryAnotherFormat_One`
  - Singular: used when the count is 1. The plural is `MessageSaver_TryAnotherFormat_Other`.
  - Context: Save in the original format, question box: the last paragraph, when one original could not be saved. The box's buttons are Yes and No, which Windows labels in its own display language. Translate it together with MessageSaver_TryAnotherFormat_Other.
- The original of this message could not be saved. →   `MessageSaver_OriginalNotSaved`
  - Context: Save in the original format, question box: the first sentence when one message's original could not be saved. A reason sentence follows, then MessageSaver_TryAnotherFormat_One. Translate it together with MessageSaver_TryAnotherFormat_One and MessageSaveUi_Caption.
  - Earlier proposal: Het origineel van dit bericht kon niet worden opgeslagen.
- QuickMail cannot reach the server right now, and the original message is only on the server. →   `MessageSaver_ServerUnreachable`
  - Context: Save in the original format: the reason the original could not be saved, after MessageSaver_OriginalNotSaved or the others in the same question. Translate it together with MessageSaver_OriginalNotSaved.
  - Earlier proposal: QuickMail kan de server nu niet bereiken, en het oorspronkelijke bericht staat alleen op de server.

### RowField: New

- Fwd →   `MailMessage_StatusForwarded`
  - Context: Message list, Status column: shown for a forwarded message, short for Forwarded. Keep it short. Translate it together with RowSpeech_Messages_Other.
- Waiting →   `Outbox_Waiting`
  - Context: Message list, Outbox folder: a row's state when nothing more is known. Translate it together with Outbox_WaitingToSend.
- messages →   `RowField_UnitMessages`
  - Context: Message List Fields window: the shipped word of the message count field, shown in its Spoken as box. Use the word in RowSpeech_Messages_Other. Translate it together with RowSpeech_Messages_Other.
- attachments →   `RowField_WordAttachments`
  - Context: Message list rows: said for a message with attachments. Translate it together with RowSpeech_Messages_Other.
- forwarded →   `RowField_WordForwarded`
  - Context: Message list rows: said for a forwarded message. Translate it together with RowSpeech_Messages_Other.
- mailing list →   `RowField_WordMailingList`
  - Context: Message list rows: said for a message from a mailing list. Translate it together with RowSpeech_Messages_Other.
- not forwarded →   `RowField_WordNotForwarded`
  - Context: Message list rows: said for a message not forwarded, when the forwarded field is set to speak always. Translate it together with RowSpeech_Messages_Other.
- not replied →   `RowField_WordNotReplied`
  - Context: Message list rows: said for a message not replied to, when the replied field is set to speak always. Translate it together with RowSpeech_Messages_Other.
- replied →   `RowField_WordReplied`
  - Context: Message list rows: said for a message replied to. Translate it together with RowSpeech_Messages_Other.
- watched →   `RowField_WordWatched`
  - Context: Message list rows: said for a message in a watched conversation. Translate it together with RowSpeech_Messages_Other.
- {0}: {1} →   `RowSpeech_LabeledValue`
  - Placeholders such as {0} stay as they are.
  - Context: Message list rows, with field labels on: one field as it is spoken, {0} the field's label (RowField_Label* or a label the user chose) and {1} its value, such as "From: Ana". Translate it together with RowSpeech_Messages_Other.
- {0} of {1} →   `RowSpeech_OfTotal_Other`
  - Plural: used for any other count. The singular is `RowSpeech_OfTotal_One`.
  - Placeholders stay as they are: {0} is the unread count.
  - Context: Conversation and sender group rows: as RowSpeech_OfTotal_One. {0} is the unread count. Translate it together with RowSpeech_Messages_Other.
- {0} unread →   `RowSpeech_Unread_Other`
  - Plural: used for any other count. The singular is `RowSpeech_Unread_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Conversation and sender group rows: how many messages in the group are unread. Translate it together with RowSpeech_UnreadOfTotal_Other.
- New →   `MailMessage_StatusNew`
  - Context: Message list, Status column: shown for an unread message. Translate it together with MailMessage_StatusReplied and MailMessage_StatusForwarded.
  - Earlier proposal: Nieuw
- Replied →   `MailMessage_StatusReplied`
  - Context: Message list, Status column: shown for a message replied to and not flagged. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Beantwoord
- Waiting for its account to be signed in →   `Outbox_AwaitingSignIn`
  - Context: Message list, Outbox folder: a row's state, in its subject (MainVmParts_OutboxRowSubject) and preview. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Wacht tot het account is aangemeld
- Failed →   `Outbox_Failed`
  - Context: Message list, Outbox folder: a row's state when sending failed and no reason is known. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Mislukt
- Failed: {0} →   `Outbox_FailedReason`
  - Placeholders stay as they are: {0} is the reason.
  - Context: Message list, Outbox folder: a row's state when sending failed. {0} is the reason. Translate it together with Outbox_Failed.
  - Earlier proposal: Mislukt: {0}
- Sending… →   `Outbox_Sending`
  - Context: Message list, Outbox folder: a row's state while it is sent. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Verzenden…
- Uploading draft… →   `Outbox_UploadingDraft`
  - Context: Message list, Outbox folder: a row's state while the draft is uploaded to the account's Drafts folder. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Concept uploaden…
- Waiting to send →   `Outbox_WaitingToSend`
  - Context: Message list, Outbox folder: a row's state while it waits to be sent. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Wacht op verzenden
- Waiting to upload draft →   `Outbox_WaitingToUploadDraft`
  - Context: Message list, Outbox folder: a row's state while a draft waits to be uploaded. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Wacht op uploaden concept
- Attachments →   `RowField_LabelAttachments`
  - Context: Message list rows: the label of the attachments field (shown in Message List Fields as the field's Spoken as word only while labels are on). Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Bijlagen
- Count →   `RowField_LabelCount`
  - Context: Conversation and sender group rows: the label of the message count field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Aantal
- Date →   `RowField_LabelDate`
  - Context: Message list rows: the label said before the date while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Datum
- Flag →   `RowField_LabelFlag`
  - Context: Message list rows: the label said before the flag's name while Speak field labels is on ("Flag: Follow up"). Translate it together with RowSpeech_Messages_Other: the words of one row are one language.
  - Earlier proposal: Vlag
- Folder →   `RowField_LabelFolder`
  - Context: Message list rows: the label said before the folder a message is in while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Map
- Forwarded →   `RowField_LabelForwarded`
  - Context: Message list rows: the label of the forwarded field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Doorgestuurd
- From →   `RowField_LabelFrom`
  - Context: Message list rows: the label said before the sender while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Van
- Mailing list →   `RowField_LabelMailingList`
  - Context: Message list rows: the label of the mailing list field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Mailinglijst
- Newest subject →   `RowField_LabelNewestSubject`
  - Context: Sender group rows: the label said before the newest message's subject while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Nieuwste onderwerp
- Preview →   `RowField_LabelPreview`
  - Context: Message list rows: the label said before the start of the message while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Voorbeeld
- Read state →   `RowField_LabelReadState`
  - Context: Message list rows: the label of the unread field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Leesstatus
- Replied →   `RowField_LabelReplied`
  - Context: Message list rows: the label of the replied field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Beantwoord
- Status →   `RowField_LabelStatus`
  - Context: Message list rows: the label said before the read status word while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Status
- Subject →   `RowField_LabelSubject`
  - Context: Message list rows: the label said before the subject while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Onderwerp
- To →   `RowField_LabelTo`
  - Context: Message list rows: the label said before the recipients while Speak field labels is on. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Aan
- Unread →   `RowField_LabelUnread`
  - Context: Conversation and sender group rows: the label of the unread fields. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Ongelezen
- Watched →   `RowField_LabelWatched`
  - Context: Message list rows: the label of the watched field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Gevolgd
- unread →   `RowField_UnitUnread`
  - Context: Message List Fields window: the shipped word of the unread count fields, shown in their Spoken as box. Use the word in RowSpeech_Unread_Other. Translate it together with RowSpeech_Unread_Other.
  - Earlier proposal: ongelezen
- Has unread →   `RowField_WordHasUnread`
  - Context: Conversation and sender group rows: said for a group with unread mail. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: Heeft ongelezen
- read →   `RowField_WordRead`
  - Context: Message list rows: said for a read message, by the read status field, and by the unread field when set to speak always. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: gelezen
- unread →   `RowField_WordUnread`
  - Context: Message list rows: said for an unread message, by the unread field and the read status field. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: ongelezen
- {0} message →   `RowSpeech_Messages_One`
  - Singular: used when the count is 1. The plural is `RowSpeech_Messages_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Conversation and sender group rows: how many messages the group holds (1). A word the user chooses in Message List Fields replaces the whole phrase's word. Translate it together with RowSpeech_Messages_Other.
  - Earlier proposal: {0} bericht
- {0} messages →   `RowSpeech_Messages_Other`
  - Plural: used for any other count. The singular is `RowSpeech_Messages_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Conversation and sender group rows: how many messages the group holds. Translate it together with RowSpeech_Unread_Other, MailMessage_StatusNew and Outbox_Waiting.
  - Earlier proposal: {0} berichten

### Settings: Turned off in Windows startup apps settings, so Windows will

- Start QuickMail automatically when I sign in to Windows →   `Settings_StartQuickMailAutomaticallyWhenISignName`
  - Context: Settings window, Startup tab, Windows Sign-In group: screen reader name of the check box. Use the same words as Settings_StartQuickMailAutomaticallyWhenISign, without the underscore.
- Turned off in Windows startup apps settings, so Windows will not start QuickMail. Checking this turns it back on. →   `SettingsVm_LaunchAtSignInDisabledInWindows`
  - Context: Settings, Startup: help text under the start-at-sign-in check box when QuickMail's startup entry is turned off in Windows Settings, Apps, Startup. HelpText for the control labeled Settings_StartQuickMailAutomaticallyWhenISignName, set from code when Windows has turned the setting off.
  - Earlier proposal: Uitgezet in de Windows-instellingen voor opstart-apps, dus Windows start QuickMail niet. Als je dit aanvinkt, gaat het weer aan.

### Settings: All of QuickMail's own screen reader announcements. When off

- Enable custom _announcements →   `Settings_EnableCustomAnnouncements`
  - Context: Settings window, General tab, Screen Reader Announcements group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- All of QuickMail's own screen reader announcements. When off, only native control announcements are spoken. →   `Settings_AllOfQuickMailSOwnScreenHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the check box.
  - Earlier proposal: Alle eigen schermlezermeldingen van QuickMail. Als dit uit staat, hoor je alleen wat de schermlezer zelf over de bedieningselementen zegt.

### Settings: Background loading and sync progress

- Announce loading and sync _status →   `Settings_AnnounceLoadingAndSyncStatus`
  - Context: Settings window, General tab, Screen Reader Announcements group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- Background loading and sync progress →   `Settings_BackgroundLoadingAndSyncProgressHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the check box.
  - Earlier proposal: Voortgang van laden en synchroniseren op de achtergrond

### Settings: Checks each account's inbox at startup, whatever folder you

- Every account's inbox →   `Settings_EveryAccountSInboxName`
  - Context: Settings window, Startup tab, Startup Sync group: screen reader name of the radio button. Use the same words as Settings_EveryAccountSInbox, without the underscore.
- Checks each account's inbox at startup, whatever folder you open in. →   `Settings_ChecksEachAccountSInboxAtHelp`
  - Context: Settings window, Startup tab, Startup Sync group: screen reader help text (description) of the radio button.
  - Earlier proposal: Controleert bij het starten het Postvak IN van elk account, in welke map je ook opent.

### Settings: Checks every folder on every account before settling. Slowes

- Every folder →   `Settings_EveryFolderName`
  - Context: Settings window, Startup tab, Startup Sync group: screen reader name of the radio button. Use the same words as Settings_EveryFolder, without the underscore.
- Checks every folder on every account before settling. Slowest start, and how QuickMail behaved before this setting existed. →   `Settings_ChecksEveryFolderOnEveryAccountHelp`
  - Context: Settings window, Startup tab, Startup Sync group: screen reader help text (description) of the radio button.
  - Earlier proposal: Controleert alle mappen van alle accounts. Langzaamste start; zo werkte QuickMail voordat deze instelling bestond.

### Settings: Each suggestion is preceded by its number, for example: 1: t

- Just suggestions →   `Settings_JustSuggestionsName`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader name of the radio button. Use the same words as Settings_JustSuggestions, without the underscore. Its heading is Settings_SpellingSuggestionsVerbosity, shown above the choices.
- Numbers with suggestions →   `Settings_NumbersWithSuggestionsName`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader name of the radio button. Use the same words as Settings_NumbersWithSuggestions, without the underscore. Its heading is Settings_SpellingSuggestionsVerbosity, shown above the choices.
- Each suggestion is preceded by its number, for example: 1: the, 2: then, 3: them →   `Settings_EachSuggestionIsPrecededByItsHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the radio button.
  - Earlier proposal: Elke suggestie begint met een nummer, bijvoorbeeld: 1: de, 2: den, 3: dan
- Spelling Suggestions Verbosity →   `Settings_SpellingSuggestionsVerbosity`
  - Context: Settings window, General tab, Screen Reader Announcements group: explanatory text.
  - Earlier proposal: Hoeveel er bij spellingsuggesties wordt voorgelezen
- Suggestions are read without numbers, for example: the, then, them →   `Settings_SuggestionsAreReadWithoutNumbersForHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the radio button.
  - Earlier proposal: Suggesties worden zonder nummers voorgelezen, bijvoorbeeld: de, den, dan

### Settings: Fastest start. Checks only the folders your startup folder s

- Just my startup folder →   `Settings_JustMyStartupFolderName`
  - Context: Settings window, Startup tab, Startup Sync group: screen reader name of the radio button. Its visible text is Settings_JustMyStartupFolderRecommended; keep this a short label.
- Fastest start. Checks only the folders your startup folder shows. If that is All Mail, this checks everything. →   `Settings_FastestStartChecksOnlyTheFoldersHelp`
  - Context: Settings window, Startup tab, Startup Sync group: screen reader help text (description) of the radio button.
  - Earlier proposal: Snelste start. Controleert alleen de mappen die je startmap toont. Is dat Alle e-mail, dan wordt alles gecontroleerd.

### Settings: Instructional hints, such as how to use the search box

- Announce _hints and instructions →   `Settings_AnnounceHintsAndInstructions`
  - Context: Settings window, General tab, Screen Reader Announcements group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- Instructional hints, such as how to use the search box →   `Settings_InstructionalHintsSuchAsHowToHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the check box.
  - Earlier proposal: Uitleg, bijvoorbeeld hoe je het zoekvak gebruikt

### Settings: Message then timestamp — easier to scan since the log is alr

- Action first →   `Settings_ActionFirstName`
  - Context: Settings window, Advanced tab, Log Format group: screen reader name of the radio button. Its visible text is Settings_ActionFirstRecommended; keep this a short label.
- Message then timestamp — easier to scan since the log is already chronological. →   `Settings_MessageThenTimestampEasierToScanHelp`
  - Context: Settings window, Advanced tab, Log Format group: screen reader help text (description) of the radio button.
  - Earlier proposal: Eerst de melding, dan het tijdstip. Makkelijker te doorzoeken, omdat het logboek al op tijd staat.

### Settings: Opens each message in its own window.

- Window →   `Settings_WindowName`
  - Context: Settings window, Windowing tab, Message Open Mode group: screen reader name of the radio button. Use the same words as Settings_Window, without the underscore.
- Opens each message in its own window. →   `Settings_OpensEachMessageInItsOwnHelp`
  - Context: Settings window, Windowing tab, Message Open Mode group: screen reader help text (description) of the radio button.
  - Earlier proposal: Opent elk bericht in een eigen venster.

### Settings: Opens messages in a tab strip above the message list.

- Tab →   `Settings_TabName`
  - Context: Settings window, Windowing tab, Message Open Mode group: screen reader name of the radio button. Use the same words as Settings_Tab, without the underscore.
- Opens messages in a tab strip above the message list. →   `Settings_OpensMessagesInATabStripHelp`
  - Context: Settings window, Windowing tab, Message Open Mode group: screen reader help text (description) of the radio button.
  - Earlier proposal: Opent berichten in tabbladen boven de berichtenlijst.

### Settings: Opens messages in the reading pane below the message list. T

- Reading pane →   `Settings_ReadingPaneName`
  - Context: Settings window, Windowing tab, Message Open Mode group: screen reader name of the radio button. Its visible text is Settings_ReadingPaneDefault; keep this a short label.
- Opens messages in the reading pane below the message list. This is the default behaviour. →   `Settings_OpensMessagesInTheReadingPaneHelp`
  - Context: Settings window, Windowing tab, Message Open Mode group: screen reader help text (description) of the radio button.
  - Earlier proposal: Opent berichten in het leesvenster onder de berichtenlijst. Dit is de standaard.

### Settings: Outcomes such as search result counts, copy confirmations, a

- Announce action _results →   `Settings_AnnounceActionResults`
  - Context: Settings window, General tab, Screen Reader Announcements group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- Outcomes such as search result counts, copy confirmations, and reaching the top or bottom of the message list →   `Settings_OutcomesSuchAsSearchResultCountsHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the check box.
  - Earlier proposal: Uitkomsten zoals het aantal zoekresultaten, bevestigingen van kopiëren, en het begin of einde van de berichtenlijst

### Settings: Suggestions are read when a misspelling is announced

- Announce spelling _suggestions →   `Settings_AnnounceSpellingSuggestions`
  - Context: Settings window, General tab, Screen Reader Announcements group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- Suggestions are read when a misspelling is announced →   `Settings_SuggestionsAreReadWhenAMisspellingHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the check box.
  - Earlier proposal: Suggesties worden voorgelezen als een spelfout wordt gemeld

### Settings: Timestamp then message — the original log format.

- Time first →   `Settings_TimeFirstName`
  - Context: Settings window, Advanced tab, Log Format group: screen reader name of the radio button. Use the same words as Settings_TimeFirst, without the underscore.
- Timestamp then message — the original log format. →   `Settings_TimestampThenMessageTheOriginalLogHelp`
  - Context: Settings window, Advanced tab, Log Format group: screen reader help text (description) of the radio button.
  - Earlier proposal: Eerst het tijdstip, dan de melding. De oorspronkelijke opmaak.

### Settings: Turn off if the message stalls or a screen reader misreads l

- Check spelling as I t_ype →   `Settings_CheckSpellingAsIType`
  - Context: Settings window, General tab, Composing group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- Turn off if the message stalls or a screen reader misreads lines after you paste long text. Check Spelling (F7) and Next Misspelling (Ctrl+F7) still work. Applies to messages you open afterwards. →   `Settings_TurnOffIfTheMessageStallsHelp`
  - Context: Settings window, General tab, Composing group: screen reader help text (description) of the check box. Key names (Ctrl, Shift, Enter, F7 and so on) as Windows shows them; keep the keys as written. Names of other settings, tabs, menus and commands in this text must match how they are translated where they appear.
  - Earlier proposal: Zet dit uit als het bericht hapert of een schermlezer regels verkeerd voorleest nadat je lange tekst hebt geplakt. Spelling controleren (F7) en Volgende spelfout (Ctrl+F7) blijven werken. Geldt voor berichten die je daarna opent.

### Settings: When the caret moves into a misspelled word. Ctrl+F7 and Ctr

- Announce spelling errors while _navigating →   `Settings_AnnounceSpellingErrorsWhileNavigating`
  - Context: Settings window, General tab, Screen Reader Announcements group: check box. The underscore marks the access key. Access keys on one tab work only while that tab shows, so it must be unique among the access keys on the General tab and must not match Save or Cancel.
- When the caret moves into a misspelled word. Ctrl+F7 and Ctrl+Shift+F7 always announce spelling regardless of this setting →   `Settings_WhenTheCaretMovesIntoAHelp`
  - Context: Settings window, General tab, Screen Reader Announcements group: screen reader help text (description) of the check box. Key names (Ctrl, Shift, Enter, F7 and so on) as Windows shows them; keep the keys as written.
  - Earlier proposal: Als de cursor in een verkeerd gespeld woord komt. Ctrl+F7 en Ctrl+Shift+F7 melden spelling altijd, wat deze instelling ook is.

### Settings: Sound events:

- Sound events →   `Settings_SoundEventsName`
  - Context: Settings window, Sounds tab: screen reader name of the list. Use the same words as Settings_SoundEvents, without the underscore and the colon. Also used by the Sound Tutorial window (Help, Sound Tutorial) as the screen reader name of its list of events, whose label is SoundTutorial_SoundEvents.
- Sound events: →   `SoundTutorial_SoundEvents`
  - Context: Sound Tutorial window: label of the list of events. No access key: focus starts in the list, and letters typed there jump to an event.
  - Earlier proposal: Geluidsgebeurtenissen:

### SoundCatalog: None

- {0}: {1} →   `SettingsVm_SoundRow`
  - Placeholders stay as they are: {0} is the event; {1} is its sound.
  - Context: Settings, Sounds: an event's row in the list, its screen reader name. {0} is the event; {1} is its sound. The visible text is SoundCatalog_EventMessageSent, SoundCatalog_EventMessageQueued, SoundCatalog_EventSendFailed, SoundCatalog_EventNewMail, SoundCatalog_EventWatchedMail, SoundCatalog_EventActionFailed, SoundCatalog_EventConnectionLost, SoundCatalog_EventConnectionRestored, SoundCatalog_EventCalendarReminder, SoundCatalog_EventMessageDeleted, SoundCatalog_EventMessageArchived, SoundCatalog_EventMessageMoved, SoundCatalog_EventTrashEmptied, SoundCatalog_EventListEnd, SoundCatalog_EventRuleMatched, SoundCatalog_EventAddressSuggestions, SoundCatalog_EventAddressInserted; its sound uses the same words as SoundCatalog_SoundSent, SoundCatalog_SoundQueued, SoundCatalog_SoundFailed, SoundCatalog_SoundArrived, SoundCatalog_SoundAttention, SoundCatalog_SoundError, SoundCatalog_SoundDisconnected, SoundCatalog_SoundConnected, SoundCatalog_SoundReminder, SoundCatalog_SoundRemoved, SoundCatalog_SoundFiled, SoundCatalog_SoundMoved, SoundCatalog_SoundEmptied, SoundCatalog_SoundEdge, SoundCatalog_SoundMatched, SoundCatalog_SoundSuggest, SoundCatalog_SoundInserted, SoundCatalog_SoundInPack, SettingsVm_SoundMissing or SettingsVm_SoundNone.
- None →   `SettingsVm_SoundNone`
  - Context: Settings, Sounds: first item of the Sound list, meaning the event plays no sound. Also used as the name of no sound wherever one is shown, such as a rule's Play sound action.
  - Earlier proposal: Geen
- Delete, move, archive or empty trash failed →   `SoundCatalog_EventActionFailed`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Verwijderen, verplaatsen, archiveren of prullenbak legen mislukt
- Address inserted from suggestions →   `SoundCatalog_EventAddressInserted`
  - Context: Settings, Sounds: an event in the list, an address from the suggestions going into the field.
  - Earlier proposal: Adres ingevoegd uit suggesties
- Address suggestions appeared →   `SoundCatalog_EventAddressSuggestions`
  - Context: Settings, Sounds: an event in the list, the address suggestions showing below a To, Cc, Bcc or Invite field while typing.
  - Earlier proposal: Adressuggesties verschenen
- Calendar reminder →   `SoundCatalog_EventCalendarReminder`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Agendaherinnering
- Connection lost →   `SoundCatalog_EventConnectionLost`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Verbinding verbroken
- Connection restored →   `SoundCatalog_EventConnectionRestored`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Verbinding hersteld
- Reached the end of a list →   `SoundCatalog_EventListEnd`
  - Context: Settings, Sounds: an event in the list, pressing Up or Home at the top of the message list, or Down or End at the bottom.
  - Earlier proposal: Einde van een lijst bereikt
- Message archived →   `SoundCatalog_EventMessageArchived`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Bericht gearchiveerd
- Message deleted →   `SoundCatalog_EventMessageDeleted`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Bericht verwijderd
- Message moved →   `SoundCatalog_EventMessageMoved`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Bericht verplaatst
- Message queued →   `SoundCatalog_EventMessageQueued`
  - Context: Settings, Sounds: an event in the list, a message put in the Outbox to send later.
  - Earlier proposal: Bericht in wachtrij
- New mail →   `SoundCatalog_EventNewMail`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Nieuwe e-mail
- A rule matched →   `SoundCatalog_EventRuleMatched`
  - Context: Settings, Sounds: an event in the list, a mail rule set to the default sound matched new mail. The rule editor's sound list calls it by SettingsVm_DefaultRuleSound.
  - Earlier proposal: Een regel is toegepast
- Send failed →   `SoundCatalog_EventSendFailed`
  - Context: Settings, Sounds: an event in the list, a message that could not be sent.
  - Earlier proposal: Verzenden mislukt
- Trash emptied →   `SoundCatalog_EventTrashEmptied`
  - Context: Settings, Sounds: an event in the list.
  - Earlier proposal: Prullenbak geleegd
- Watched conversation mail →   `SoundCatalog_EventWatchedMail`
  - Context: Settings, Sounds: an event in the list, new mail in a conversation the user watches.
  - Earlier proposal: E-mail in gevolgd gesprek
- Arrived →   `SoundCatalog_SoundArrived`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list, the one New mail plays as it ships.
  - Earlier proposal: Binnengekomen
- Attention →   `SoundCatalog_SoundAttention`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Aandacht
- Connected →   `SoundCatalog_SoundConnected`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Verbonden
- Disconnected →   `SoundCatalog_SoundDisconnected`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Verbroken
- Edge →   `SoundCatalog_SoundEdge`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list, the one Reached the end of a list plays as it ships.
  - Earlier proposal: Rand
- Emptied →   `SoundCatalog_SoundEmptied`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Geleegd
- Error →   `SoundCatalog_SoundError`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Fout
- Failed →   `SoundCatalog_SoundFailed`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Mislukt
- Filed →   `SoundCatalog_SoundFiled`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list, the one Message archived plays as it ships.
  - Earlier proposal: Opgeborgen
- Inserted →   `SoundCatalog_SoundInserted`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Ingevoegd
- Matched →   `SoundCatalog_SoundMatched`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list, the one A rule matched plays as it ships.
  - Earlier proposal: Toegepast
- Moved →   `SoundCatalog_SoundMoved`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Verplaatst
- Queued →   `SoundCatalog_SoundQueued`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Wachtrij
- Reminder →   `SoundCatalog_SoundReminder`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Herinnering
- Removed →   `SoundCatalog_SoundRemoved`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list.
  - Earlier proposal: Verwijderd
- Sent →   `SoundCatalog_SoundSent`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list, the one Message sent plays as it ships.
  - Earlier proposal: Verzonden
- Suggest →   `SoundCatalog_SoundSuggest`
  - Context: Settings, Sounds, and the rule editor: a built-in sound in the Sound list, the one for Address suggestions appeared.
  - Earlier proposal: Suggestie

### SoundSchemeUpdate: Update {0} with the gallery's newer version?

- Add only what's missing →   `SoundSchemeUpdate_AddMissingName`
  - Context: Update Sound Scheme window: screen reader name of the Add only what's missing button. Use the same words as SoundSchemeUpdate_AddMissing, without the underscore. Its help text is the window's explanation, starting with SoundSchemeUpdate_Question.
- Update {0} with the gallery's newer version? →   `SoundSchemeUpdate_Question`
  - Placeholders stay as they are: {0} is the scheme's name.
  - Context: Update Sound Scheme window, and Settings' question box for the same update: first sentence of the explanation; other sentences follow, after a space. Also the start of the HelpText for the control labeled SoundSchemeUpdate_AddMissingName. {0} is the scheme's name.
  - Earlier proposal: {0} bijwerken met de nieuwere versie uit de galerie?

### ViewManager: Activate this view and close the dialog

- _Apply View →   `ViewManager_ApplyView`
  - Context: View Manager window: button that opens the selected view and closes the window. The underscore marks the access key, which must be unique within the group listed above.
- Activate this view and close the dialog →   `ViewManager_ApplyViewTip`
  - Context: View Manager window: tooltip of Apply View.
  - Earlier proposal: Deze weergave gebruiken en het venster sluiten

### ViewManager: Delete this view

- _Delete →   `ViewManager_Delete`
  - Context: View Manager window: button that deletes the selected view. The underscore marks the access key, which must be unique within the group listed above.
- Delete this view →   `ViewManager_DeleteTip`
  - Context: View Manager window: tooltip of Delete.
  - Earlier proposal: Deze weergave verwijderen

### ViewManager: Edit this view's name, shortcut, and options

- _Edit →   `ViewManager_Edit`
  - Context: View Manager window: button that edits the selected view. The underscore marks the access key, which must be unique within the group listed above.
- Edit this view's name, shortcut, and options →   `ViewManager_EditTip`
  - Context: View Manager window: tooltip of Edit.
  - Earlier proposal: Naam, sneltoets en opties van deze weergave bewerken

### ViewManager: Create a new view from current app state

- Save As _New →   `ViewManager_SaveAsNew`
  - Context: View Manager window: button that saves a new view of the folder and options in use now. The underscore marks the access key, which must be unique within the group listed above.
- Create a new view from current app state →   `ViewManager_SaveAsNewTip`
  - Context: View Manager window: tooltip of Save As New.
  - Earlier proposal: Een nieuwe weergave maken van de huidige stand

### ViewManager: Save current app state to this view

- Sa_ve →   `ViewManager_Save`
  - Context: View Manager window, while editing: button that saves the changes. The underscore marks the access key, which must be unique within the group listed above.
- Save current app state to this view →   `ViewManager_SaveTip`
  - Context: View Manager window: tooltip of Save.
  - Earlier proposal: De huidige stand opslaan in deze weergave
