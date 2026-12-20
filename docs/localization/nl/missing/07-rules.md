# Rules: strings that still need Dutch

160 strings. Write the Dutch after the arrow and keep the key in backticks.

#### Translate together: Enable / Enable selected rule

- Enable →   `RulesVm_Enable`
  - Context: Rules Manager window: button and context menu item that turns the selected (disabled) rule on. No access key: Space in the list is its key.
- Enable selected rule →   `RulesVm_EnableName`
  - Context: Rules Manager window: screen reader name of the Enable button. The visible text is RulesVm_Enable; keep this a short label.

#### Translate together: Disable / Disable selected rule

- Disable →   `RulesVm_Disable`
  - Context: Rules Manager window: button and context menu item that turns the selected (enabled) rule off. No access key: Space in the list is its key.
- Disable selected rule →   `RulesVm_DisableName`
  - Context: Rules Manager window: screen reader name of the Disable button. The visible text is RulesVm_Disable; keep this a short label.

#### Translate together: There are no stored Inbox messages for {1}, so there was nothing to...

- There are no stored Inbox messages for {1}, so there was nothing to run the rule on. →   `RulesVm_RunNoStoredMessages_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunNoStoredMessages_Other`.
  - Placeholders stay as they are: {0} is the number of rules (not shown in English); {1} is an account phrase such as "the Work account".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail, for one rule. {0} is the number of rules (not shown in English); {1} is an account phrase such as "the Work account".
- There are no stored Inbox messages for {1}, so there was nothing to run the rules on. →   `RulesVm_RunNoStoredMessages_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunNoStoredMessages_One`.
  - Placeholders stay as they are: {0} is the number of rules (not shown in English); {1} is an account phrase such as "the Work account".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail, for several rules. {0} is the number of rules (not shown in English); {1} is an account phrase such as "the Work account".

#### Translate together: {0:N0} stored Inbox message for {1} / {0:N0} stored Inbox messages ...

- {0:N0} stored Inbox message for {1} →   `RulesVm_RunScope_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunScope_Other`.
  - Placeholders stay as they are: {0} is the number of messages; {1} is an account phrase such as "the Work account".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: what the rules ran on, filled into RulesVm_RunRan and RulesVm_RunRanNamed. {0} is the number of messages; {1} is an account phrase such as "the Work account".
- {0:N0} stored Inbox messages for {1} →   `RulesVm_RunScope_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunScope_One`.
  - Placeholders stay as they are: {0} is the number of messages; {1} is an account phrase such as "the Work account".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: what the rules ran on, filled into RulesVm_RunRan and RulesVm_RunRanNamed. {0} is the number of messages; {1} is an account phrase such as "the Work account".

- Ran 1 rule on {0}. →   `RulesVm_RunRanUnnamed`
  - Placeholders stay as they are: {0} is RulesVm_RunScope, such as "1,942 stored Inbox messages for the Work account".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the only rule, which has no name, ran. {0} is RulesVm_RunScope, such as "1,942 stored Inbox messages for the Work account".

- Ran the {0} rule on {1}. →   `RulesVm_RunRanNamed`
  - Placeholders stay as they are: {0} is the rule's name; {1} is RulesVm_RunScope, such as "1,942 stored Inbox messages for the Work account".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the only rule ran. {0} is the rule's name; {1} is RulesVm_RunScope, such as "1,942 stored Inbox messages for the Work account".

- Ran the {0} on {1}. →   `RulesVm_RunRanNamedEndingInRule`
  - Placeholders stay as they are: {0} is the rule's name; {1} is RulesVm_RunScope.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: as RulesVm_RunRanNamed, for a rule whose name already ends in the word RulesVm_RuleWord ("Newsletter rule"), so the word is not said twice. {0} is the rule's name; {1} is RulesVm_RunScope.

- rule →   `RulesVm_RuleWord`
  - Context: Rules Manager window: the word "rule" as it would end a rule's name, such as "Newsletter rule". A name ending in it uses RulesVm_RunRanNamedEndingInRule instead of RulesVm_RunRanNamed. Never shown on its own. Leave empty if names in your language aren't followed by this word.

#### Translate together: Ran {0:N0} rule on {1}. / Ran {0:N0} rules on {1}.

- Ran {0:N0} rule on {1}. →   `RulesVm_RunRan_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunRan_Other`.
  - Placeholders stay as they are: {0} is the number of rules; {1} is RulesVm_RunScope.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail, several rules ran (the one-rule form is in case a language needs it). {0} is the number of rules; {1} is RulesVm_RunScope.
- Ran {0:N0} rules on {1}. →   `RulesVm_RunRan_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunRan_One`.
  - Placeholders stay as they are: {0} is the number of rules; {1} is RulesVm_RunScope.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail, several rules ran. {0} is the number of rules; {1} is RulesVm_RunScope.

