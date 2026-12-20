# Other messages: strings that still need Dutch

18 strings. Write the Dutch after the arrow and keep the key in backticks.

## App

- Usage: QuickMail.exe [options] [file.eml] →   `App_HelpUsage`
  - Context: QuickMail --help box: its first line, how QuickMail is started from a command line. Keep QuickMail.exe and file.eml as they are; the words in brackets may be translated.

- Open this email file in its own window. If QuickMail is already running, it opens there. A file marked X-Unsent: 1 opens as a new message to edit and send. →   `App_HelpFile`
  - Context: QuickMail --help box: what giving an email file (file.eml) on the command line does. Keep X-Unsent: 1 as it is: it is a line inside the file. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Options: →   `App_HelpOptions`
  - Context: QuickMail --help box: heading over the list of command-line options.

- Store all data in <path> instead of the default %AppData%\QuickMail directory. The directory is created if it does not already exist. →   `App_HelpProfileDir`
  - Context: QuickMail --help box: the --profileDir option. Keep <path> and %AppData%\QuickMail as they are: <path> is the value typed after the option. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Run in fully online mode: fetch everything live from IMAP on every folder selection. Nothing is read from or written to the local SQLite cache. →   `App_HelpOnline`
  - Context: QuickMail --help box: the --online option. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Browse sound schemes in <path> (a folder or https URL) instead of the published gallery. It must be signed with the gallery's key. →   `App_HelpSoundGallery`
  - Context: QuickMail --help box: the --soundGallery option. Keep <path> as it is: it is the value typed after the option. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Check for updates in <path> (a folder or URL of Velopack packages) instead of GitHub Releases. For testing update delivery. →   `App_HelpUpdateFeed`
  - Context: QuickMail --help box: the --updateFeed option. Keep <path> as it is: it is the value typed after the option. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Show and speak every translatable string in brackets, to find text that is still hard-coded in English. Findings go to l10n-english.log in the profile. Use a test profile, and don't send real mail. →   `App_HelpPseudoLocale`
  - Context: QuickMail --help box: the --pseudoLocale option. Keep l10n-english.log as it is: it is a file name. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Passed by Windows when it starts QuickMail as you sign in (Settings > Startup). Starts minimized if that option is on. →   `App_HelpStartup`
  - Context: QuickMail --help box: the --startup option. Settings > Startup is the Startup tab of the Settings window: use its names there. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Show this message and exit. →   `App_HelpHelp`
  - Context: QuickMail --help box: the --help option. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Write verbose debug output to quickmail.log. →   `App_HelpDebug`
  - Context: QuickMail --help box: the /debug option. Keep quickmail.log as it is: it is a file name. The program wraps it into lines beside the option name; don't add line breaks. It wraps only at spaces: a language written without spaces needs a wrapping rule added to App.HelpEntry first.

- Cannot use profile directory: →   `App_ProfileDirCannotUse`
  - Context: Box shown at startup when the folder given with --profileDir can't be used: its first line. The folder follows on the next line, then the reason (Profile_PathNotValid and the like), then App_ProfileDirCheck.

- Check the --profileDir argument and try again. →   `App_ProfileDirCheck`
  - Context: Box shown at startup when the folder given with --profileDir can't be used: its last line. Keep --profileDir as it is.

- An unexpected error occurred and was logged. →   `App_UnexpectedError`
  - Context: Box shown when an error nothing else handled happens while QuickMail is running: its first line. The error's own type and message follow.

## Web View2

- QuickMail needs the Microsoft Edge WebView2 Runtime to show messages, and it is not installed on this PC. →   `WebView2_Missing`
  - Context: Box shown at startup when the WebView2 Runtime is missing: its first paragraph. Keep Microsoft Edge WebView2 Runtime as Microsoft names it in your language.

- It is free from Microsoft. On Microsoft's page, choose Download WebView2, run the file it downloads, then start QuickMail again. The page is: →   `WebView2_MissingHowTo`
  - Context: Box shown at startup when the WebView2 Runtime is missing: its second paragraph. The page's address follows on the next line. Download WebView2 is the button on Microsoft's page: use the words that page uses in your language.

- Open the page now? QuickMail will close either way. →   `WebView2_MissingOpenPage`
  - Context: Box shown at startup when the WebView2 Runtime is missing: its last line, a question answered with the box's Yes and No buttons.

## Tutorial

- {0} Press Escape to skip. →   `Tutorial_StepAnnouncement`
  - Placeholders stay as they are: {0} is the step's instruction, one of the TutorialVm_Press strings.
  - Context: Keyboard tutorial: spoken when a step shows. {0} is the step's instruction, one of the TutorialVm_Press strings.
