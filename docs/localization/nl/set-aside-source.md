# Dutch set aside in the second mapping pass

Each control below has Dutch for some of its strings but not all. A control's text, name, help text and heading are kept in one language together, so the Dutch for these is set aside until the rest of the control has Dutch. Nothing is lost. For each control, the strings it still needs come first, then the Dutch that was set aside.

### Compose: Bold

Still needed:

- Bold (`Compose_BoldName`)

Set aside:

- Bold (`Compose_BoldTip`): Vet

### Compose: Bullet List

Still needed:

- Bullet list (`Compose_BulletListName`)

Set aside:

- Bullet List (`Compose_BulletListTip`): Lijst met opsommingstekens

### Compose: Italic

Still needed:

- Italic (`Compose_ItalicName`)

Set aside:

- Italic (`Compose_ItalicTip`): Cursief

### Compose: Numbered List

Still needed:

- Numbered list (`Compose_NumberedListName`)

Set aside:

- Numbered List (`Compose_NumberedListTip`): Genummerde lijst

### Compose: Paragraph style

Still needed:

- Paragraph style (Ctrl+Alt+0 to 6, Ctrl+Shift+9) (`Compose_ParagraphStyleTip`)

Set aside:

- Paragraph style (`Compose_ParagraphStyleName`): Alineastijl

### Compose: Strikethrough

Still needed:

- Strikethrough (`Compose_StrikethroughName`)

Set aside:

- Strikethrough (`Compose_StrikethroughTip`): Doorhalen

### Compose: Underline

Still needed:

- Underline (`Compose_UnderlineName`)

Set aside:

- Underline (`Compose_UnderlineTip`): Onderstrepen

### MainVm: No active client-side rules

Still needed:

- Open Rules Manager (`MainWindow_OpenRulesManagerHelp`)

Set aside:

- No active client-side rules (`MainVm_NoActiveRules`): Geen actieve regels in QuickMail
- Client-side rules can't be read (`MainVm_RulesCantBeRead`): Regels die alleen in QuickMail werken kunnen niet worden gelezen
- Rules for this shared mailbox are managed in Outlook (`MainVm_SharedMailboxRulesStatus`): Regels voor dit gedeelde postvak beheer je in Outlook

### MainVm: No updates available — running version {0}

Still needed:

- Press Enter to open the release page in your browser (`MainWindow_PressEnterToOpenTheReleaseTip`)

Set aside:

- No updates available — running version {0} (`MainVm_NoUpdates`): Geen updates beschikbaar. Je gebruikt versie {0}.
- Update available: v{0} (`MainVm_UpdateAvailable`): Update beschikbaar: v{0}

### MainWindow: Sync: 7 Days

Still needed:

- Sync: 1 Year (`MainVm_Sync1Year`)
- Sync: 30 Days (`MainVm_Sync30Days`)
- Sync: 6 Months (`MainVm_Sync6Months`)
- Sync: All (`MainVm_SyncAll`)
- Choose how many days of mail to sync (`MainWindow_ChooseHowManyDaysOfMailTip`)
- Last _1 Year (`MainWindow_Last1Year`)
- Last _1 Year (365 Days) (`MainWindow_Last1Year365Days`)
- Last _6 Months (180 Days) (`MainWindow_Last6Months180Days`)

Set aside:

- Sync: 7 Days (`MainVm_Sync7Days`): Synchroniseren: 7 dagen
- _All Mail (`MainWindow_AllMail`): _Alle e-mail
- Last _30 Days (`MainWindow_Last30Days`): Afgelopen _30 dagen
- Last _6 Months (`MainWindow_Last6Months`): Afgelopen _6 maanden
- Last _7 Days (`MainWindow_Last7Days`): Afgelopen _7 dagen
- S_ync Range (`MainWindow_SyncRange`): S_ynchronisatieperiode
- Sync range (`MainWindow_SyncRangeName`): Synchronisatieperiode

### MainWindow: View: Conversations

Still needed:

- View mode (`MainWindow_ViewModeName`)

Set aside:

- View: Conversations (`MainVm_ViewConversations`): Weergave: Gesprekken

### MainWindow: Close

Still needed:

- Close these results and go back (`MainWindow_CloseTheseResultsAndGoBackHelp`)
- Close these results and go back (`MainWindow_CloseTheseResultsAndGoBackTip`)

