# Diagnostics and bug reports: strings that still need Dutch

52 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Test this account, Copy report, Save report, Refresh.

#### Translate together: _Test this account / Test this account

- _Test this account →   `Diagnostics_TestAccount`
  - Context: Connection Diagnostics: button. The underscore marks the access key, which must be unique within the group listed above.
- Test this account →   `Diagnostics_TestAccountName`
  - Context: Connection Diagnostics: screen reader name of the Test button. Use the same words as Diagnostics_TestAccount, without the underscore.

#### Translate together: _Copy report / Copy report

- _Copy report →   `Diagnostics_CopyReport`
  - Context: Connection Diagnostics: button. The underscore marks the access key, which must be unique within the group listed above.
- Copy report →   `Diagnostics_CopyReportName`
  - Context: Connection Diagnostics: screen reader name of the Copy button. Use the same words as Diagnostics_CopyReport, without the underscore.

#### Translate together: _Save report… / Save report

- _Save report… →   `Diagnostics_SaveReport`
  - Context: Connection Diagnostics: button. The underscore marks the access key, which must be unique within the group listed above.
- Save report →   `Diagnostics_SaveReportName`
  - Context: Connection Diagnostics: screen reader name of the Save button. Use the same words as Diagnostics_SaveReport, without the underscore or the ellipsis.

#### Translate together: _Refresh / Refresh

- _Refresh →   `Diagnostics_Refresh`
  - Context: Connection Diagnostics: button. The underscore marks the access key, which must be unique within the group listed above.
- Refresh →   `Diagnostics_RefreshName`
  - Context: Connection Diagnostics: screen reader name of the Refresh button. Use the same words as Diagnostics_Refresh, without the underscore.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Restart to Update, Exit.

#### Translate together: _Restart to Update / Restart to update

- _Restart to Update →   `Update_RestartToUpdate`
  - Context: Update window: button that restarts QuickMail to install the update. The underscore marks the access key, which must be unique within the group listed above.
- Restart to update →   `Update_RestartToUpdateName`
  - Context: Update window: the Restart to Update button's screen reader name. Use the same words as Update_RestartToUpdate.

#### Translate together: E_xit / Exit

- E_xit →   `Update_Exit`
  - Context: Update window and Update Installed window: button that closes the window. The underscore marks the access key, which must be unique within the group listed above.
- Exit →   `Update_ExitName`
  - Context: Update window and Update Installed window: the Exit button's screen reader name. Use the same words as Update_Exit.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Preview, Send, Copy report and open GitHub.

- _Preview — exactly what will be sent: →   `ReportBug_PreviewLabel`
  - Context: Report a Bug window: the label of the preview box, also its screen reader name. The preview shows the report as sent, in English. The underscore marks the access key, which must be unique within the group listed above.

#### Translate together: _Send / Send

- _Send →   `ReportBug_Send`
  - Context: Report a Bug window: button. The underscore marks the access key, which must be unique within the group listed above.
- Send →   `ReportBug_SendName`
  - Context: Report a Bug window: the Send button's screen reader name. Use the same words as ReportBug_Send.

#### Translate together: _Copy report and open GitHub / Copy report and open GitHub

- _Copy report and open GitHub →   `ReportBug_CopyAndOpen`
  - Context: Report a Bug window: button. The underscore marks the access key, which must be unique within the group listed above.
- Copy report and open GitHub →   `ReportBug_CopyAndOpenName`
  - Context: Report a Bug window: the button's screen reader name. Use the same words as ReportBug_CopyAndOpen.

### Other strings

- Text files →   `Diagnostics_TextFilesType`
  - Context: Connection Diagnostics: file type in the Save dialog. Windows shows it followed by "(*.txt)".

- connected →   `DiagnosticsVm_Connected`
  - Context: Connection Diagnostics, account list: what the main window shows for the account. Lower case: it follows the account's name and a dash.

- disconnected →   `DiagnosticsVm_Disconnected`
  - Context: Connection Diagnostics, account list: what the main window shows for the account. Lower case: it follows the account's name and a dash.

- {0}, {1}. {2} →   `DiagnosticsVm_RowName`
  - Placeholders stay as they are: {0} is the account's name; {1} is DiagnosticsVm_Connected or DiagnosticsVm_Disconnected; {2} is what the last test found, one of the DiagnosticsVm_ sentences.
  - Context: Connection Diagnostics, account list: a row's screen reader name. {0} is the account's name; {1} is DiagnosticsVm_Connected or DiagnosticsVm_Disconnected; {2} is what the last test found, one of the DiagnosticsVm_ sentences.

- {0} cannot be tested. {1} →   `DiagnosticsVm_SpokenCannotBeTested`
  - Placeholders stay as they are: {0} is the account's name; {1} is the reason, from the test, in English.
  - Context: Connection Diagnostics: spoken after a test. {0} is the account's name; {1} is the reason, from the test, in English.