- It {0}. →   `RulesVm_RunItDid`
  - Placeholders stay as they are: {0} is a list such as "moved 5 messages and deleted 2" (RulesVm_RunMovedMessages and the like, joined by RulesVm_ListAnd).
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: what the only rule did, after RulesVm_RunRanNamed. {0} is a list such as "moved 5 messages and deleted 2" (RulesVm_RunMovedMessages and the like, joined by RulesVm_ListAnd).

- It didn't move or delete any of them. →   `RulesVm_RunItDidNothing`
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: after RulesVm_RunRanNamed, when the only rule did nothing.

- One of them, {0}, {1}. →   `RulesVm_RunOneActed`
  - Placeholders stay as they are: {0} is the rule's name; {1} is what it did, such as "moved 5 messages and deleted 2".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: after RulesVm_RunRan, when only one rule did something. {0} is the rule's name; {1} is what it did, such as "moved 5 messages and deleted 2".

- They {0}: {1}. →   `RulesVm_RunTheyDidList`
  - Placeholders stay as they are: {0} is the total, such as "moved 7 messages and deleted 2"; {1} is each rule and what it did, separated by RulesVm_RunReportSeparator.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: after RulesVm_RunRan, when several rules did something. {0} is the total, such as "moved 7 messages and deleted 2"; {1} is each rule and what it did, separated by RulesVm_RunReportSeparator.

- None of them moved or deleted any messages: {0}. →   `RulesVm_RunNoneActedList`
  - Placeholders stay as they are: {0} is each rule and what it failed on, separated by RulesVm_RunReportSeparator.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: after RulesVm_RunRan, when several rules only failed. {0} is each rule and what it failed on, separated by RulesVm_RunReportSeparator.

- {0} {1} →   `RulesVm_RunRuleDid`
  - Placeholders stay as they are: {0} is the rule's name; {1} is what it did, such as "moved 5 and deleted 2".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: one rule in the list of what each did. {0} is the rule's name; {1} is what it did, such as "moved 5 and deleted 2". Reorder if your language puts the verb first.

#### Translate together: {0:N0} other rule {1} / {0:N0} other rules {1}

- {0:N0} other rule {1} →   `RulesVm_RunOtherRulesDid_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunOtherRulesDid_Other`.
  - Placeholders stay as they are: {0} is how many; {1} is what they did, such as "moved 5 and deleted 2".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the rules after the first five, summed up. {0} is how many; {1} is what they did, such as "moved 5 and deleted 2".
- {0:N0} other rules {1} →   `RulesVm_RunOtherRulesDid_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunOtherRulesDid_One`.
  - Placeholders stay as they are: {0} is how many; {1} is what they did, such as "moved 5 and deleted 2".
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the rules after the first five, summed up. {0} is how many; {1} is what they did, such as "moved 5 and deleted 2".

- ;  →   `RulesVm_RunReportSeparator`
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: separates one rule from the next in the list of what each did. Keep the space after it if your language uses one.

- an unnamed rule →   `RulesVm_RunUnnamedRule`
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: stands for a rule's name in the list of what each did, when the rule has no name.

- The log says why. →   `RulesVm_RunLogSaysWhy`
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: added at the end when a rule failed on some messages.

- moved,deleted,failed →   `RulesVm_RunReportVerbs`
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the verbs the report puts after a rule's name, in this order: the one in RulesVm_RunMoved, the one in RulesVm_RunDeleted, the one in RulesVm_RunFailed. Plain ASCII commas separate the entries, and each entry must appear word for word in its run-report strings (a test checks). A rule whose name holds one of them is put in quotation marks (RulesVm_QuotedRuleName) so it can't be read as part of the report. Never shown.

- “{0}” →   `RulesVm_QuotedRuleName`
  - Placeholders such as {0} stay as they are.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a rule's name in quotation marks, used when the name could be read as part of the report around it. Use your language's own quotation marks.

#### Translate together: moved {0:N0} message / moved {0:N0} messages

- moved {0:N0} message →   `RulesVm_RunMovedMessages_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunMovedMessages_Other`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the first thing a rule did, with the noun, as in "moved 5 messages and deleted 2". {0} is how many.
- moved {0:N0} messages →   `RulesVm_RunMovedMessages_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunMovedMessages_One`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the first thing a rule did, with the noun, as in "moved 5 messages and deleted 2". {0} is how many.

#### Translate together: moved {0:N0} / moved {0:N0}

- moved {0:N0} →   `RulesVm_RunMoved_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunMoved_Other`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a later thing a rule did, or any in a rule's own entry, without the noun, as in "deleted 2". {0} is how many.
- moved {0:N0} →   `RulesVm_RunMoved_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunMoved_One`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a later thing a rule did, or any in a rule's own entry, without the noun, as in "deleted 2". {0} is how many.

#### Translate together: deleted {0:N0} message / deleted {0:N0} messages

- deleted {0:N0} message →   `RulesVm_RunDeletedMessages_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunDeletedMessages_Other`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the first thing a rule did, with the noun, as in "moved 5 messages and deleted 2". {0} is how many.
- deleted {0:N0} messages →   `RulesVm_RunDeletedMessages_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunDeletedMessages_One`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the first thing a rule did, with the noun, as in "moved 5 messages and deleted 2". {0} is how many.

