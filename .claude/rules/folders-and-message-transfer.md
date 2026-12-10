---
paths:
  - "QuickMail/Views/FolderPickerWindow*"
  - "QuickMail/Views/MainWindow*"
  - "QuickMail/Views/MessageWindow*"
  - "QuickMail/ViewModels/MainViewModel*.cs"
  - "QuickMail/ViewModels/ViewManagerViewModel.cs"
  - "QuickMail/ViewModels/*Rule*.cs"
  - "QuickMail/Views/*Rule*"
  - "QuickMail/Services/*Mail*.cs"
  - "QuickMail/Services/OpenedMessageService.cs"
  - "QuickMail/Services/Graph*.cs"
  - "QuickMail/Services/Pop3*.cs"
---

## Key Conventions: folders and message transfer

- **Folder picker**: `FolderPickerWindow` has two presentations. `useTreeView: true` opens a folder tree — use it wherever the user is choosing a destination folder they already know from the folder tree (move/copy message, move/copy folder, a rule's target folder; issues #250, #431), and default new destination pickers to it. The flat virtualized list with a search box (`/` moves focus to search) is now only what "Go to Folder" needs, being the only picker that also offers the virtual folders (All Inboxes, All Mail, …). Reach a destination picker through its named factory — `ForFolderMoveCopy`, `ForRuleTarget` — rather than the constructor: the factory is what the presentation tests can exercise without standing up the owning window, and a call site that goes back to `new FolderPickerWindow(...)` is exactly the regression #431 reported. **A picker must not open with nothing selected** — a tree with no selection announces the tree and no item, and leaves the user to work out that Down is what starts things. Every destination picker passes `initialFolder`: the folder the user came from, or for a rule the folder it already files into. Tree mode stands something in when that folder is not in the tree (the parent it is being moved out of, else the first real folder), and never opens on a header or path segment, which carry no folder and leave `Open` disabled.
- **Folder destinations are account-scoped**: the mail backends move and copy by *name* over the source account's connection and never look at the destination's `AccountId`. Offering another account's folders is therefore not merely useless — with a name collision ("Archive") it silently acts on the wrong folder. `FolderPickerWindow.ForFolderMoveCopy` scopes to the one owning account, and `ForRuleTarget` to the rule's account (a rule files within one mailbox); any new destination picker must too. `ForRuleTarget` falls back to every account when the rule has no account or that account has no cached folders — an unscoped picker beats an empty one, and an empty tree is a dead end the user cannot get a folder out of. **Messages** are the exception, since #929: `MainViewModel.TransferAsync` moves and copies them between accounts by downloading each original and calling `IMailService.AppendMessageAsync` on the destination's own account, so `MainWindow.BuildMessageFolderPicker` offers every account whose backend `CanAppendMessages` (IMAP and POP3; not Graph, which would file the message as a draft). Same-account groups still go through MOVE/COPY by name, which is correct there. Route any new message-transfer path through `TransferAsync`, never straight to `MoveMessagesAsync` with a destination from another account. Folders themselves stay account-scoped. **Opened messages** (a .eml file, an attached email; #939) live in `OpenedMessageService` under the reserved `OpenedMessageService.AccountId`, registered with the router, so every read path works on them unchanged. That id is in no account list: code that looks an account up by a message's `AccountId` must cope with finding none (`MainViewModel.SendingAccountFor` picks the default account for replies), and a window showing one has `IsInMailbox` false.