- {0} is reachable. The disconnected status is incorrect. →   `DiagnosticsVm_ReachableShownDisconnected`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Connection Diagnostics: spoken after a test. {0} is the account's name.

- {0} is not reachable. {1} →   `DiagnosticsVm_NotReachable`
  - Placeholders stay as they are: {0} is the account's name; {1} is what failed, from the test, in English.
  - Context: Connection Diagnostics: spoken after a test. {0} is the account's name; {1} is what failed, from the test, in English.

- {0} is reachable. →   `DiagnosticsVm_Reachable`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Connection Diagnostics: spoken after a test. {0} is the account's name.

- {0} did not answer. {1} →   `DiagnosticsVm_DidNotAnswer`
  - Placeholders stay as they are: {0} is the account's name; {1} is what failed, from the test, in English.
  - Context: Connection Diagnostics: spoken after a test. {0} is the account's name; {1} is what failed, from the test, in English.

- QuickMail couldn't open the message. →   `FailureReport_CouldNotOpenMessage`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a message the user opened from a link or notification could not open.

- QuickMail couldn't open the command palette. →   `FailureReport_CouldNotOpenCommandPalette`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when the command palette (Ctrl+Shift+P) could not open.

- QuickMail couldn't open the sound tutorial. →   `FailureReport_CouldNotOpenSoundTutorial`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when the Sound Tutorial window could not open.

- QuickMail couldn't open the Rules Manager. →   `FailureReport_CouldNotOpenRulesManager`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when the Rules Manager window could not open.

- QuickMail couldn't open the new message window. →   `FailureReport_CouldNotOpenNewMessage`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for writing a new message could not open.

- QuickMail couldn't open the reply window. →   `FailureReport_CouldNotOpenReply`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for writing a reply could not open.

- QuickMail couldn't open the forward window. →   `FailureReport_CouldNotOpenForward`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for forwarding a message could not open.

- QuickMail couldn't open the draft window. →   `FailureReport_CouldNotOpenDraft`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for editing a draft could not open.

- QuickMail couldn't open the template window. →   `FailureReport_CouldNotOpenTemplate`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for editing a message template could not open.

- The message opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorMessage`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a message the user opened from a link or notification appeared but an error came while it was opening; the window stays open.

- The command palette opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorCommandPalette`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when the command palette (Ctrl+Shift+P) appeared but an error came while it was opening; the window stays open.

- The sound tutorial opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorSoundTutorial`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when the Sound Tutorial window appeared but an error came while it was opening; the window stays open.

- The Rules Manager opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorRulesManager`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when the Rules Manager window appeared but an error came while it was opening; the window stays open.

- The new message window opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorNewMessage`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for writing a new message appeared but an error came while it was opening; the window stays open.

- The reply window opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorReply`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for writing a reply appeared but an error came while it was opening; the window stays open.

- The forward window opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorForward`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for forwarding a message appeared but an error came while it was opening; the window stays open.

- The draft window opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorDraft`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for editing a draft appeared but an error came while it was opening; the window stays open.

- The template window opened, but something went wrong while it was opening. →   `FailureReport_OpenedWithErrorTemplate`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Its first line when a window for editing a message template appeared but an error came while it was opening; the window stays open.

- The details are in this file: →   `FailureReport_DetailsInFile`
  - Context: Box shown when something the user asked for fails (#1123), in any window. Said before the log file's path, which follows on the next line. Also used by the box shown when QuickMail could not start (App_CouldNotStart).

- QuickMail →   `About_ProductName`
  - Context: About window: the product name, shown as the heading. Do not translate.

#### Translate together: MIT License / View MIT License on GitHub

- MIT License →   `About_LicenseLink`
  - Context: About window: a link to the license on GitHub. The name of the license QuickMail is released under; translate it as your language names the MIT License.
- View MIT License on GitHub →   `About_LicenseLinkName`
  - Context: About window: the license link's screen reader name. The visible text is About_LicenseLink; this also says where the link goes.

#### Translate together: _Close / Close

- _Close →   `About_Close`
  - Context: About window: button. The underscore marks the access key; it is the window's only one (the license link has none).
- Close →   `About_CloseName`
  - Context: About window: the Close button's screen reader name. Use the same words as About_Close.

#### Translate together: Open issue: {0} / Open issue in browser

- Open issue: {0} →   `ReportBug_OpenIssue`
  - Placeholders such as {0} stay as they are.
  - Context: Report a Bug window: meant as the text of the button shown after a report is sent, with {0} the new issue's web address. Not shown yet: the button shows only the address today.
- Open issue in browser →   `ReportBug_OpenIssueName`
  - Context: Report a Bug window: the screen reader name of the button shown after a report is sent. The visible text is ReportBug_OpenIssue once the button uses ContentStringFormat (#1402); today it is only the issue's web address. This name leaves out the address.