#### Translate together: deleted {0:N0} / deleted {0:N0}

- deleted {0:N0} →   `RulesVm_RunDeleted_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunDeleted_Other`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a later thing a rule did, or any in a rule's own entry, without the noun, as in "deleted 2". {0} is how many.
- deleted {0:N0} →   `RulesVm_RunDeleted_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunDeleted_One`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a later thing a rule did, or any in a rule's own entry, without the noun, as in "deleted 2". {0} is how many.

#### Translate together: failed on {0:N0} message / failed on {0:N0} messages

- failed on {0:N0} message →   `RulesVm_RunFailedMessages_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunFailedMessages_Other`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the first thing a rule did, with the noun, as in "moved 5 messages and deleted 2". {0} is how many.
- failed on {0:N0} messages →   `RulesVm_RunFailedMessages_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunFailedMessages_One`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: the first thing a rule did, with the noun, as in "moved 5 messages and deleted 2". {0} is how many.

#### Translate together: failed on {0:N0} / failed on {0:N0}

- failed on {0:N0} →   `RulesVm_RunFailed_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RunFailed_Other`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a later thing a rule did, or any in a rule's own entry, without the noun, as in "deleted 2". {0} is how many.
- failed on {0:N0} →   `RulesVm_RunFailed_Other`
  - Plural: used for any other count. The singular is `RulesVm_RunFailed_One`.
  - Context: Rules Manager, status line and announcement after Run on Existing Mail: a later thing a rule did, or any in a rule's own entry, without the noun, as in "deleted 2". {0} is how many.

- {0} and {1} →   `RulesVm_ListAnd`
  - Placeholders stay as they are: {0} is the other items, separated by RulesVm_ListSeparator; {1} is the last.
  - Context: Rules Manager window: joins the last item of a list to the rest, as in "moved 5, deleted 2 and failed on 1". {0} is the other items, separated by RulesVm_ListSeparator; {1} is the last.

- ,  →   `RulesVm_ListSeparator`
  - Context: Rules Manager and rule editor: separates items in a list, as in "Mark as read, Play a sound". Keep the space after it if your language uses one.

- This rule would match the only message in the message list for {0}. →   `RulesVm_TestMatchesTheOnly`
  - Placeholders stay as they are: {0} is an account phrase such as "the Work account".
  - Context: Rules Manager window: status line and announcement after Test, when the list has one message and the rule matches it. {0} is an account phrase such as "the Work account".

- This rule would not match the only message in the message list for {0}. →   `RulesVm_TestDoesNotMatchTheOnly`
  - Placeholders stay as they are: {0} is an account phrase such as "the Work account".
  - Context: Rules Manager window: status line and announcement after Test, when the list has one message and the rule does not match it. {0} is an account phrase such as "the Work account".

#### Translate together: This rule would match {1:N0} of the {0:N0} message in the message l...

- This rule would match {1:N0} of the {0:N0} message in the message list for {2}. →   `RulesVm_TestMatches_One`
  - Singular: used when the count is 1. The plural is `RulesVm_TestMatches_Other`.
  - Placeholders stay as they are: {0} is how many messages the list has for the account; {1} is how many the rule matches; {2} is an account phrase such as "the Work account".
  - Context: Rules Manager window: status line and announcement after Test. {0} is how many messages the list has for the account; {1} is how many the rule matches; {2} is an account phrase such as "the Work account".
- This rule would match {1:N0} of the {0:N0} messages in the message list for {2}. →   `RulesVm_TestMatches_Other`
  - Plural: used for any other count. The singular is `RulesVm_TestMatches_One`.
  - Placeholders stay as they are: {0} is how many messages the list has for the account; {1} is how many the rule matches; {2} is an account phrase such as "the Work account".
  - Context: Rules Manager window: status line and announcement after Test. {0} is how many messages the list has for the account; {1} is how many the rule matches; {2} is an account phrase such as "the Work account".

- the {0} account →   `RulesVm_TheAccount`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Rules Manager window: account phrase filled into Test and Run on Existing Mail results, as in "for the Work account". {0} is the account's name.

- the {0} →   `RulesVm_TheAccountEndingInAccount`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Rules Manager window: as RulesVm_TheAccount, for an account whose name already ends in the word RulesVm_AccountWord ("Work Account"), so the word is not said twice. {0} is the account's name.

- account →   `RulesVm_AccountWord`
  - Context: Rules Manager window: the word "account" as it would end an account's name, such as "Work Account". A name ending in it uses RulesVm_TheAccountEndingInAccount instead of RulesVm_TheAccount. Never shown on its own. Leave empty if names in your language aren't followed by this word.

- Moved up. →   `RulesVm_MovedUp`
  - Context: Rules Manager window: announced after the selected rule moves earlier.

- Moved down. →   `RulesVm_MovedDown`
  - Context: Rules Manager window: announced after the selected rule moves later.

