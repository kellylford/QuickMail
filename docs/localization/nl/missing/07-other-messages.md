# Other messages: strings that still need Dutch

22 strings. Write the Dutch after the arrow and keep the key in backticks.

## Certificate

- QuickMail did not connect because it could not check whether the server's certificate has been revoked. Antivirus mail scanning or a network that blocks the check may be the cause. Try turning off mail scanning in your antivirus program, or try another network. →   `Certificate_Explanation`
  - Context: Status line and spoken, when a connection was refused because Windows could not find out whether the mail server's security certificate was withdrawn (revoked). Also placed after other sentences, and after a colon or dash in AccountEditor_ProbeFailed and ComposeVm_SendFailed.

#### Translate together: could not check the server's certificate / QuickMail could not chec...

- could not check the server's certificate →   `Certificate_ShortReason`
  - Context: The short form of Certificate_Explanation, placed after a colon as in: Could not empty Work: could not check the server's certificate. Starts in lower case for that reason.
- QuickMail could not check the server's certificate. →   `Certificate_ShortSentence`
  - Context: The short form of Certificate_Explanation as its own sentence. Follows another one, such as MainVm_MessageNotOffline. Translate it together with Certificate_ShortReason.

- {0} For {1}, {2} →   `Certificate_ForAccounts`
  - Placeholders stay as they are: {0} is the result, a full sentence; {1} is one or more account names; {2} is Certificate_Explanation, a full sentence that starts with QuickMail.
  - Context: Status line and spoken, after Send and Receive when only some accounts could not check the server's certificate. {0} is the result, a full sentence; {1} is one or more account names; {2} is Certificate_Explanation, a full sentence that starts with QuickMail.

- {0} and {1} →   `Certificate_ListAnd`
  - Placeholders stay as they are: {0} is every name but the last, separated by commas (the program adds the commas); {1} is the last.
  - Context: Joins the account names in Certificate_ForAccounts, as in "Work, Home and School". {0} is every name but the last, separated by commas (the program adds the commas); {1} is the last.

## Quoted Original

#### Translate together: On {0}, {1} wrote: / Forwarded message / From: {0} / Date: {0} / Su...

- On {0}, {1} wrote: →   `QuotedOriginal_Attribution`
  - Placeholders stay as they are: {0} is the date and time, in the Windows regional format; {1} is the sender.
  - Context: Sent in mail: the line above the quoted original in a reply. {0} is the date and time, in the Windows regional format; {1} is the sender. Keep both on one line.
- Forwarded message →   `QuotedOriginal_ForwardedMessage`
  - Context: Sent in mail: the heading above the original in a forwarded message. The program puts dashes on both sides. Translate it together with QuotedOriginal_Attribution.
- From: {0} →   `QuotedOriginal_From`
  - Placeholders stay as they are: {0} is the sender.
  - Context: Sent in mail: a line above the original in a forwarded message, under QuotedOriginal_ForwardedMessage. {0} is the sender. Translate it together with QuotedOriginal_Attribution.
- Date: {0} →   `QuotedOriginal_Date`
  - Placeholders stay as they are: {0} is the date and time, in the Windows regional format.
  - Context: Sent in mail: a line above the original in a forwarded message, under QuotedOriginal_ForwardedMessage. {0} is the date and time, in the Windows regional format. Translate it together with QuotedOriginal_Attribution.
- Subject: {0} →   `QuotedOriginal_Subject`
  - Placeholders stay as they are: {0} is the subject.
  - Context: Sent in mail: a line above the original in a forwarded message, under QuotedOriginal_ForwardedMessage. {0} is the subject. Translate it together with QuotedOriginal_Attribution.
- To: {0} →   `QuotedOriginal_To`
  - Placeholders stay as they are: {0} is the recipients.
  - Context: Sent in mail: a line above the original in a forwarded message, under QuotedOriginal_ForwardedMessage. {0} is the recipients. Translate it together with QuotedOriginal_Attribution.

## Date Field

- That date wasn't understood. The date is still {0}. →   `DateField_NotUnderstood`
  - Placeholders stay as they are: {0} is that date, such as Monday, August 3, 2026.
  - Context: Spoken when what was typed in a date field is not a date, and the field has gone back to what it was. {0} is that date, such as Monday, August 3, 2026.

- That date wasn't understood. The date is still blank. →   `DateField_NotUnderstoodBlank`
  - Context: Spoken when what was typed in a date field is not a date, and the field has gone back to being empty.

- That time wasn't understood. The time is still {0}. →   `DateField_TimeNotUnderstood`
  - Placeholders stay as they are: {0} is that time, such as 9:00 AM.
  - Context: Spoken when what was typed in a time field is not a time, and the field has gone back to what it was. {0} is that time, such as 9:00 AM.

- That number wasn't understood. The number is still {0}. →   `DateField_NumberNotUnderstood`
  - Placeholders stay as they are: {0} is that number.
  - Context: Spoken when what was typed in a number field is not a number, and the field has gone back to what it was. {0} is that number.

- This can't be blank. It is still {0}. →   `DateField_NotBlank`
  - Placeholders stay as they are: {0} is that date, time or number.
  - Context: Spoken when a date, time or number field was emptied, which it can't be, and it has gone back to what it was. {0} is that date, time or number.

## Date Words

- today →   `DateWords_Today`
  - Context: Not shown: the word people can type in a date field for today. You can give more than one, separated by commas; put the most common first. Lower case. The English words keep working too.

- tomorrow, tom →   `DateWords_Tomorrow`
  - Context: Not shown: the words people can type in a date field for tomorrow. The shorter word is an abbreviation; leave it out if people don't use one in your language. You can give more than one, separated by commas; put the most common first. Lower case. The English words keep working too.

- yesterday, yest →   `DateWords_Yesterday`
  - Context: Not shown: the words people can type in a date field for yesterday. The shorter word is an abbreviation; leave it out if people don't use one in your language. You can give more than one, separated by commas; put the most common first. Lower case. The English words keep working too.

- next →   `DateWords_Next`
  - Context: Not shown: the word people can type in a date field before the name of a day, as in next tuesday. It always means a day after today: typed on a Tuesday, next tuesday is a week later. One word each, without the name of the day; the program already knows the names of the days in your language. You can give more than one, separated by commas; put the most common first. Lower case. The English words keep working too.

- noon, midday →   `DateWords_Noon`
  - Context: Not shown: the words people can type in a time field for 12:00. You can give more than one, separated by commas; put the most common first. Lower case. The English words keep working too.

- midnight →   `DateWords_Midnight`
  - Context: Not shown: the word people can type in a time field for 0:00. You can give more than one, separated by commas; put the most common first. Lower case. The English words keep working too.
