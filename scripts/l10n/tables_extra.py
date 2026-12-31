# Extra prefix -> gist file tables, added after AREA_FILES / LETTER_FILES in match_resx.py.
# A prefix is linked only to the file (and, in the files that hold several windows, the section)
# whose window it is. LETTER_FILES decides whose proposed access letter applies. "file#Heading"
# means only the "## Heading" section of that file. AREA_FILES (the same plus that window's
# message files) breaks ties between different Dutch for the same English.
def _s(f, *heads):
    return tuple(f"{f}#{h}" for h in heads)


_WINDOWS = {
    # new message window: menus, fields, attachment menu (the whole of ui-03)
    ("Compose_", "ComposeVm_", "ComposeFormat_", "ComposeAddress_", "ComposeImage_"): (("ui-03",), ("ui-14", "ui-19")),
    # ui-08
    ("MessageWindow_", "MessageWindowVm_", "OpenedMessage_", "MessageBody_"): (_s("ui-08", "Bericht in eigen venster"), ("ui-16",)),
    ("AddressBook_", "AddressBookVm_"): (_s("ui-08", "Adresboek"), ("ui-15", "ui-16")),
    ("GroupManager_", "GroupManagerVm_", "Groups_"): (_s("ui-08", "Groepen beheren"), ("ui-15", "ui-16")),
    ("GrabAddresses_",): (_s("ui-08", "Adressen toevoegen aan adresboek"), ("ui-16",)),
    # ui-09
    ("Rules_", "RulesVm_"): (_s("ui-09", "Regels", "Regel bewerken"), ("ui-15",)),
    ("ServerRule_", "ServerRules_"): (_s("ui-09", "Regel bewerken"), ("ui-15",)),
    ("EventEditor_", "EventEditorVm_", "RecurrenceRule_", "EventAttendee_"): (_s("ui-09", "Afspraak bewerken"), ("ui-15", "ui-19")),
    ("AdvancedSearch_", "AdvancedSearchVm_"): (_s("ui-09", "Geavanceerd zoeken"), ("ui-15", "ui-17")),
    ("GoToDate_", "GoToDateVm_"): (_s("ui-09", "Naar datum gaan"), ("ui-16",)),
    # ui-10
    ("RowFields_", "RowFieldsVm_", "RowField_"): (_s("ui-10", "Velden in berichtenlijst"), ("ui-16",)),
    ("ViewManager_", "ViewManagerVm_"): (_s("ui-10", "Weergaven beheren"), ("ui-16",)),
    ("FlagManager_", "FlagManagerVm_"): (_s("ui-10", "Vlaggen beheren"), ("ui-16",)),
    ("FlagPicker_",): (_s("ui-10", "Vlag kiezen"), ("ui-16",)),
    ("ThemeManager_", "ThemeManagerVm_"): (_s("ui-10", "Thema's beheren"), ("ui-16", "ui-20")),
    ("WatchedConversations_", "WatchedConversationsVm_"): (_s("ui-10", "Gevolgde gesprekken"), ("ui-16",)),
    ("TabList_", "Tabs_", "MessageListTab_", "MessageTab_"): (_s("ui-10", "Geopende tabbladen"), ("ui-16",)),
    # ui-07 (accounts); AddAccount_ keeps its existing whole-file link
    ("AccountManager_", "AccountManagerVm_"): (_s("ui-07", "Velden die in Accounts beheren en Account toevoegen allebei staan", "Accounts beheren"), ("ui-15", "ui-19")),
    ("SharedMailbox_", "SharedMailboxVm_"): (_s("ui-07", "Gedeeld postvak toevoegen"), ("ui-15", "ui-19")),
    ("AdminConsent_",): (_s("ui-07", "Beheerderstoestemming"), ("ui-15", "ui-19")),
    # ui-11 (small dialogs, one section each)
    ("ImageDescription_",): (_s("ui-11", "Afbeeldingsbeschrijving"), ("ui-14",)),
    ("ForwardAttachment_",): (_s("ui-11", "Bijlagen meesturen"), ()),
    ("ReportBug_", "ReportBugVm_"): (_s("ui-11", "Fout melden"), ("ui-16",)),
    ("SoundSchemeUpdate_",): (_s("ui-11", "Geluidsschema bijwerken"), ("ui-06", "ui-20")),
    ("SoundSchemeName_",): (_s("ui-11", "Naam van geluidsschema"), ("ui-06", "ui-20")),
    ("SoundGallery_", "SoundGalleryVm_"): (_s("ui-11", "Galerie met geluidsschema's"), ("ui-06", "ui-20")),
    ("ExportSettings_", "ExportSettingsVm_"): (_s("ui-11", "Instellingen exporteren"), ("ui-16", "ui-20")),
    ("ImportSettings_", "ImportSettingsVm_"): (_s("ui-11", "Instellingen importeren"), ("ui-16", "ui-20")),
    ("SettingsImported_", "SettingsImportedVm_"): (_s("ui-11", "Instellingen geïmporteerd"), ("ui-16", "ui-20")),
    ("InsertLink_", "LinkMenu_"): (_s("ui-11", "Koppeling invoegen"), ("ui-14",)),
    ("RenameFolder_", "RenameFolderVm_"): (_s("ui-11", "Naam van map wijzigen"), ("ui-16",)),
    ("FolderPicker_",): (_s("ui-11", "Naar map gaan"), ("ui-16",)),
    ("NewFolder_",): (_s("ui-11", "Nieuwe map"), ("ui-16",)),
    ("CommandPalette_", "CommandPaletteVm_"): (_s("ui-11", "Opdrachtenpalet"), ("ui-06",)),
    ("About_",): (_s("ui-11", "Over QuickMail"), ("ui-20",)),
    ("Update_",): (_s("ui-11", "Update voor QuickMail"), ("ui-20",)),
    ("UpdateInstalled_",): (_s("ui-11", "Update geïnstalleerd"), ("ui-20",)),
    ("Tutorial_", "TutorialVm_"): (_s("ui-11", "Rondleiding") + ("ui-21",), ()),
    ("SoundTutorial_", "SoundTutorialVm_"): (_s("ui-11", "Rondleiding geluiden") + ("ui-21",), ()),
    ("TemplatePicker_", "TemplatePickerVm_"): (_s("ui-11", "Sjabloon invoegen"), ("ui-16",)),
    ("KeyCapture_",): (_s("ui-11", "Sneltoets toewijzen"), ("ui-06",)),
    ("SpellCheck_", "SpellCheckVm_"): (_s("ui-11", "Spelling"), ("ui-14",)),
    ("Diagnostics_", "DiagnosticsVm_"): (_s("ui-11", "Verbindingsdiagnose"), ("ui-16",)),
    ("MarkdownPreview_",): (_s("ui-11", "Voorbeeld van bericht"), ("ui-14",)),
    ("Properties_", "PropertiesVm_"): (_s("ui-11", "Eigenschappen"), ("ui-16",)),
}
for _prefixes, (_letters, _messages) in _WINDOWS.items():
    for _p in _prefixes:
        LETTER_FILES.setdefault(_p, _letters)
        AREA_FILES.setdefault(_p, _letters + _messages)