- The file has been left as it is. →   `RulesVm_RulesFileLeftAsIs`
  - Context: Rules Manager window: said after RulesVm_ClientSaveFailed when the rules file could not be read, so it was not overwritten.

- another folder →   `RulesVm_AnotherFolder`
  - Context: Rules Manager and rule editor: stands for a folder QuickMail can't name, as in "move to another folder".

- a folder →   `RulesVm_AFolder`
  - Context: Rules Manager, rules list and Rule detail box: stands for a rule's folder when it has none, as in "move to a folder".

- No client-side rules. →   `RulesVm_NoClientRules`
  - Context: Rules Manager window: status line after the server-side rules failed to load, when there are no client-side rules.

- No server-side rules. →   `RulesVm_NoServerRules`
  - Context: Rules Manager window: status line after the client-side rules failed to load, when there are no server-side rules.

#### Translate together: {0} client-side rule. / {0} client-side rules.

- {0} client-side rule. →   `RulesVm_ClientRuleCount_One`
  - Singular: used when the count is 1. The plural is `RulesVm_ClientRuleCount_Other`.
  - Placeholders stay as they are: {0} is how many client-side rules there are.
  - Context: Rules Manager window: status line after the server-side rules failed to load. {0} is how many client-side rules there are.
- {0} client-side rules. →   `RulesVm_ClientRuleCount_Other`
  - Plural: used for any other count. The singular is `RulesVm_ClientRuleCount_One`.
  - Placeholders stay as they are: {0} is how many client-side rules there are.
  - Context: Rules Manager window: status line after the server-side rules failed to load. {0} is how many client-side rules there are.

#### Translate together: {0} server-side rule. / {0} server-side rules.

- {0} server-side rule. →   `RulesVm_ServerRuleCount_One`
  - Singular: used when the count is 1. The plural is `RulesVm_ServerRuleCount_Other`.
  - Placeholders stay as they are: {0} is how many server-side rules there are.
  - Context: Rules Manager window: status line after the client-side rules failed to load. {0} is how many server-side rules there are.
- {0} server-side rules. →   `RulesVm_ServerRuleCount_Other`
  - Plural: used for any other count. The singular is `RulesVm_ServerRuleCount_One`.
  - Placeholders stay as they are: {0} is how many server-side rules there are.
  - Context: Rules Manager window: status line after the client-side rules failed to load. {0} is how many server-side rules there are.

#### Translate together: {0} rule: {1} on server, {2} on client. / {0} rules: {1} on server,...

- {0} rule: {1} on server, {2} on client. →   `RulesVm_RuleCountSplit_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RuleCountSplit_Other`.
  - Placeholders stay as they are: {0} is how many rules.
  - Context: Rules Manager window: status line and announcement for a Microsoft 365 work or school account. {0} is how many rules; {1} how many run on the server; {2} how many run in QuickMail.
- {0} rules: {1} on server, {2} on client. →   `RulesVm_RuleCountSplit_Other`
  - Plural: used for any other count. The singular is `RulesVm_RuleCountSplit_One`.
  - Placeholders stay as they are: {0} is how many rules.
  - Context: Rules Manager window: status line and announcement for a Microsoft 365 work or school account. {0} is how many rules; {1} how many run on the server; {2} how many run in QuickMail.

#### Translate together: {0} rule. / {0} rules.

- {0} rule. →   `RulesVm_RuleCount_One`
  - Singular: used when the count is 1. The plural is `RulesVm_RuleCount_Other`.
  - Placeholders stay as they are: {0} is how many rules.
  - Context: Rules Manager window: status line and announcement for an account with client-side rules only. {0} is how many rules.
- {0} rules. →   `RulesVm_RuleCount_Other`
  - Plural: used for any other count. The singular is `RulesVm_RuleCount_One`.
  - Placeholders stay as they are: {0} is how many rules.
  - Context: Rules Manager window: status line and announcement for an account with client-side rules only. {0} is how many rules.

- enabled →   `RulesVm_StateEnabled`
  - Context: Rules Manager, rules list and Rule detail box: a rule's state, as in "Newsletters, on server, enabled".

- disabled →   `RulesVm_StateDisabled`
  - Context: Rules Manager, rules list and Rule detail box: a rule's state, as in "Newsletters, on server, disabled".

- on server →   `RulesVm_RowOnServer`
  - Context: Rules Manager, rules list and Rule detail box: where a rule runs, in a list row, as in "Newsletters, on server, enabled".

- on client →   `RulesVm_RowOnClient`
  - Context: Rules Manager, rules list and Rule detail box: where a rule runs, in a list row, as in "Newsletters, on client, enabled".

- {0}, {1}, {2} →   `RulesVm_Row`
  - Placeholders stay as they are: {0} is the rule's name; {1} is where it runs (RulesVm_RowOnServer); {2} is its state (RulesVm_StateEnabled).
  - Context: Rules Manager, rules list and Rule detail box: start of a row in the rules list, and its screen reader name. {0} is the rule's name; {1} is where it runs (RulesVm_RowOnServer); {2} is its state (RulesVm_StateEnabled).