Set aside:

- Close (`MainWindow_Close`): Sluiten
- Close search results (`MainWindow_CloseSearchResultsName`): Zoekresultaten sluiten

### MainWindow: Delete

Still needed:

- Delete message (`MainWindow_DeleteMessageName`)

Set aside:

- Delete (`MainWindow_DeleteTip`): Verwijderen

### MainWindow: Folders

Still needed:

- Folder list (`MainWindow_FolderListName`)

Set aside:

- Folders (`MainWindow_Folders`): Mappen

### MainWindow: Search messages

Still needed:

- Search the messages in this folder. Escape to clear. (`MainWindow_SearchTheMessagesInThisFolderTip`)

Set aside:

- Search messages (`MainWindow_SearchMessagesName`): Berichten zoeken

### MessageSaveUi: Save

Still needed:

- Yes replaces them. No keeps both, saving new copies beside them. Cancel saves nothing. (`MessageSaveUi_ReplaceChoices`)
- You can save them as a text file, web page, or PDF instead. Choose another format? (`MessageSaver_TryAnotherFormat_Other`)

Set aside:

- Save (`MessageSaveUi_Caption`): Opslaan

### MessageSaver: The original of this message could not be saved.

Still needed:

- The server returned an empty message. (`MessageSaver_EmptyMessage`)
- You can save it as a text file, web page, or PDF instead. Choose another format? (`MessageSaver_TryAnotherFormat_One`)

Set aside:

- The original of this message could not be saved. (`MessageSaver_OriginalNotSaved`): Het origineel van dit bericht kon niet worden opgeslagen.
- QuickMail cannot reach the server right now, and the original message is only on the server. (`MessageSaver_ServerUnreachable`): QuickMail kan de server nu niet bereiken, en het oorspronkelijke bericht staat alleen op de server.

### RowField: New

Still needed:

- Fwd (`MailMessage_StatusForwarded`)
- Waiting (`Outbox_Waiting`)
- messages (`RowField_UnitMessages`)
- attachments (`RowField_WordAttachments`)
- forwarded (`RowField_WordForwarded`)
- mailing list (`RowField_WordMailingList`)
- not forwarded (`RowField_WordNotForwarded`)
- not replied (`RowField_WordNotReplied`)
- replied (`RowField_WordReplied`)
- watched (`RowField_WordWatched`)
- {0}: {1} (`RowSpeech_LabeledValue`)
- {0} of {1} (`RowSpeech_OfTotal_Other`)
- {0} unread (`RowSpeech_Unread_Other`)

Set aside:

- New (`MailMessage_StatusNew`): Nieuw
- Replied (`MailMessage_StatusReplied`): Beantwoord
- Waiting for its account to be signed in (`Outbox_AwaitingSignIn`): Wacht tot het account is aangemeld
- Failed (`Outbox_Failed`): Mislukt
- Failed: {0} (`Outbox_FailedReason`): Mislukt: {0}
- Sending… (`Outbox_Sending`): Verzenden…
- Uploading draft… (`Outbox_UploadingDraft`): Concept uploaden…
- Waiting to send (`Outbox_WaitingToSend`): Wacht op verzenden
- Waiting to upload draft (`Outbox_WaitingToUploadDraft`): Wacht op uploaden concept
- Attachments (`RowField_LabelAttachments`): Bijlagen
- Count (`RowField_LabelCount`): Aantal
- Date (`RowField_LabelDate`): Datum
- Flag (`RowField_LabelFlag`): Vlag
- Folder (`RowField_LabelFolder`): Map
- Forwarded (`RowField_LabelForwarded`): Doorgestuurd
- From (`RowField_LabelFrom`): Van
- Mailing list (`RowField_LabelMailingList`): Mailinglijst
- Newest subject (`RowField_LabelNewestSubject`): Nieuwste onderwerp
- Preview (`RowField_LabelPreview`): Voorbeeld
- Read state (`RowField_LabelReadState`): Leesstatus
- Replied (`RowField_LabelReplied`): Beantwoord
- Status (`RowField_LabelStatus`): Status
- Subject (`RowField_LabelSubject`): Onderwerp
- To (`RowField_LabelTo`): Aan
- Unread (`RowField_LabelUnread`): Ongelezen
- Watched (`RowField_LabelWatched`): Gevolgd
- unread (`RowField_UnitUnread`): ongelezen
- Has unread (`RowField_WordHasUnread`): Heeft ongelezen
- read (`RowField_WordRead`): gelezen
- unread (`RowField_WordUnread`): ongelezen
- {0} message (`RowSpeech_Messages_One`): {0} bericht
- {0} messages (`RowSpeech_Messages_Other`): {0} berichten

