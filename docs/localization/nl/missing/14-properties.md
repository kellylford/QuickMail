# Properties: strings that still need Dutch

68 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: Full headers, Copy raw headers, Copy all, Close.

#### Translate together: Full _headers / Full headers

- Full _headers →   `Properties_FullHeaders`
  - Context: Properties window (a message's properties): button that lists the message's full headers. The underscore marks the access key, which must be unique within the group listed above.
- Full headers →   `Properties_FullHeadersName`
  - Context: Properties window: screen reader name of Full headers. Use the same words as Properties_FullHeaders, without the underscore.

#### Translate together: Copy _raw headers / Copy raw headers

- Copy _raw headers →   `Properties_CopyRawHeaders`
  - Context: Properties window: button that copies the message's header block as the server holds it. The underscore marks the access key, which must be unique within the group listed above.
- Copy raw headers →   `Properties_CopyRawHeadersName`
  - Context: Properties window: screen reader name of Copy raw headers. Use the same words as Properties_CopyRawHeaders, without the underscore.

#### Translate together: Copy _all / Copy all properties

- Copy _all →   `Properties_CopyAll`
  - Context: Properties window: button that copies every property. The underscore marks the access key, which must be unique within the group listed above.
- Copy all properties →   `Properties_CopyAllName`
  - Context: Properties window: screen reader name of Copy all. The visible text is Properties_CopyAll.

#### Translate together: _Close / Close

- _Close →   `Properties_Close`
  - Context: Properties window: button that closes the window. The underscore marks the access key, which must be unique within the group listed above.
- Close →   `Properties_CloseName`
  - Context: Properties window: screen reader name of Close. Use the same words as Properties_Close, without the underscore.

### Other strings

- {0}: {1} →   `PropertiesVm_Row`
  - Placeholders stay as they are: {0} is the field (PropertiesVm_Subject); {1} is its value.
  - Context: Properties window: one property as it is copied and as a screen reader names its row. {0} is the field (PropertiesVm_Subject); {1} is its value.

#### Translate together: Full headers loaded, {0:N0} header / Full headers loaded, {0:N0} he...

- Full headers loaded, {0:N0} header →   `PropertiesVm_HeadersLoaded_One`
  - Singular: used when the count is 1. The plural is `PropertiesVm_HeadersLoaded_Other`.
  - Context: Properties window: spoken when the full headers are listed. {0} is how many there are (1).
- Full headers loaded, {0:N0} headers →   `PropertiesVm_HeadersLoaded_Other`
  - Plural: used for any other count. The singular is `PropertiesVm_HeadersLoaded_One`.
  - Context: Properties window: spoken when the full headers are listed. {0} is how many there are.

#### Translate together: Full headers loaded, {0:N0} header, truncated / Full headers loaded...

- Full headers loaded, {0:N0} header, truncated →   `PropertiesVm_HeadersLoadedTruncated_One`
  - Singular: used when the count is 1. The plural is `PropertiesVm_HeadersLoadedTruncated_Other`.
  - Context: Properties window: spoken when the full headers are listed and the block was longer than 1 MB. {0} is how many there are (1).
- Full headers loaded, {0:N0} headers, truncated →   `PropertiesVm_HeadersLoadedTruncated_Other`
  - Plural: used for any other count. The singular is `PropertiesVm_HeadersLoadedTruncated_One`.
  - Context: Properties window: spoken when the full headers are listed and the block was longer than 1 MB. {0} is how many there are.

#### Translate together: {0:N0} more header not listed. Copy raw headers copies them all. / ...

- {0:N0} more header not listed. Copy raw headers copies them all. →   `PropertiesVm_MoreHeadersValue_One`
  - Singular: used when the count is 1. The plural is `PropertiesVm_MoreHeadersValue_Other`.
  - Context: Properties window: value of the More headers row. {0} is how many headers were left out (1). "Copy raw headers" names the button Properties_CopyRawHeaders, without the underscore.
- {0:N0} more headers not listed. Copy raw headers copies them all. →   `PropertiesVm_MoreHeadersValue_Other`
  - Plural: used for any other count. The singular is `PropertiesVm_MoreHeadersValue_One`.
  - Context: Properties window: value of the More headers row. {0} is how many headers were left out. "Copy raw headers" names the button Properties_CopyRawHeaders, without the underscore.

- Truncated →   `PropertiesVm_Truncated`
  - Context: Properties window: field name of the row that says the headers were cut off.

- {0}… (shortened; Copy raw headers has all of it) →   `PropertiesVm_Shortened`
  - Placeholders stay as they are: {0} is the start of the value.
  - Context: Properties window: a header's value cut short because it is very long. {0} is the start of the value. "Copy raw headers" names the button Properties_CopyRawHeaders, without the underscore.

- Sender Group Properties →   `PropertiesVm_SenderGroupTitle`
  - Context: Properties window: title when it shows a group of messages from one sender.

- Recipient Group Properties →   `PropertiesVm_RecipientGroupTitle`
  - Context: Properties window: title when it shows a group of messages to one recipient.

- Identity →   `PropertiesVm_SectionIdentity`
  - Context: Properties window, account: section heading over the name and address.

- Incoming (POP3) →   `PropertiesVm_SectionIncomingPop3`
  - Context: Properties window, account: section heading. POP3 is a protocol name.

- Incoming (IMAP) →   `PropertiesVm_SectionIncomingImap`
  - Context: Properties window, account: section heading. IMAP is a protocol name.

- Incoming (Microsoft 365) →   `PropertiesVm_SectionIncomingMicrosoft365`
  - Context: Properties window, account: section heading. Microsoft 365 is a product name.

- Outgoing (SMTP) →   `PropertiesVm_SectionOutgoingSmtp`
  - Context: Properties window, account: section heading. SMTP is a protocol name.

- Outgoing (Microsoft 365) →   `PropertiesVm_SectionOutgoingMicrosoft365`
  - Context: Properties window, account: section heading. Microsoft 365 is a product name.

- Contact →   `PropertiesVm_SectionContact`
  - Context: Properties window, contact: section heading.

- Conversation →   `PropertiesVm_SectionConversation`
  - Context: Properties window, conversation: section heading.

- Members →   `PropertiesVm_SectionMembers`
  - Context: Properties window, contact group: section heading over the list of members.

- Headers →   `PropertiesVm_SectionHeaders`
  - Context: Properties window, message: section heading over From, To, Subject and the rest.

- Storage →   `PropertiesVm_SectionStorage`
  - Context: Properties window, message: section heading over where the message is kept.

- Content →   `PropertiesVm_SectionContent`
  - Context: Properties window, message: section heading over the body's format and attachments.

- Sender Group →   `PropertiesVm_SectionSenderGroup`
  - Context: Properties window: section heading for a group of messages from one sender.

- Recipient Group →   `PropertiesVm_SectionRecipientGroup`
  - Context: Properties window: section heading for a group of messages to one recipient.

- Port →   `PropertiesVm_Port`
  - Context: Properties window, account: field name; its value is a network port number.

- Security →   `PropertiesVm_Security`
  - Context: Properties window, account: field name; its value is SSL/TLS or STARTTLS.

- Username →   `PropertiesVm_Username`
  - Context: Properties window, account: field name; the name the account signs in with.

- Size →   `PropertiesVm_Size`
  - Context: Properties window, attachment: field name.

- Participants →   `PropertiesVm_Participants`
  - Context: Properties window, conversation: field name; who wrote the messages.

- Newest →   `PropertiesVm_Newest`
  - Context: Properties window, conversation: field name; the date of the newest message.

- Oldest →   `PropertiesVm_Oldest`
  - Context: Properties window, conversation: field name; the date of the oldest message.

- Type →   `PropertiesVm_Type`
  - Context: Properties window, folder: field name.

- Members →   `PropertiesVm_Members`
  - Context: Properties window, contact group: field name; its value is PropertiesVm_MembersValue_One or _Other.

- Reply-To →   `PropertiesVm_ReplyTo`
  - Context: Properties window, message: field name of the reply address. A label of this window, not the raw header name.

- Message-ID →   `PropertiesVm_MessageId`
  - Context: Properties window, message: field name of the message's unique id. A technical name; most mail programs keep it as it is.

- IMAP UID →   `PropertiesVm_ImapUid`
  - Context: Properties window, message: field name of the message's number on the server. A technical name; keep it.

- Senders →   `PropertiesVm_Senders`
  - Context: Properties window, sender group: field name when the messages came from more than one address under the same name.

- Recipient →   `PropertiesVm_Recipient`
  - Context: Properties window, recipient group: field name of who the messages went to.

- Latest →   `PropertiesVm_Latest`
  - Context: Properties window, sender group: field name; the date of the newest message.

- (none) →   `PropertiesVm_NoneBracketed`
  - Context: Properties window: a value that is empty (no subject, no Cc, no special use).

- (not loaded) →   `PropertiesVm_NotLoaded`
  - Context: Properties window, message: value of Cc, Reply-To and Message-ID when the message's body has not been downloaded yet.

- (unnamed) →   `PropertiesVm_Unnamed`
  - Context: Properties window, attachment: value of File name when the attachment has none.

- Unknown →   `PropertiesVm_Unknown`
  - Context: Properties window, attachment: value of Size when it is not known.

- Yes →   `PropertiesVm_Yes`
  - Context: Properties window, folder: value of Excluded from All Mail.

- No →   `PropertiesVm_No`
  - Context: Properties window, folder: value of Excluded from All Mail.

- OAuth2 (Microsoft 365) →   `PropertiesVm_AuthMicrosoft`
  - Context: Properties window, account: value of Authentication. OAuth2 and Microsoft 365 are names; keep them.

- OAuth2 (Google / Gmail) →   `PropertiesVm_AuthGoogle`
  - Context: Properties window, account: value of Authentication. OAuth2, Google and Gmail are names; keep them.

- {0} B →   `PropertiesVm_SizeBytes`
  - Placeholders stay as they are: {0} is the number.
  - Context: Properties window, attachment: a size in bytes. {0} is the number. Also used for an attachment's size in the attachment lists of the main window, the message window and the compose window, and in a saved message's details.

- {0:F1} KB →   `PropertiesVm_SizeKilobytes`
  - Context: Properties window, attachment: a size in kilobytes. {0} is the number.

- {0:F1} MB →   `PropertiesVm_SizeMegabytes`
  - Context: Properties window, attachment: a size in megabytes. {0} is the number.

#### Translate together: {1} of {0} / {1} of {0}

- {1} of {0} →   `PropertiesVm_MembersValue_One`
  - Singular: used when the count is 1. The plural is `PropertiesVm_MembersValue_Other`.
  - Placeholders stay as they are: {0} is the number of members (1); {1} is how many of them still have a contact.
  - Context: Properties window, contact group: value of Members. {0} is the number of members (1); {1} is how many of them still have a contact.
- {1} of {0} →   `PropertiesVm_MembersValue_Other`
  - Plural: used for any other count. The singular is `PropertiesVm_MembersValue_One`.
  - Placeholders stay as they are: {0} is the number of members; {1} is how many of them still have a contact.
  - Context: Properties window, contact group: value of Members. {0} is the number of members; {1} is how many of them still have a contact.

- Inbox →   `PropertiesVm_KindInbox`
  - Context: Properties window, folder: value of Special use.

- Drafts →   `PropertiesVm_KindDrafts`
  - Context: Properties window, folder: value of Special use.

- Trash →   `PropertiesVm_KindTrash`
  - Context: Properties window, folder: value of Special use.

- Junk →   `PropertiesVm_KindJunk`
  - Context: Properties window, folder: value of Special use.

#### Translate together: {0} attachment / {0} attachments

- {0} attachment →   `PropertiesVm_AttachmentCount_One`
  - Singular: used when the count is 1. The plural is `PropertiesVm_AttachmentCount_Other`.
  - Placeholders stay as they are: {0} is the number (1).
  - Context: Properties window, message: value of Attachments. {0} is the number (1).
- {0} attachments →   `PropertiesVm_AttachmentCount_Other`
  - Plural: used for any other count. The singular is `PropertiesVm_AttachmentCount_One`.
  - Placeholders stay as they are: {0} is the number.
  - Context: Properties window, message: value of Attachments. {0} is the number.

- ,  →   `PropertiesVm_StatusSeparator`
  - Context: Properties window, message: what goes between the words of Status (Unread, Replied). A comma and a space in English.