- Rule {0}, runs {1}, status {2} →   `RulesVm_RowLabeled`
  - Placeholders stay as they are: {0} is the rule's name; {1} is where it runs (RulesVm_RowOnServer); {2} is its state (RulesVm_StateEnabled).
  - Context: Rules Manager, rules list and Rule detail box: as RulesVm_Row, when Settings shows field labels in the rules list. {0} is the rule's name; {1} is where it runs (RulesVm_RowOnServer); {2} is its state (RulesVm_StateEnabled).

- {0}. {1} →   `RulesVm_RowWithSummary`
  - Placeholders stay as they are: {0} is the row's start (RulesVm_Row); {1} is the summary (RulesVm_SummaryIf).
  - Context: Rules Manager, rules list and Rule detail box: a row in the rules list with its summary. {0} is the row's start (RulesVm_Row); {1} is the summary (RulesVm_SummaryIf).

- read-only →   `RulesVm_MarkerReadOnly`
  - Context: Rules Manager, rules list and Rule detail box: added to a server-side rule's row when the server won't let it be changed.

- error →   `RulesVm_MarkerError`
  - Context: Rules Manager, rules list and Rule detail box: added to a server-side rule's row when the server reports it is in an error state.

- not editable in QuickMail →   `RulesVm_MarkerNotEditable`
  - Context: Rules Manager, rules list and Rule detail box: added to a server-side rule's row when it uses conditions or actions QuickMail can't edit.

- If {0} → {1} →   `RulesVm_SummaryIf`
  - Placeholders stay as they are: {0} is its conditions, joined by RulesVm_SummaryAnd; {1} is its actions.
  - Context: Rules Manager, rules list and Rule detail box: a rule's one-line summary. {0} is its conditions, joined by RulesVm_SummaryAnd; {1} is its actions.

- All messages → {0} →   `RulesVm_SummaryAllMessages`
  - Placeholders stay as they are: {0} is its actions.
  - Context: Rules Manager, rules list and Rule detail box: a rule's one-line summary when it has no conditions. {0} is its actions.

-  and  →   `RulesVm_SummaryAnd`
  - Context: Rules Manager, rules list and Rule detail box: joins a rule's conditions in its one-line summary, as in "subject contains 'invoice' and has attachments". Keep the spaces around it if your language uses them.

- , then  →   `RulesVm_SummaryThen`
  - Context: Rules Manager, rules list and Rule detail box: joins a server-side rule's actions in its one-line summary, as in "move to Archive, then stop processing more rules". Keep the spaces if your language uses them.

- do nothing →   `RulesVm_SummaryDoNothing`
  - Context: Rules Manager, rules list and Rule detail box: a rule's actions in its one-line summary when it has none.

- {0} ({1}) →   `RulesVm_DetailHeading`
  - Placeholders stay as they are: {0} is the rule's name; {1} is its state (RulesVm_StateEnabled).
  - Context: Rules Manager, Rule detail box: first line. {0} is the rule's name; {1} is its state (RulesVm_StateEnabled).

- Applies when: all messages →   `RulesVm_DetailAppliesToAll`
  - Context: Rules Manager, Rule detail box: line for a rule with no conditions. Begin it as RulesVm_DetailAppliesWhen does.

- Does: →   `RulesVm_DetailDoes`
  - Context: Rules Manager, Rule detail box: heading line above the rule's actions, one per line.

- Does: nothing →   `RulesVm_DetailDoesNothing`
  - Context: Rules Manager, Rule detail box: line for a rule with no actions. Begin it as RulesVm_DetailDoes does.

- {0}; →   `RulesVm_DetailItemNotLast`
  - Placeholders stay as they are: {0} is the condition or action.
  - Context: Rules Manager, Rule detail box: a condition or action line that is not the last under its heading. {0} is the condition or action.

- This rule uses conditions or actions QuickMail can't edit yet ({0}). You can enable, disable, or delete it here, or edit it in Outlook. →   `RulesVm_DetailUnsupportedNamed`
  - Placeholders stay as they are: {0} is the conditions and actions, such as "header contains, redirect to" (the ServerRule_Unsupported strings).
  - Context: Rules Manager, Rule detail box: under RulesVm_DetailReasonForBlock. {0} is the conditions and actions, such as "header contains, redirect to" (the ServerRule_Unsupported strings).

- Marking as read is all it does; to keep that, delete it and create a new rule that marks messages as read, which QuickMail saves as a client-side rule. →   `RulesVm_DetailMarksReadOnlyKeep`
  - Context: Rules Manager, Rule detail box: said after RulesVm_DetailMarksRead when marking as read is the rule's only action.

- To save changes to it here, edit it and clear Mark as read. →   `RulesVm_DetailMarksReadClear`
  - Context: Rules Manager, Rule detail box: said after RulesVm_DetailMarksRead when the rule does other things too. "Mark as read" is the checkbox in the rule editor.