### Settings: Turned off in Windows startup apps settings, so Windows will

Still needed:

- Start QuickMail automatically when I sign in to Windows (`Settings_StartQuickMailAutomaticallyWhenISignName`)

Set aside:

- Turned off in Windows startup apps settings, so Windows will not start QuickMail. Checking this turns it back on. (`SettingsVm_LaunchAtSignInDisabledInWindows`): Uitgezet in de Windows-instellingen voor opstart-apps, dus Windows start QuickMail niet. Als je dit aanvinkt, gaat het weer aan.

### Settings: All of QuickMail's own screen reader announcements. When off

Still needed:

- Enable custom _announcements (`Settings_EnableCustomAnnouncements`)

Set aside:

- All of QuickMail's own screen reader announcements. When off, only native control announcements are spoken. (`Settings_AllOfQuickMailSOwnScreenHelp`): Alle eigen schermlezermeldingen van QuickMail. Als dit uit staat, hoor je alleen wat de schermlezer zelf over de bedieningselementen zegt.

### Settings: Background loading and sync progress

Still needed:

- Announce loading and sync _status (`Settings_AnnounceLoadingAndSyncStatus`)

Set aside:

- Background loading and sync progress (`Settings_BackgroundLoadingAndSyncProgressHelp`): Voortgang van laden en synchroniseren op de achtergrond

### Settings: Checks each account's inbox at startup, whatever folder you 

Still needed:

- Every account's inbox (`Settings_EveryAccountSInboxName`)

Set aside:

- Checks each account's inbox at startup, whatever folder you open in. (`Settings_ChecksEachAccountSInboxAtHelp`): Controleert bij het starten het Postvak IN van elk account, in welke map je ook opent.

### Settings: Checks every folder on every account before settling. Slowes

Still needed:

- Every folder (`Settings_EveryFolderName`)

Set aside:

- Checks every folder on every account before settling. Slowest start, and how QuickMail behaved before this setting existed. (`Settings_ChecksEveryFolderOnEveryAccountHelp`): Controleert alle mappen van alle accounts. Langzaamste start; zo werkte QuickMail voordat deze instelling bestond.

### Settings: Each suggestion is preceded by its number, for example: 1: t

Still needed:

- Just suggestions (`Settings_JustSuggestionsName`)
- Numbers with suggestions (`Settings_NumbersWithSuggestionsName`)

Set aside:

- Each suggestion is preceded by its number, for example: 1: the, 2: then, 3: them (`Settings_EachSuggestionIsPrecededByItsHelp`): Elke suggestie begint met een nummer, bijvoorbeeld: 1: de, 2: den, 3: dan
- Spelling Suggestions Verbosity (`Settings_SpellingSuggestionsVerbosity`): Hoeveel er bij spellingsuggesties wordt voorgelezen
- Suggestions are read without numbers, for example: the, then, them (`Settings_SuggestionsAreReadWithoutNumbersForHelp`): Suggesties worden zonder nummers voorgelezen, bijvoorbeeld: de, den, dan

### Settings: Fastest start. Checks only the folders your startup folder s

Still needed:

- Just my startup folder (`Settings_JustMyStartupFolderName`)

Set aside:

- Fastest start. Checks only the folders your startup folder shows. If that is All Mail, this checks everything. (`Settings_FastestStartChecksOnlyTheFoldersHelp`): Snelste start. Controleert alleen de mappen die je startmap toont. Is dat Alle e-mail, dan wordt alles gecontroleerd.

### Settings: Instructional hints, such as how to use the search box

Still needed:

- Announce _hints and instructions (`Settings_AnnounceHintsAndInstructions`)

Set aside:

- Instructional hints, such as how to use the search box (`Settings_InstructionalHintsSuchAsHowToHelp`): Uitleg, bijvoorbeeld hoe je het zoekvak gebruikt

