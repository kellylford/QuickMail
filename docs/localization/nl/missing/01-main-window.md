# Main window: strings that still need Dutch

9 strings. Write the Dutch after the arrow and keep the key in backticks.

- The Outbox could not connect. It will try again later. →   `MainVmParts_OutboxDeferredNotConnected`
  - Context: Status line and spoken, after Send Outbox Now or Send and Receive: in place of MainVmParts_OutboxDeferred when the server's certificate could not be checked. Certificate_Explanation follows.

- The message can't be shown. It is no longer in the list. →   `MainVm_MessageLeftTheList`
  - Context: Status line and spoken: the message being opened was moved or deleted before it had loaded.

- They can be pasted into a folder, but not as files: the clipboard is in use by another program. →   `MainVm_NotAsFilesClipboard`
  - Context: Spoken after a copy or cut, following the sentence that says it happened. The first part is as in MainVm_NotAsFiles.

- Another program is using the clipboard. Try pasting again. →   `MainVm_PasteClipboardBusy`
  - Context: Status line and spoken, when Paste Messages could not read the clipboard.

- The message is still loading. →   `MainWindow_MessageStillLoading`
  - Context: Spoken when a message command is used before the message that was opened has loaded. Also spoken in the message window.

- The message can't be shown. QuickMail could not start its browser. →   `MainWindow_MessageNoBrowser`
  - Context: Spoken when a message is opened and the part of QuickMail that shows messages, a built-in web browser, did not start. Also spoken in the message window.

- The message view stopped working. →   `MainWindow_MessageViewStopped`
  - Context: Spoken when the part of the main window that shows the open message has stopped. Used when Focus Message has no key.

- The message view stopped working. Press {0} to show the message again. →   `MainWindow_MessageViewStoppedPressKey`
  - Placeholders stay as they are: {0} is the key for Focus Message, such as Ctrl+4.
  - Context: Spoken when the part of the main window that shows the open message has stopped. {0} is the key for Focus Message, such as Ctrl+4.

- Focus Message →   `MainWindow_CmdViewFocusMessage`
  - Context: Command palette and Settings > Keyboard: the name of the main window command view.focusMessage. It goes to the text of the open message.