- sender contains '{0}' →   `RulesVm_CondSenderContains`
  - Placeholders stay as they are: {0} is the text the sender must contain.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is the text the sender must contain.

- from {0} →   `RulesVm_CondFrom`
  - Placeholders stay as they are: {0} is one address, or RulesVm_AnyOf.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is one address, or RulesVm_AnyOf.

- from contains {0} →   `RulesVm_CondFromContains`
  - Placeholders stay as they are: {0} is the value in quotes, or RulesVm_AnyOf.
  - Context: Rules Manager, rules list and Rule detail box: a condition of a client-side rule whose sender value is a name or part of an address. {0} is the value in quotes, or RulesVm_AnyOf.

- sent to {0} →   `RulesVm_CondSentTo`
  - Placeholders stay as they are: {0} is one address, or RulesVm_AnyOf.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is one address, or RulesVm_AnyOf.

- to or cc contains {0} →   `RulesVm_CondToOrCcContains`
  - Placeholders stay as they are: {0} is the value in quotes, or RulesVm_AnyOf.
  - Context: Rules Manager, rules list and Rule detail box: a condition of a client-side rule whose recipient value is a name or part of an address. {0} is the value in quotes, or RulesVm_AnyOf.

- subject contains '{0}' →   `RulesVm_CondSubjectContains`
  - Placeholders stay as they are: {0} is the text.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is the text.

- subject or body contains '{0}' →   `RulesVm_CondSubjectOrBodyContains`
  - Placeholders stay as they are: {0} is the text.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is the text.

- body contains '{0}' →   `RulesVm_CondBodyContains`
  - Placeholders stay as they are: {0} is the text.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is the text.

- sent to me →   `RulesVm_CondSentToMe`
  - Context: Rules Manager, rules list and Rule detail box: a condition.

- sent only to me →   `RulesVm_CondSentOnlyToMe`
  - Context: Rules Manager, rules list and Rule detail box: a condition.

- has attachments →   `RulesVm_CondHasAttachments`
  - Context: Rules Manager, rules list and Rule detail box: a condition.

- importance is {0} →   `RulesVm_CondImportanceIs`
  - Placeholders stay as they are: {0} is RulesVm_ImportanceLow, RulesVm_ImportanceNormal or RulesVm_ImportanceHigh.
  - Context: Rules Manager, rules list and Rule detail box: a condition. {0} is RulesVm_ImportanceLow, RulesVm_ImportanceNormal or RulesVm_ImportanceHigh.

- low →   `RulesVm_ImportanceLow`
  - Context: Rules Manager, rules list and Rule detail box: an importance, filled into RulesVm_CondImportanceIs and RulesVm_ActSetImportance.

- normal →   `RulesVm_ImportanceNormal`
  - Context: Rules Manager, rules list and Rule detail box: an importance, filled into RulesVm_CondImportanceIs and RulesVm_ActSetImportance.

- high →   `RulesVm_ImportanceHigh`
  - Context: Rules Manager, rules list and Rule detail box: an importance, filled into RulesVm_CondImportanceIs and RulesVm_ActSetImportance.

- any of {0} →   `RulesVm_AnyOf`
  - Placeholders stay as they are: {0} is the values, separated by RulesVm_ListSeparator.
  - Context: Rules Manager, rules list and Rule detail box: several values one condition accepts, any of which matches. {0} is the values, separated by RulesVm_ListSeparator.

- '{0}' →   `RulesVm_QuotedValue`
  - Placeholders such as {0} stay as they are.
  - Context: Rules Manager, rules list and Rule detail box: a value a client-side rule's condition matches, in quotes. Use your language's own quotation marks if it prefers them.

- move to {0} →   `RulesVm_ActMoveTo`
  - Placeholders stay as they are: {0} is the folder's name, or RulesVm_AnotherFolder.
  - Context: Rules Manager, rules list and Rule detail box: an action. {0} is the folder's name, or RulesVm_AnotherFolder.

- copy to {0} →   `RulesVm_ActCopyTo`
  - Placeholders stay as they are: {0} is the folder's name, or RulesVm_AnotherFolder.
  - Context: Rules Manager, rules list and Rule detail box: an action. {0} is the folder's name, or RulesVm_AnotherFolder.

- mark as read →   `RulesVm_ActMarkAsRead`
  - Context: Rules Manager, rules list and Rule detail box: an action.

- mark as unread →   `RulesVm_ActMarkAsUnread`
  - Context: Rules Manager, rules list and Rule detail box: an action of a client-side rule.

- set importance to {0} →   `RulesVm_ActSetImportance`
  - Placeholders stay as they are: {0} is RulesVm_ImportanceLow, RulesVm_ImportanceNormal or RulesVm_ImportanceHigh.
  - Context: Rules Manager, rules list and Rule detail box: an action. {0} is RulesVm_ImportanceLow, RulesVm_ImportanceNormal or RulesVm_ImportanceHigh.