### Settings: Message then timestamp — easier to scan since the log is alr

Still needed:

- Action first (`Settings_ActionFirstName`)

Set aside:

- Message then timestamp — easier to scan since the log is already chronological. (`Settings_MessageThenTimestampEasierToScanHelp`): Eerst de melding, dan het tijdstip. Makkelijker te doorzoeken, omdat het logboek al op tijd staat.

### Settings: Opens each message in its own window.

Still needed:

- Window (`Settings_WindowName`)

Set aside:

- Opens each message in its own window. (`Settings_OpensEachMessageInItsOwnHelp`): Opent elk bericht in een eigen venster.

### Settings: Opens messages in a tab strip above the message list.

Still needed:

- Tab (`Settings_TabName`)

Set aside:

- Opens messages in a tab strip above the message list. (`Settings_OpensMessagesInATabStripHelp`): Opent berichten in tabbladen boven de berichtenlijst.

### Settings: Opens messages in the reading pane below the message list. T

Still needed:

- Reading pane (`Settings_ReadingPaneName`)

Set aside:

- Opens messages in the reading pane below the message list. This is the default behaviour. (`Settings_OpensMessagesInTheReadingPaneHelp`): Opent berichten in het leesvenster onder de berichtenlijst. Dit is de standaard.

### Settings: Outcomes such as search result counts, copy confirmations, a

Still needed:

- Announce action _results (`Settings_AnnounceActionResults`)

Set aside:

- Outcomes such as search result counts, copy confirmations, and reaching the top or bottom of the message list (`Settings_OutcomesSuchAsSearchResultCountsHelp`): Uitkomsten zoals het aantal zoekresultaten, bevestigingen van kopiëren, en het begin of einde van de berichtenlijst

### Settings: Suggestions are read when a misspelling is announced

Still needed:

- Announce spelling _suggestions (`Settings_AnnounceSpellingSuggestions`)

Set aside:

- Suggestions are read when a misspelling is announced (`Settings_SuggestionsAreReadWhenAMisspellingHelp`): Suggesties worden voorgelezen als een spelfout wordt gemeld

### Settings: Timestamp then message — the original log format.

Still needed:

- Time first (`Settings_TimeFirstName`)

Set aside:

- Timestamp then message — the original log format. (`Settings_TimestampThenMessageTheOriginalLogHelp`): Eerst het tijdstip, dan de melding. De oorspronkelijke opmaak.

### Settings: Turn off if the message stalls or a screen reader misreads l

Still needed:

- Check spelling as I t_ype (`Settings_CheckSpellingAsIType`)

Set aside:

- Turn off if the message stalls or a screen reader misreads lines after you paste long text. Check Spelling (F7) and Next Misspelling (Ctrl+F7) still work. Applies to messages you open afterwards. (`Settings_TurnOffIfTheMessageStallsHelp`): Zet dit uit als het bericht hapert of een schermlezer regels verkeerd voorleest nadat je lange tekst hebt geplakt. Spelling controleren (F7) en Volgende spelfout (Ctrl+F7) blijven werken. Geldt voor berichten die je daarna opent.

### Settings: When the caret moves into a misspelled word. Ctrl+F7 and Ctr

Still needed:

- Announce spelling errors while _navigating (`Settings_AnnounceSpellingErrorsWhileNavigating`)

Set aside:

- When the caret moves into a misspelled word. Ctrl+F7 and Ctrl+Shift+F7 always announce spelling regardless of this setting (`Settings_WhenTheCaretMovesIntoAHelp`): Als de cursor in een verkeerd gespeld woord komt. Ctrl+F7 en Ctrl+Shift+F7 melden spelling altijd, wat deze instelling ook is.

### Settings: Sound events:

Still needed:

- Sound events (`Settings_SoundEventsName`)

Set aside:

- Sound events: (`SoundTutorial_SoundEvents`): Geluidsgebeurtenissen:

### SoundCatalog: None

Still needed:

- {0}: {1} (`SettingsVm_SoundRow`)

Set aside:

