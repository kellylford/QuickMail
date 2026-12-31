# Outbox: strings that still need Dutch

2 strings. Write the Dutch after the arrow and keep the key in backticks.

- Waiting to send: could not check the server's certificate →   `Outbox_WaitingToSendCertificate`
  - Context: Message list, Outbox folder: a row's state while it waits to be sent, when the server's security certificate could not be checked. It is Outbox_WaitingToSend, then the reason as in Certificate_ShortReason.

- Waiting to upload draft: could not check the server's certificate →   `Outbox_WaitingToUploadDraftCertificate`
  - Context: Message list, Outbox folder: a row's state while a draft waits to be uploaded, when the server's security certificate could not be checked. It is Outbox_WaitingToUploadDraft, then the reason as in Certificate_ShortReason.