- move to Deleted Items →   `RulesVm_ActMoveToDeletedItems`
  - Context: Rules Manager, rules list and Rule detail box: the Delete action of a server-side rule. "Deleted Items" is the Microsoft 365 folder's name; use the name Outlook uses in your language.

- move to Trash →   `RulesVm_ActMoveToTrash`
  - Context: Rules Manager, rules list and Rule detail box: the Delete action of a client-side rule.

- forward to {0} →   `RulesVm_ActForwardTo`
  - Placeholders stay as they are: {0} is the addresses, separated by RulesVm_ListSeparator.
  - Context: Rules Manager, rules list and Rule detail box: an action. {0} is the addresses, separated by RulesVm_ListSeparator.

- stop processing more rules →   `RulesVm_ActStopProcessing`
  - Context: Rules Manager, rules list and Rule detail box: an action.

- play sound {0} →   `RulesVm_ActPlaySound`
  - Placeholders stay as they are: {0} is the sound's name.
  - Context: Rules Manager, rules list and Rule detail box: an action of a client-side rule. {0} is the sound's name.

- play the default sound →   `RulesVm_ActPlayDefaultSound`
  - Context: Rules Manager, rules list and Rule detail box: an action of a client-side rule that plays the sound scheme's rule sound.

#### Translate together: From any of these addresses (comma-separated) / From any of these a...

- From any of these addresses (comma-separated) →   `ServerRule_FromAddresses`
  - Context: Rule editor window (New rule / Edit rule): checkbox that switches on the condition.
- From any of these addresses →   `ServerRule_FromAddressesName`
  - Context: Rule editor window (New rule / Edit rule): screen reader name of the text box after the checkbox; also names the box in ServerRule_AddressUnclosed. The visible text is ServerRule_FromAddresses; keep this a short label.

#### Translate together: Sent to any of these addresses, in To or Cc (comma-separated) / Sen...

- Sent to any of these addresses, in To or Cc (comma-separated) →   `ServerRule_SentTo`
  - Context: Rule editor window (New rule / Edit rule): checkbox that switches on the condition.
- Sent to any of these addresses →   `ServerRule_SentToName`
  - Context: Rule editor window (New rule / Edit rule): screen reader name of the text box after the checkbox; also names the box in ServerRule_AddressUnclosed. The visible text is ServerRule_SentTo; keep this a short label.

#### Translate together: Advanced conditions & actions / Advanced conditions and actions

- Advanced conditions & actions →   `ServerRule_Advanced`
  - Context: Rule editor window (New rule / Edit rule): heading of the expandable section of less common conditions and actions.
- Advanced conditions and actions →   `ServerRule_AdvancedName`
  - Context: Rule editor window (New rule / Edit rule): screen reader name of the expandable section. The visible text is ServerRule_Advanced; keep this a short label, with the word for "and" written out.

#### Translate together: Forward to (comma-separated) / Forward to

- Forward to (comma-separated) →   `ServerRule_ForwardTo`
  - Context: Rule editor window (New rule / Edit rule), Advanced section: label above the box of addresses to forward to.
- Forward to →   `ServerRule_ForwardToName`
  - Context: Rule editor window (New rule / Edit rule): screen reader name of the Forward to box; also names the box in ServerRule_AddressUnclosed. The visible text is ServerRule_ForwardTo; keep this a short label.

- {0} has a quotation mark or < that is never closed. →   `ServerRule_AddressUnclosed`
  - Placeholders stay as they are: {0} is the box's name: ServerRule_FromAddressesName, ServerRule_SentToName or ServerRule_ForwardToName.
  - Context: Rule editor window (New rule / Edit rule): error shown and announced on Save. {0} is the box's name: ServerRule_FromAddressesName, ServerRule_SentToName or ServerRule_ForwardToName.

- {0} has an entry with no address. →   `ServerRule_AddressWithoutAddress`
  - Placeholders stay as they are: {0} is the box's name: ServerRule_FromAddressesName, ServerRule_SentToName or ServerRule_ForwardToName.
  - Context: Rule editor window (New rule / Edit rule): error shown and announced on Save. {0} is the box's name: ServerRule_FromAddressesName, ServerRule_SentToName or ServerRule_ForwardToName.

- {0} only works in a client-side rule, but {1} only works in a server-side rule. Remove one to save. →   `ServerRule_ConflictClientAndServerOnly`
  - Placeholders such as {0} stay as they are.
  - Context: Rule editor window (New rule / Edit rule): error shown and announced on Save. {0} and {1} are lists of options, such as "Mark as unread" (ServerRule_FeatureMarkAsUnread) and "Forward" (ServerRule_FeatureForward).

- {0} only works in a client-side rule, which {1}. Change one to save. →   `ServerRule_ConflictClientOnlyLimits`
  - Placeholders stay as they are: {0} is a list of options, such as "Mark as read"; {1} is what a client-side rule can't do (ServerRule_LimitMoveAndDelete).
  - Context: Rule editor window (New rule / Edit rule): error shown and announced on Save. {0} is a list of options, such as "Mark as read"; {1} is what a client-side rule can't do (ServerRule_LimitMoveAndDelete).