- None (`SettingsVm_SoundNone`): Geen
- Delete, move, archive or empty trash failed (`SoundCatalog_EventActionFailed`): Verwijderen, verplaatsen, archiveren of prullenbak legen mislukt
- Address inserted from suggestions (`SoundCatalog_EventAddressInserted`): Adres ingevoegd uit suggesties
- Address suggestions appeared (`SoundCatalog_EventAddressSuggestions`): Adressuggesties verschenen
- Calendar reminder (`SoundCatalog_EventCalendarReminder`): Agendaherinnering
- Connection lost (`SoundCatalog_EventConnectionLost`): Verbinding verbroken
- Connection restored (`SoundCatalog_EventConnectionRestored`): Verbinding hersteld
- Reached the end of a list (`SoundCatalog_EventListEnd`): Einde van een lijst bereikt
- Message archived (`SoundCatalog_EventMessageArchived`): Bericht gearchiveerd
- Message deleted (`SoundCatalog_EventMessageDeleted`): Bericht verwijderd
- Message moved (`SoundCatalog_EventMessageMoved`): Bericht verplaatst
- Message queued (`SoundCatalog_EventMessageQueued`): Bericht in wachtrij
- New mail (`SoundCatalog_EventNewMail`): Nieuwe e-mail
- A rule matched (`SoundCatalog_EventRuleMatched`): Een regel is toegepast
- Send failed (`SoundCatalog_EventSendFailed`): Verzenden mislukt
- Trash emptied (`SoundCatalog_EventTrashEmptied`): Prullenbak geleegd
- Watched conversation mail (`SoundCatalog_EventWatchedMail`): E-mail in gevolgd gesprek
- Arrived (`SoundCatalog_SoundArrived`): Binnengekomen
- Attention (`SoundCatalog_SoundAttention`): Aandacht
- Connected (`SoundCatalog_SoundConnected`): Verbonden
- Disconnected (`SoundCatalog_SoundDisconnected`): Verbroken
- Edge (`SoundCatalog_SoundEdge`): Rand
- Emptied (`SoundCatalog_SoundEmptied`): Geleegd
- Error (`SoundCatalog_SoundError`): Fout
- Failed (`SoundCatalog_SoundFailed`): Mislukt
- Filed (`SoundCatalog_SoundFiled`): Opgeborgen
- Inserted (`SoundCatalog_SoundInserted`): Ingevoegd
- Matched (`SoundCatalog_SoundMatched`): Toegepast
- Moved (`SoundCatalog_SoundMoved`): Verplaatst
- Queued (`SoundCatalog_SoundQueued`): Wachtrij
- Reminder (`SoundCatalog_SoundReminder`): Herinnering
- Removed (`SoundCatalog_SoundRemoved`): Verwijderd
- Sent (`SoundCatalog_SoundSent`): Verzonden
- Suggest (`SoundCatalog_SoundSuggest`): Suggestie

### SoundSchemeUpdate: Update {0} with the gallery's newer version?

Still needed:

- Add only what's missing (`SoundSchemeUpdate_AddMissingName`)

Set aside:

- Update {0} with the gallery's newer version? (`SoundSchemeUpdate_Question`): {0} bijwerken met de nieuwere versie uit de galerie?

### ViewManager: Activate this view and close the dialog

Still needed:

- _Apply View (`ViewManager_ApplyView`)

Set aside:

- Activate this view and close the dialog (`ViewManager_ApplyViewTip`): Deze weergave gebruiken en het venster sluiten

### ViewManager: Delete this view

Still needed:

- _Delete (`ViewManager_Delete`)

Set aside:

- Delete this view (`ViewManager_DeleteTip`): Deze weergave verwijderen

### ViewManager: Edit this view's name, shortcut, and options

Still needed:

- _Edit (`ViewManager_Edit`)

Set aside:

- Edit this view's name, shortcut, and options (`ViewManager_EditTip`): Naam, sneltoets en opties van deze weergave bewerken

### ViewManager: Create a new view from current app state

Still needed:

- Save As _New (`ViewManager_SaveAsNew`)

Set aside:

- Create a new view from current app state (`ViewManager_SaveAsNewTip`): Een nieuwe weergave maken van de huidige stand

### ViewManager: Save current app state to this view

Still needed:

- Sa_ve (`ViewManager_Save`)

Set aside:

- Save current app state to this view (`ViewManager_SaveTip`): De huidige stand opslaan in deze weergave