- This account only supports client-side rules, which {0}. Change one to save. →   `ServerRule_ConflictAccountLimits`
  - Placeholders stay as they are: {0} is what a client-side rule can't do (ServerRule_LimitMoveAndDelete).
  - Context: Rule editor window (New rule / Edit rule): error shown and announced on Save. {0} is what a client-side rule can't do (ServerRule_LimitMoveAndDelete).

- {0} only works in a client-side rule, and this rule runs on the server. Remove it to save. →   `ServerRule_ServerEditError`
  - Placeholders stay as they are: {0} is a list of options, such as "Mark as read".
  - Context: Rule editor window (New rule / Edit rule): error shown and announced on Save of a server-side rule. {0} is a list of options, such as "Mark as read".

- can't both move and delete a message →   `ServerRule_LimitMoveAndDelete`
  - Context: Rule editor window (New rule / Edit rule): what a client-side rule can't do, following "a client-side rule, which" in the Save errors.

- can't use Subject contains and Subject or body contains at the same time →   `ServerRule_LimitTwoSubjectConditions`
  - Context: Rule editor window (New rule / Edit rule): what a client-side rule can't do, following "a client-side rule, which" in the Save errors.

- the “sent to me” condition →   `ServerRule_FeatureSentToMe`
  - Context: Rule editor window (New rule / Edit rule): an option named in the Save errors.

- the “sent only to me” condition →   `ServerRule_FeatureSentOnlyToMe`
  - Context: Rule editor window (New rule / Edit rule): an option named in the Save errors.

- the importance condition →   `ServerRule_FeatureImportance`
  - Context: Rule editor window (New rule / Edit rule): an option named in the Save errors.

- {0} (multiple values) →   `ServerRule_UnsupportedMultipleValues`
  - Placeholders stay as they are: {0} is the condition's name.
  - Context: Rules Manager, Rule detail box: a condition QuickMail can't edit because it has several values. {0} is the condition's name.

- {0} (an entry QuickMail can't represent) →   `ServerRule_UnsupportedEntry`
  - Placeholders stay as they are: {0} is its name.
  - Context: Rules Manager, Rule detail box: a condition or action QuickMail can't edit because of one of its addresses. {0} is its name.

- header contains →   `ServerRule_UnsupportedHeaderContains`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("headerContains") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- recipient contains →   `ServerRule_UnsupportedRecipientContains`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("recipientContains") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- sent CC to me →   `ServerRule_UnsupportedSentCcMe`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("sentCcMe") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- sent to or CC me →   `ServerRule_UnsupportedSentToOrCcMe`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("sentToOrCcMe") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- not sent to me →   `ServerRule_UnsupportedNotSentToMe`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("notSentToMe") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- categories →   `ServerRule_UnsupportedCategories`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("categories") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- sensitivity →   `ServerRule_UnsupportedSensitivity`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("sensitivity") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- message flag →   `ServerRule_UnsupportedMessageActionFlag`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("messageActionFlag") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- message size →   `ServerRule_UnsupportedWithinSizeRange`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("withinSizeRange") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- automatic forward →   `ServerRule_UnsupportedIsAutomaticForward`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isAutomaticForward") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- meeting request →   `ServerRule_UnsupportedIsMeetingRequest`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isMeetingRequest") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- meeting response →   `ServerRule_UnsupportedIsMeetingResponse`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isMeetingResponse") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- read receipt →   `ServerRule_UnsupportedIsReadReceipt`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isReadReceipt") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- permission controlled →   `ServerRule_UnsupportedIsPermissionControlled`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isPermissionControlled") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- signed →   `ServerRule_UnsupportedIsSigned`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isSigned") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- encrypted →   `ServerRule_UnsupportedIsEncrypted`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isEncrypted") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- voicemail →   `ServerRule_UnsupportedIsVoicemail`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isVoicemail") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- approval request →   `ServerRule_UnsupportedIsApprovalRequest`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isApprovalRequest") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- automatic reply →   `ServerRule_UnsupportedIsAutomaticReply`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isAutomaticReply") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- non-delivery report →   `ServerRule_UnsupportedIsNonDeliveryReport`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("isNonDeliveryReport") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- forward as attachment →   `ServerRule_UnsupportedForwardAsAttachmentTo`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("forwardAsAttachmentTo") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- redirect to →   `ServerRule_UnsupportedRedirectTo`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("redirectTo") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- assign categories →   `ServerRule_UnsupportedAssignCategories`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("assignCategories") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- permanently delete →   `ServerRule_UnsupportedPermanentDelete`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("permanentDelete") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.

- exceptions →   `ServerRule_UnsupportedExceptions`
  - Context: Rules Manager, Rule detail box: name of a Microsoft 365 rule condition or action ("exceptions") that QuickMail can't edit, listed in RulesVm_DetailUnsupportedNamed. Use the words Outlook uses in your language.
