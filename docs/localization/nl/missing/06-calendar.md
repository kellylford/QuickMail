# Calendar: strings that still need Dutch

167 strings. Write the Dutch after the arrow and keep the key in backticks.

### Access key group

The access keys (the underscore letters) in this group must all be different. The group is: All day, Invite, Save.

#### Translate together: _All day / All day

- _All day →   `EventEditor_AllDay`
  - Context: Appointment editor: check box that makes the appointment last whole days. The underscore marks the access key, which must be unique within the group listed above.
- All day →   `EventEditor_AllDayName`
  - Context: Appointment editor: screen reader name of the All day check box. The visible text is EventEditor_AllDay; the same words without the underscore.

#### Translate together: _Invite: / Invite

- _Invite: →   `EventEditor_InviteLabel`
  - Context: Appointment editor: label before the box of email addresses to invite. The underscore marks the access key, which must be unique within the group listed above.
- Invite →   `EventEditor_InviteName`
  - Context: Appointment editor: screen reader name of the Invite box, and the field name in the announcement made when an address suggestion is put into it ("… added in Invite field"). Use the same words as EventEditor_InviteLabel, without the underscore or the colon.

#### Translate together: _Save / Save appointment / Save appointment

- _Save →   `EventEditor_Save`
  - Context: Appointment editor: button that saves the appointment. The underscore marks the access key, which must be unique within the group listed above.
- Save appointment →   `EventEditor_SaveName`
  - Context: Appointment editor: screen reader name of the Save button. The visible text is EventEditor_Save; keep this a short label.
- Save appointment →   `EventEditor_CommandSave`
  - Context: Appointment editor, command palette (Ctrl+Shift+P): command that saves the appointment. Use the same words as EventEditor_SaveName.

### Other strings

- Event Invitation →   `EventCard_Title`
  - Context: Reading pane and message window: heading of the card shown above a meeting invitation.

- This event has been cancelled by the organizer. →   `EventCard_Cancelled`
  - Context: Invitation card: shown when the invitation cancels the meeting.

#### Translate together: Event: / Event: {0}

- Event: →   `EventCard_Event`
  - Context: Invitation card: label before the meeting's title.
- Event: {0} →   `EventCard_SummaryEvent`
  - Placeholders stay as they are: {0} is the meeting's title.
  - Context: Invitation card: a line of the card's screen reader name. {0} is the meeting's title. Use the same words as EventCard_Event.

#### Translate together: Organizer: / Organizer: {0}

- Organizer: →   `EventCard_Organizer`
  - Context: Invitation card: label before the organizer's name or address.
- Organizer: {0} →   `EventCard_SummaryOrganizer`
  - Placeholders stay as they are: {0} is the organizer's name or address.
  - Context: Invitation card: a line of the card's screen reader name. {0} is the organizer's name or address. Use the same words as EventCard_Organizer.

#### Translate together: When: / When: {0} / When: {0} - {1}

- When: →   `EventCard_When`
  - Context: Invitation card: label before the meeting's date and time.
- When: {0} →   `EventCard_SummaryWhen`
  - Placeholders stay as they are: {0} is the start date and time.
  - Context: Invitation card: a line of the card's screen reader name, for a meeting with no end time. {0} is the start date and time. Use the same words as EventCard_When.
- When: {0} - {1} →   `EventCard_SummaryWhenUntil`
  - Placeholders stay as they are: {0} is the start date and time, {1} the end time.
  - Context: Invitation card: a line of the card's screen reader name. {0} is the start date and time, {1} the end time. Use the same words as EventCard_When.

#### Translate together: Accept / Accept invitation

- Accept →   `EventCard_Accept`
  - Context: Invitation card: button that accepts the meeting.
- Accept invitation →   `EventCard_AcceptName`
  - Context: Invitation card: screen reader name of the Accept button. The visible text is EventCard_Accept; begin with the same word.

#### Translate together: Tentative / Tentatively accept invitation

- Tentative →   `EventCard_Tentative`
  - Context: Invitation card: button that tentatively accepts the meeting.
- Tentatively accept invitation →   `EventCard_TentativeName`
  - Context: Invitation card: screen reader name of the Tentative button. The visible text is EventCard_Tentative; translate the two together.

#### Translate together: Decline / Decline invitation

- Decline →   `EventCard_Decline`
  - Context: Invitation card: button that declines the meeting.
- Decline invitation →   `EventCard_DeclineName`
  - Context: Invitation card: screen reader name of the Decline button. The visible text is EventCard_Decline; begin with the same word.

- Does not repeat →   `EventEditor_RepeatNone`
  - Context: Appointment editor: Repeat list item, the appointment happens once.

#### Translate together: Sun / Sunday

- Sun →   `EventEditor_Sun`
  - Context: Appointment editor: weekly repeat check box, short for Sunday.
- Sunday →   `EventEditor_SundayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Sun, the short form of this day.

#### Translate together: Mon / Monday

- Mon →   `EventEditor_Mon`
  - Context: Appointment editor: weekly repeat check box, short for Monday.
- Monday →   `EventEditor_MondayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Mon, the short form of this day.

#### Translate together: Tue / Tuesday

- Tue →   `EventEditor_Tue`
  - Context: Appointment editor: weekly repeat check box, short for Tuesday.
- Tuesday →   `EventEditor_TuesdayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Tue, the short form of this day.

#### Translate together: Wed / Wednesday

- Wed →   `EventEditor_Wed`
  - Context: Appointment editor: weekly repeat check box, short for Wednesday.
- Wednesday →   `EventEditor_WednesdayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Wed, the short form of this day.

#### Translate together: Thu / Thursday

- Thu →   `EventEditor_Thu`
  - Context: Appointment editor: weekly repeat check box, short for Thursday.
- Thursday →   `EventEditor_ThursdayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Thu, the short form of this day.

#### Translate together: Fri / Friday

- Fri →   `EventEditor_Fri`
  - Context: Appointment editor: weekly repeat check box, short for Friday.
- Friday →   `EventEditor_FridayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Fri, the short form of this day.

#### Translate together: Sat / Saturday

- Sat →   `EventEditor_Sat`
  - Context: Appointment editor: weekly repeat check box, short for Saturday.
- Saturday →   `EventEditor_SaturdayName`
  - Context: Appointment editor: screen reader name of the weekly repeat check box. The visible text is EventEditor_Sat, the short form of this day.

- This is a repeating event. Choose what to change: this event only, or all events in the series. Tab through the fields. In a date or time field, use the up and down arrows to change the value, or type one. Press Control plus Enter to save, Escape to cancel. →   `EventEditor_HintRecurring`
  - Context: Appointment editor: tip announced to screen readers when the editor opens on one occurrence of a repeating appointment. The same as EventEditor_Hint with a first part added; "this event only" and "all events in the series" name EventEditor_ThisEventOnly and EventEditor_WholeSeries.

- {0} (default calendar) →   `EventEditor_DefaultCalendarTarget`
  - Placeholders stay as they are: {0} is the account's name, such as "Work".
  - Context: Appointment editor: Calendar list item meaning "wherever this account normally files appointments". {0} is the account's name, such as "Work".

- Local →   `Calendar_SourceLocal`
  - Context: Calendar: which calendar an appointment kept on this computer belongs to. Shown in the calendar list's Calendar column and in the appointment editor's read-only Calendar field.

- {0}: {1} →   `Calendar_SourceAccountAndCalendar`
  - Placeholders stay as they are: {0} is the account's name, {1} the calendar's, as in "Apple: Family".
  - Context: Calendar: which calendar an appointment belongs to, in the calendar list's Calendar column and the appointment editor's Calendar field. {0} is the account's name, {1} the calendar's, as in "Apple: Family".

#### Translate together: weeks / weeks

- weeks →   `EventEditorVm_UnitWeeks_One`
  - Singular: used when the count is 1. The plural is `EventEditorVm_UnitWeeks_Other`.
  - Context: Appointment editor: the unit after the number in "every [number] weeks", when the number is 1. English says "weeks" here too; use the word that reads right after the number.
- weeks →   `EventEditorVm_UnitWeeks_Other`
  - Plural: used for any other count. The singular is `EventEditorVm_UnitWeeks_One`.
  - Context: Appointment editor: the unit after the number in "every [number] weeks", for other numbers.

#### Translate together: months / months

- months →   `EventEditorVm_UnitMonths_One`
  - Singular: used when the count is 1. The plural is `EventEditorVm_UnitMonths_Other`.
  - Context: Appointment editor: the unit after the number in "every [number] months", when the number is 1. English says "months" here too; use the word that reads right after the number.
- months →   `EventEditorVm_UnitMonths_Other`
  - Plural: used for any other count. The singular is `EventEditorVm_UnitMonths_One`.
  - Context: Appointment editor: the unit after the number in "every [number] months", for other numbers.

#### Translate together: years / years

- years →   `EventEditorVm_UnitYears_One`
  - Singular: used when the count is 1. The plural is `EventEditorVm_UnitYears_Other`.
  - Context: Appointment editor: the unit after the number in "every [number] years", when the number is 1. English says "years" here too; use the word that reads right after the number.
- years →   `EventEditorVm_UnitYears_Other`
  - Plural: used for any other count. The singular is `EventEditorVm_UnitYears_One`.
  - Context: Appointment editor: the unit after the number in "every [number] years", for other numbers.

- {0} is not an email address. Separate addresses with semicolons. →   `EventEditorVm_NotAnAddress`
  - Placeholders stay as they are: {0} is that entry as typed.
  - Context: Appointment editor: error when an entry in the Invite box is not an email address. {0} is that entry as typed.

#### Translate together: _Go / Go to date

- _Go →   `GoToDate_Go`
  - Context: Go to date window: button that moves the calendar to the date. The underscore marks the access key; it is the window's only one.
- Go to date →   `GoToDate_GoName`
  - Context: Go to date window: screen reader name of the Go button. The visible text is GoToDate_Go; keep this a short label.

- Day: {0} →   `CalendarVm_PeriodDay`
  - Placeholders stay as they are: {0} is the long date.
  - Context: Calendar pane: the heading above the list in Day view, and the start of what is spoken on moving to another day. {0} is the long date.

- Week of {0} to {1} →   `CalendarVm_PeriodWeek`
  - Placeholders stay as they are: {0} is the first day of the week, {1} the last, each as month and day.
  - Context: Calendar pane: the heading above the list in Week view. {0} is the first day of the week, {1} the last, each as month and day.

#### Translate together: {1}. {0} event. / {1}. {0} events.

- {1}. {0} event. →   `CalendarVm_PeriodCount_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_PeriodCount_Other`.
  - Placeholders stay as they are: {1} is the heading (CalendarVm_PeriodDay, a month and year, and so on); {0} is how many events it shows (1).
  - Context: Calendar pane: spoken after moving to another day, week or month, or another view. {1} is the heading (CalendarVm_PeriodDay, a month and year, and so on); {0} is how many events it shows (1).
- {1}. {0} events. →   `CalendarVm_PeriodCount_Other`
  - Plural: used for any other count. The singular is `CalendarVm_PeriodCount_One`.
  - Placeholders stay as they are: {1} is the heading; {0} is how many events it shows.
  - Context: Calendar pane: spoken after moving to another day, week or month, or another view. {1} is the heading; {0} is how many events it shows.

- The invitations were not sent: {0} →   `CalendarVm_InvitationsNotSent`
  - Placeholders stay as they are: {0} is the reason.
  - Context: Calendar pane: spoken after saving a new meeting, when its invitations could not be sent. {0} is the reason.

- The update was not sent: {0} →   `CalendarVm_UpdateNotSent`
  - Placeholders stay as they are: {0} is the reason.
  - Context: Calendar pane: spoken after changing a meeting, when the update to the people invited could not be sent. {0} is the reason.

#### Translate together: Invitation sent to {0} person. / Invitation sent to {0} people.

- Invitation sent to {0} person. →   `CalendarVm_InvitationSent_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_InvitationSent_Other`.
  - Placeholders stay as they are: {0} is how many people were invited (1).
  - Context: Calendar pane: spoken after saving a meeting, at the end of the announcement. {0} is how many people were invited (1).
- Invitation sent to {0} people. →   `CalendarVm_InvitationSent_Other`
  - Plural: used for any other count. The singular is `CalendarVm_InvitationSent_One`.
  - Placeholders stay as they are: {0} is how many people were invited.
  - Context: Calendar pane: spoken after saving a meeting, at the end of the announcement. {0} is how many people were invited.

#### Translate together: Update sent to {0} person. / Update sent to {0} people.

- Update sent to {0} person. →   `CalendarVm_UpdateSent_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_UpdateSent_Other`.
  - Placeholders stay as they are: {0} is how many people were sent the update (1).
  - Context: Calendar pane: spoken after changing a meeting. {0} is how many people were sent the update (1).
- Update sent to {0} people. →   `CalendarVm_UpdateSent_Other`
  - Plural: used for any other count. The singular is `CalendarVm_UpdateSent_One`.
  - Placeholders stay as they are: {0} is how many people were sent the update.
  - Context: Calendar pane: spoken after changing a meeting. {0} is how many people were sent the update.

#### Translate together: Cancellation sent to {0} person. / Cancellation sent to {0} people.

- Cancellation sent to {0} person. →   `CalendarVm_CancellationSent_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_CancellationSent_Other`.
  - Placeholders stay as they are: {0} is how many people were told it is cancelled (1).
  - Context: Calendar pane: spoken after deleting a meeting or removing people from it. {0} is how many people were told it is cancelled (1).
- Cancellation sent to {0} people. →   `CalendarVm_CancellationSent_Other`
  - Plural: used for any other count. The singular is `CalendarVm_CancellationSent_One`.
  - Placeholders stay as they are: {0} is how many people were told it is cancelled.
  - Context: Calendar pane: spoken after deleting a meeting or removing people from it. {0} is how many people were told it is cancelled.

#### Translate together: Calendar updated. {0} event. / Calendar updated. {0} events.

- Calendar updated. {0} event. →   `CalendarVm_Updated_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_Updated_Other`.
  - Placeholders stay as they are: {0} is how many events the list shows (1).
  - Context: Calendar pane: spoken when F5 has reloaded the calendar. {0} is how many events the list shows (1).
- Calendar updated. {0} events. →   `CalendarVm_Updated_Other`
  - Plural: used for any other count. The singular is `CalendarVm_Updated_One`.
  - Placeholders stay as they are: {0} is how many events the list shows.
  - Context: Calendar pane: spoken when F5 has reloaded the calendar. {0} is how many events the list shows.

#### Translate together: Today. {0} event. / Today. {0} events.

- Today. {0} event. →   `CalendarVm_TodayCount_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_TodayCount_Other`.
  - Placeholders stay as they are: {0} is how many there are (1).
  - Context: Calendar pane: spoken when T switches Agenda view to today's appointments. {0} is how many there are (1).
- Today. {0} events. →   `CalendarVm_TodayCount_Other`
  - Plural: used for any other count. The singular is `CalendarVm_TodayCount_One`.
  - Placeholders stay as they are: {0} is how many there are.
  - Context: Calendar pane: spoken when T switches Agenda view to today's appointments. {0} is how many there are.

#### Translate together: All events. {0} event. / All events. {0} events.

- All events. {0} event. →   `CalendarVm_AllEventsCount_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_AllEventsCount_Other`.
  - Placeholders stay as they are: {0} is how many there are (1).
  - Context: Calendar pane: spoken when T switches Agenda view back to every appointment. {0} is how many there are (1).
- All events. {0} events. →   `CalendarVm_AllEventsCount_Other`
  - Plural: used for any other count. The singular is `CalendarVm_AllEventsCount_One`.
  - Placeholders stay as they are: {0} is how many there are.
  - Context: Calendar pane: spoken when T switches Agenda view back to every appointment. {0} is how many there are.

- no date →   `CalendarVm_NoDate`
  - Context: Calendar pane: takes the place of the date and time in CalendarVm_CreatedOn for an appointment with no date. Lowercase in English because it follows a comma.

- Could not save to {0}. Saved to Local Calendar instead. Nobody was invited. →   `CalendarVm_SavedLocallyNobodyInvited`
  - Placeholders stay as they are: {0} is the account's name.
  - Context: Calendar pane: as CalendarVm_SavedLocally, for a meeting with people invited: the local calendar can't send invitations. {0} is the account's name.

- appointment →   `CalendarVm_ExportFileName`
  - Context: Calendar pane: the file name offered when exporting an appointment that has no title, before ".ics". It becomes a file name, so avoid characters Windows doesn't allow in one (\ / : * ? " < > |).

#### Translate together: Imported {0} appointment to Local Calendar. / Imported {0} appointm...

- Imported {0} appointment to Local Calendar. →   `CalendarVm_Imported_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_Imported_Other`.
  - Placeholders stay as they are: {0} is how many appointments were added (1).
  - Context: Calendar pane: spoken after importing .ics files. {0} is how many appointments were added (1).
- Imported {0} appointments to Local Calendar. →   `CalendarVm_Imported_Other`
  - Plural: used for any other count. The singular is `CalendarVm_Imported_One`.
  - Placeholders stay as they are: {0} is how many appointments were added.
  - Context: Calendar pane: spoken after importing .ics files. {0} is how many appointments were added.

#### Translate together: Updated {0} appointment in Local Calendar. / Updated {0} appointmen...

- Updated {0} appointment in Local Calendar. →   `CalendarVm_ImportUpdated_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_ImportUpdated_Other`.
  - Placeholders stay as they are: {0} is how many were updated (1).
  - Context: Calendar pane: spoken after importing .ics files whose appointments were all there already. {0} is how many were updated (1).
- Updated {0} appointments in Local Calendar. →   `CalendarVm_ImportUpdated_Other`
  - Plural: used for any other count. The singular is `CalendarVm_ImportUpdated_One`.
  - Placeholders stay as they are: {0} is how many were updated.
  - Context: Calendar pane: spoken after importing .ics files whose appointments were all there already. {0} is how many were updated.

#### Translate together: Imported {0} appointment to Local Calendar and updated {1}. / Impor...

- Imported {0} appointment to Local Calendar and updated {1}. →   `CalendarVm_ImportedAndUpdated_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_ImportedAndUpdated_Other`.
  - Placeholders stay as they are: {0} is how many were added (1); {1} is how many were updated, worded by CalendarVm_ImportUpdatedTally_One or _Other.
  - Context: Calendar pane: spoken after importing .ics files that added appointments and updated others. {0} is how many were added (1); {1} is how many were updated, worded by CalendarVm_ImportUpdatedTally_One or _Other.
- Imported {0} appointments to Local Calendar and updated {1}. →   `CalendarVm_ImportedAndUpdated_Other`
  - Plural: used for any other count. The singular is `CalendarVm_ImportedAndUpdated_One`.
  - Placeholders stay as they are: {0} is how many were added; {1} is how many were updated, worded by CalendarVm_ImportUpdatedTally_One or _Other.
  - Context: Calendar pane: spoken after importing .ics files that added appointments and updated others. {0} is how many were added; {1} is how many were updated, worded by CalendarVm_ImportUpdatedTally_One or _Other.

#### Translate together: {0} / {0}

- {0} →   `CalendarVm_ImportUpdatedTally_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_ImportUpdatedTally_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Calendar pane: how many appointments were updated, as it goes into {1} of CalendarVm_ImportedAndUpdated_One and _Other (1). English needs only the number; add a word if your language needs one for one appointment.
- {0} →   `CalendarVm_ImportUpdatedTally_Other`
  - Plural: used for any other count. The singular is `CalendarVm_ImportUpdatedTally_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Calendar pane: how many appointments were updated, as it goes into {1} of CalendarVm_ImportedAndUpdated_One and _Other. English needs only the number; add a word if your language needs one for several.

#### Translate together: {1} {0} skipped. / {1} {0} skipped.

- {1} {0} skipped. →   `CalendarVm_ImportSkipped_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_ImportSkipped_Other`.
  - Placeholders stay as they are: {1} is the announcement before it (CalendarVm_Imported_One and the like); {0} is how many events were skipped (1).
  - Context: Calendar pane: the import announcement when some events in the files could not be used. {1} is the announcement before it (CalendarVm_Imported_One and the like); {0} is how many events were skipped (1).
- {1} {0} skipped. →   `CalendarVm_ImportSkipped_Other`
  - Plural: used for any other count. The singular is `CalendarVm_ImportSkipped_One`.
  - Placeholders stay as they are: {1} is the announcement before it; {0} is how many events were skipped.
  - Context: Calendar pane: the import announcement when some events in the files could not be used. {1} is the announcement before it; {0} is how many events were skipped.

- Delete the repeating appointment “{0}” and all its occurrences? →   `CalendarVm_DeleteRepeatingQuestion`
  - Placeholders stay as they are: {0} is its title.
  - Context: Calendar pane: the question asked before deleting a whole repeating series. {0} is its title. Use your language's quotation marks.

- Delete the appointment “{0}”? →   `CalendarVm_DeleteQuestion`
  - Placeholders stay as they are: {0} is its title.
  - Context: Calendar pane: the question asked before deleting an appointment. {0} is its title. Use your language's quotation marks.

#### Translate together: {1} will be sent a cancellation. / The {0} people invited will be s...

- {1} will be sent a cancellation. →   `CalendarVm_CancellationWillGo_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_CancellationWillGo_Other`.
  - Placeholders stay as they are: {1} is that person's name or address.
  - Context: Calendar pane: a second paragraph of the delete question, for a meeting with one person invited. {1} is that person's name or address. {0}, which English leaves out, is 1.
- The {0} people invited will be sent a cancellation. →   `CalendarVm_CancellationWillGo_Other`
  - Plural: used for any other count. The singular is `CalendarVm_CancellationWillGo_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Calendar pane: a second paragraph of the delete question, for a meeting with several people invited. {0} is how many; {1}, which English leaves out, is the first person's name.

- Appointment created. {0}, {1}. →   `CalendarVm_AppointmentCreated`
  - Placeholders stay as they are: {0} is its title; {1} is its date and time as the When column shows them.
  - Context: Calendar pane: spoken after saving a new appointment on this computer. {0} is its title; {1} is its date and time as the When column shows them.

- Appointment updated. {0}, {1}. →   `CalendarVm_AppointmentUpdated`
  - Placeholders stay as they are: {0} is its title; {1} is its date and time as the When column shows them.
  - Context: Calendar pane: spoken after saving a change to an appointment on this computer. {0} is its title; {1} is its date and time as the When column shows them.

#### Translate together: Calendar. {0} upcoming event. Use Up and Down arrows to browse. Pre...

- Calendar. {0} upcoming event. Use Up and Down arrows to browse. Press Enter to open. Press N for a new appointment, E to edit, Delete to remove. Press A for agenda, D for day, W for week; Control plus Left or Right to move between days or weeks. Press Escape to return to the folder list. →   `CalendarVm_OpenHint_One`
  - Singular: used when the count is 1. The plural is `CalendarVm_OpenHint_Other`.
  - Placeholders stay as they are: {0} is how many events the list shows (1).
  - Context: Calendar pane: the hint spoken on opening the calendar. {0} is how many events the list shows (1). The keys named (N, E, Delete, A, D, W, Control plus Left or Right, Escape) are the calendar's shortcuts, which are the same in every language: keep each key as it is.
- Calendar. {0} upcoming events. Use Up and Down arrows to browse. Press Enter to open. Press N for a new appointment, E to edit, Delete to remove. Press A for agenda, D for day, W for week; Control plus Left or Right to move between days or weeks. Press Escape to return to the folder list. →   `CalendarVm_OpenHint_Other`
  - Plural: used for any other count. The singular is `CalendarVm_OpenHint_One`.
  - Placeholders stay as they are: {0} is how many events the list shows.
  - Context: Calendar pane: the hint spoken on opening the calendar. {0} is how many events the list shows. The keys named (N, E, Delete, A, D, W, Control plus Left or Right, Escape) are the calendar's shortcuts, which are the same in every language: keep each key as it is.

- {0}, calendar {1} →   `CalendarVm_RowWithCalendarLabeled`
  - Placeholders stay as they are: {0} is the rest of the row (CalendarEvent_LabeledSubject and the rest); {1} is the calendar it is on.
  - Context: Calendar pane: a row of the appointment list, its screen reader name, when field labels are on (Settings). {0} is the rest of the row (CalendarEvent_LabeledSubject and the rest); {1} is the calendar it is on. "calendar" is a field label, lowercase in English because it follows a comma.

- ,  →   `CalendarEvent_FieldSeparator`
  - Context: Calendar pane: what goes between the parts of a row's screen reader name, between days in a repeat ("Weekly on Monday, Wednesday") and between the people in the details. In English a comma and a space.

#### Translate together: today / Today

- today →   `CalendarEvent_RowToday`
  - Context: Calendar pane: a row's screen reader name, the date of an appointment today. Use the same words as CalendarEvent_WhenToday, lowercase as it falls inside the row's name.
- Today →   `CalendarEvent_WhenToday`
  - Context: Calendar pane: the When column, the date of an appointment today.

#### Translate together: tomorrow / Tomorrow

- tomorrow →   `CalendarEvent_RowTomorrow`
  - Context: Calendar pane: a row's screen reader name, the date of an appointment tomorrow. Use the same words as CalendarEvent_WhenTomorrow, lowercase as it falls inside the row's name.
- Tomorrow →   `CalendarEvent_WhenTomorrow`
  - Context: Calendar pane: the When column, the date of an appointment tomorrow.

#### Translate together: yesterday / Yesterday

- yesterday →   `CalendarEvent_RowYesterday`
  - Context: Calendar pane: a row's screen reader name, the date of an appointment yesterday. Use the same words as CalendarEvent_WhenYesterday, lowercase as it falls inside the row's name.
- Yesterday →   `CalendarEvent_WhenYesterday`
  - Context: Calendar pane: the When column, the date of an appointment yesterday.

#### Translate together: {0} all day / {0} (all day)

- {0} all day →   `CalendarEvent_RowAllDay`
  - Placeholders stay as they are: {0} is the day: CalendarEvent_RowToday and the like, or a short weekday and date.
  - Context: Calendar pane: a row's screen reader name, when an all-day appointment is. {0} is the day: CalendarEvent_RowToday and the like, or a short weekday and date. The visible text is CalendarEvent_WhenAllDay.
- {0} (all day) →   `CalendarEvent_WhenAllDay`
  - Placeholders stay as they are: {0} is the day: CalendarEvent_WhenToday and the like, or a short weekday and date.
  - Context: Calendar pane: the When column for an all-day appointment. {0} is the day: CalendarEvent_WhenToday and the like, or a short weekday and date.

#### Translate together: {0} {1} / {0} {1}

- {0} {1} →   `CalendarEvent_RowTime`
  - Placeholders stay as they are: {0} is the day.
  - Context: Calendar pane: a row's screen reader name, when an appointment is. {0} is the day; {1} the time it starts. The visible text is CalendarEvent_WhenTime.
- {0} {1} →   `CalendarEvent_WhenTime`
  - Placeholders stay as they are: {0} is the day.
  - Context: Calendar pane: the When column. {0} is the day; {1} the time it starts.

#### Translate together: {0} {1} to {2} / {0} {1}–{2}

- {0} {1} to {2} →   `CalendarEvent_RowTimeRange`
  - Placeholders stay as they are: {0} is the day.
  - Context: Calendar pane: a row's screen reader name, when an appointment is. {0} is the day; {1} the time it starts; {2} the time it ends. The visible text is CalendarEvent_WhenTimeRange.
- {0} {1}–{2} →   `CalendarEvent_WhenTimeRange`
  - Placeholders stay as they are: {0} is the day.
  - Context: Calendar pane: the When column. {0} is the day; {1} the time it starts; {2} the time it ends. In English an en dash with no spaces.

- Subject {0} →   `CalendarEvent_LabeledSubject`
  - Placeholders stay as they are: {0} is the appointment's title or CalendarEvent_LabeledNoTitle.
  - Context: Calendar pane: a row's screen reader name when field labels are on (Settings), its first part. {0} is the appointment's title or CalendarEvent_LabeledNoTitle.

- no title →   `CalendarEvent_LabeledNoTitle`
  - Context: Calendar pane: takes the place of the title in CalendarEvent_LabeledSubject for an appointment with none.

- when {0} →   `CalendarEvent_LabeledWhen`
  - Placeholders stay as they are: {0} is its date and time as the When column shows them.
  - Context: Calendar pane: part of a row's screen reader name when field labels are on. {0} is its date and time as the When column shows them. Lowercase in English because it follows a comma.

- status {0} →   `CalendarEvent_LabeledStatus`
  - Placeholders stay as they are: {0} is the response (CalendarEvent_StatusAccepted and the like).
  - Context: Calendar pane: part of a row's screen reader name when field labels are on, for an invitation. {0} is the response (CalendarEvent_StatusAccepted and the like).

- location {0} →   `CalendarEvent_LabeledLocation`
  - Placeholders stay as they are: {0} is where the appointment is.
  - Context: Calendar pane: part of a row's screen reader name when field labels are on. {0} is where the appointment is.

- organizer {0} →   `CalendarEvent_LabeledOrganizer`
  - Placeholders stay as they are: {0} is who sent it.
  - Context: Calendar pane: part of a row's screen reader name when field labels are on, for an invitation. {0} is who sent it.

- Pending →   `CalendarEvent_StatusPending`
  - Context: Calendar pane: an invitation's response, in the Status column, a row's screen reader name and the details: not answered yet.

- Accepted →   `CalendarEvent_StatusAccepted`
  - Context: Calendar pane: an invitation's response, in the Status column, a row's screen reader name and the details.

- Tentative →   `CalendarEvent_StatusTentative`
  - Context: Calendar pane: an invitation's response, in the Status column, a row's screen reader name and the details: accepted tentatively.

- Declined →   `CalendarEvent_StatusDeclined`
  - Context: Calendar pane: an invitation's response, in the Status column, a row's screen reader name and the details.

- Cancelled →   `CalendarEvent_StatusCancelled`
  - Context: Calendar pane: an invitation's status in the Status column, a row's screen reader name and the details, when the organizer cancelled the meeting.

- Appointment →   `CalendarEvent_StatusAppointment`
  - Context: Calendar pane: the Status column for an appointment created on this computer, which has no response.

- (no title) →   `CalendarEvent_DetailNoTitle`
  - Context: Calendar pane: the first line of the Details box for an appointment with no title.

- When: {0} (all day) →   `CalendarEvent_DetailWhenAllDay`
  - Placeholders stay as they are: {0} is the long date.
  - Context: Calendar pane: a line of the Details box for an all-day appointment. {0} is the long date.

- When: {0} (all day) to {1} →   `CalendarEvent_DetailWhenAllDayRange`
  - Placeholders stay as they are: {0} is the first day.
  - Context: Calendar pane: a line of the Details box for an all-day appointment over several days. {0} is the first day; {1} the last, each as a long date.

- When: {0} →   `CalendarEvent_DetailWhen`
  - Placeholders stay as they are: {0} is the start date and time (RegionalDates_DateAtTime).
  - Context: Calendar pane: a line of the Details box. {0} is the start date and time (RegionalDates_DateAtTime).

- When: {0} to {1} →   `CalendarEvent_DetailWhenRange`
  - Placeholders stay as they are: {0} is the start date and time (RegionalDates_DateAtTime); {1} is the end time, with its date when it ends on another day.
  - Context: Calendar pane: a line of the Details box. {0} is the start date and time (RegionalDates_DateAtTime); {1} is the end time, with its date when it ends on another day.

- Repeats: {0} →   `CalendarEvent_DetailRepeats`
  - Placeholders stay as they are: {0} is how it repeats (RecurrenceRule_Weeks_One and the like).
  - Context: Calendar pane: a line of the Details box for a repeating appointment. {0} is how it repeats (RecurrenceRule_Weeks_One and the like).

- Status: {0} →   `CalendarEvent_DetailStatus`
  - Placeholders stay as they are: {0} is the response (CalendarEvent_StatusAccepted and the like).
  - Context: Calendar pane: a line of the Details box for an invitation. {0} is the response (CalendarEvent_StatusAccepted and the like).

- Invited: {0} →   `CalendarEvent_DetailInvited`
  - Placeholders stay as they are: {0} is the people invited, each as EventAttendee_Required, EventAttendee_Optional or EventAttendee_Room.
  - Context: Calendar pane: a line of the Details box for a meeting. {0} is the people invited, each as EventAttendee_Required, EventAttendee_Optional or EventAttendee_Room.

- accepted →   `EventAttendee_Accepted`
  - Context: Calendar pane, Details box: what a person invited answered. Lowercase in English because it falls inside the brackets of EventAttendee_Required.

- tentative →   `EventAttendee_Tentative`
  - Context: Calendar pane, Details box: what a person invited answered, accepted tentatively.

- declined →   `EventAttendee_Declined`
  - Context: Calendar pane, Details box: what a person invited answered.

- no reply →   `EventAttendee_NoReply`
  - Context: Calendar pane, Details box: a person invited who hasn't answered.

- {0} ({1}) →   `EventAttendee_Required`
  - Placeholders stay as they are: {0} is their name or address; {1} is their answer (EventAttendee_Accepted and the like).
  - Context: Calendar pane, Details box: one person in the Invited line. {0} is their name or address; {1} is their answer (EventAttendee_Accepted and the like).

- {0} (optional, {1}) →   `EventAttendee_Optional`
  - Placeholders stay as they are: {0} is their name or address; {1} is their answer.
  - Context: Calendar pane, Details box: one person in the Invited line whose attendance is optional. {0} is their name or address; {1} is their answer.

- {0} (room, {1}) →   `EventAttendee_Room`
  - Placeholders stay as they are: {0} is its name or address; {1} is its answer.
  - Context: Calendar pane, Details box: a room or equipment booked for the meeting, in the Invited line. {0} is its name or address; {1} is its answer.

- {0} {1} →   `MonthCell_Day`
  - Placeholders stay as they are: {0} is the weekday ("Tuesday").
  - Context: Calendar pane, Month view: a day's screen reader name, its first part. {0} is the weekday ("Tuesday"); {1} the month and day ("June 9"), both the Windows way.

- {0}, {1} →   `MonthCell_Name`
  - Placeholders stay as they are: {0} is the day (MonthCell_Day); {1} is how many events it has (MonthCell_Events_One and the like).
  - Context: Calendar pane, Month view: a day's screen reader name. {0} is the day (MonthCell_Day); {1} is how many events it has (MonthCell_Events_One and the like).

- {0}, today, {1} →   `MonthCell_NameToday`
  - Placeholders stay as they are: {0} is the day (MonthCell_Day); {1} is how many events it has.
  - Context: Calendar pane, Month view: today's screen reader name. {0} is the day (MonthCell_Day); {1} is how many events it has.

- no events →   `MonthCell_NoEvents`
  - Context: Calendar pane, Month view: in a day's screen reader name, a day with no events. Lowercase in English because it follows a comma.

#### Translate together: {0} event / {0} events

- {0} event →   `MonthCell_Events_One`
  - Singular: used when the count is 1. The plural is `MonthCell_Events_Other`.
  - Placeholders such as {0} stay as they are.
  - Context: Calendar pane, Month view: in a day's screen reader name, how many events the day has (1).
- {0} events →   `MonthCell_Events_Other`
  - Plural: used for any other count. The singular is `MonthCell_Events_One`.
  - Placeholders such as {0} stay as they are.
  - Context: Calendar pane, Month view: in a day's screen reader name, how many events the day has.

- No events. →   `MonthCell_DetailNoEvents`
  - Context: Calendar pane, Month view: the Details box for a day with no events, on the line below the date.

#### Translate together: Daily / Every {0} days

- Daily →   `RecurrenceRule_Days_One`
  - Singular: used when the count is 1. The plural is `RecurrenceRule_Days_Other`.
  - Context: Calendar pane, Details box: an appointment that repeats every day. The pair's other half covers every few days; {0}, which English leaves out here, is 1.
- Every {0} days →   `RecurrenceRule_Days_Other`
  - Plural: used for any other count. The singular is `RecurrenceRule_Days_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Calendar pane, Details box: an appointment that repeats every few days. {0} is how many.

#### Translate together: Weekly / Every {0} weeks

- Weekly →   `RecurrenceRule_Weeks_One`
  - Singular: used when the count is 1. The plural is `RecurrenceRule_Weeks_Other`.
  - Context: Calendar pane, Details box: an appointment that repeats every week. {0}, which English leaves out here, is 1.
- Every {0} weeks →   `RecurrenceRule_Weeks_Other`
  - Plural: used for any other count. The singular is `RecurrenceRule_Weeks_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Calendar pane, Details box: an appointment that repeats every few weeks. {0} is how many.

#### Translate together: Monthly / Every {0} months

- Monthly →   `RecurrenceRule_Months_One`
  - Singular: used when the count is 1. The plural is `RecurrenceRule_Months_Other`.
  - Context: Calendar pane, Details box: an appointment that repeats every month. {0}, which English leaves out here, is 1.
- Every {0} months →   `RecurrenceRule_Months_Other`
  - Plural: used for any other count. The singular is `RecurrenceRule_Months_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Calendar pane, Details box: an appointment that repeats every few months. {0} is how many.

#### Translate together: Yearly / Every {0} years

- Yearly →   `RecurrenceRule_Years_One`
  - Singular: used when the count is 1. The plural is `RecurrenceRule_Years_Other`.
  - Context: Calendar pane, Details box: an appointment that repeats every year. {0}, which English leaves out here, is 1.
- Every {0} years →   `RecurrenceRule_Years_Other`
  - Plural: used for any other count. The singular is `RecurrenceRule_Years_One`.
  - Placeholders stay as they are: {0} is how many.
  - Context: Calendar pane, Details box: an appointment that repeats every few years. {0} is how many.

- {0} on {1} →   `RecurrenceRule_OnDays`
  - Placeholders stay as they are: {0} is RecurrenceRule_Weeks_One or _Other; {1} is the days ("Monday, Wednesday").
  - Context: Calendar pane, Details box: a weekly repeat on chosen days. {0} is RecurrenceRule_Weeks_One or _Other; {1} is the days ("Monday, Wednesday").

#### Translate together: {1}, {0} times / {1}, {0} times

- {1}, {0} times →   `RecurrenceRule_Times_One`
  - Singular: used when the count is 1. The plural is `RecurrenceRule_Times_Other`.
  - Placeholders stay as they are: {1} is how it repeats (RecurrenceRule_OnDays and the like); {0} is the number (1).
  - Context: Calendar pane, Details box: a repeat that ends after a number of times. {1} is how it repeats (RecurrenceRule_OnDays and the like); {0} is the number (1). English has always said "times" here; translate it as the singular.
- {1}, {0} times →   `RecurrenceRule_Times_Other`
  - Plural: used for any other count. The singular is `RecurrenceRule_Times_One`.
  - Placeholders stay as they are: {1} is how it repeats; {0} is the number.
  - Context: Calendar pane, Details box: a repeat that ends after a number of times. {1} is how it repeats; {0} is the number.

- {0}, until {1} →   `RecurrenceRule_Until`
  - Placeholders stay as they are: {0} is how it repeats; {1} is the last date, as a long date.
  - Context: Calendar pane, Details box: a repeat that ends on a date. {0} is how it repeats; {1} is the last date, as a long date.

- {0} — {1} →   `Ics_BriefSummary`
  - Placeholders stay as they are: {0} is its title.
  - Context: An invitation's one-line summary. {0} is its title; {1} its start date and time.

- Your account can only read this calendar, so this event can't be edited here. →   `CalendarRefusal_ReadOnlyThisEdit`
  - Context: Calendar pane: spoken when E is used on an event in a calendar the account may only read, whose name isn't known.

- Your account can only read this calendar, so this event can't be deleted here. →   `CalendarRefusal_ReadOnlyThisDelete`
  - Context: Calendar pane: spoken when Delete is used on an event in a calendar the account may only read, whose name isn't known.

- Your account can only read the {0} calendar, so this event can't be edited here. →   `CalendarRefusal_ReadOnlyNamedEdit`
  - Placeholders stay as they are: {0} is the calendar's name, from the provider.
  - Context: Calendar pane: spoken when E is used on an event in a calendar the account may only read. {0} is the calendar's name, from the provider.

- Your account can only read the {0} calendar, so this event can't be deleted here. →   `CalendarRefusal_ReadOnlyNamedDelete`
  - Placeholders stay as they are: {0} is the calendar's name, from the provider.
  - Context: Calendar pane: spoken when Delete is used on an event in a calendar the account may only read. {0} is the calendar's name, from the provider.

- Your account can only read the {0}, so this event can't be edited here. →   `CalendarRefusal_ReadOnlyCalendarNameEdit`
  - Placeholders such as {0} stay as they are.
  - Context: Calendar pane: as CalendarRefusal_ReadOnlyNamedEdit, for a calendar whose name already ends with the word "calendar" ("Work Calendar"), so English doesn't say it twice. Use the same sentence as CalendarRefusal_ReadOnlyNamedEdit if your language has no such problem.

- Your account can only read the {0}, so this event can't be deleted here. →   `CalendarRefusal_ReadOnlyCalendarNameDelete`
  - Placeholders such as {0} stay as they are.
  - Context: Calendar pane: as CalendarRefusal_ReadOnlyNamedDelete, for a calendar whose name already ends with the word "calendar".

- {0} doesn't allow your account to change this event. →   `CalendarRefusal_ProviderForbids`
  - Placeholders stay as they are: {0} is the provider's name: Google, Microsoft or iCloud.
  - Context: Calendar pane: spoken when the online calendar refused a change. {0} is the provider's name: Google, Microsoft or iCloud.

- Google doesn't let other programs change focus time events. Change it in Google Calendar. →   `CalendarRefusal_GoogleFocusTime`
  - Context: Calendar pane: spoken when a change to a Google focus time event is refused.

- Google doesn't let other programs change working location events. Change it in Google Calendar. →   `CalendarRefusal_GoogleWorkingLocation`
  - Context: Calendar pane: spoken when a change to a Google working location event is refused.

- the mail server did not answer in time. →   `CalendarInvitations_TimedOut`
  - Context: Calendar pane: why a meeting's invitations, update or cancellation were not sent; it goes into {0} of CalendarVm_InvitationsNotSent and the like, so it starts in lowercase in English.

- The server did not report an account principal — check the server address. →   `CalDav_NoPrincipal`
  - Context: Calendar and contact sync (CalDAV and CardDAV): error when the server didn't say which account it is. Also used for contacts.

- The server did not report a calendar home for this account. →   `CalDav_NoCalendarHome`
  - Context: Calendar sync (CalDAV): error when the server didn't say where the account's calendars are.

- No event calendar was found for this account. →   `CalDav_NoEventCalendar`
  - Context: Calendar sync (CalDAV): error when the account has no calendar that holds events.

- CalDAV request failed: too many redirects. →   `CalDav_TooManyRedirects`
  - Context: Calendar sync: error when the server kept sending QuickMail elsewhere. CalDAV is the name of the protocol.

- No iCloud calendar was selected for the new appointment. →   `CalendarSync_NoICloudCalendarSelected`
  - Context: Calendar pane: why a new appointment could not be saved to an iCloud account.

- This iCloud appointment has no calendar to update. →   `CalendarSync_NoCalendarToUpdate`
  - Context: Calendar pane: why a change to an iCloud appointment could not be saved.

- This iCloud appointment has no calendar to delete from. →   `CalendarSync_NoCalendarToDeleteFrom`
  - Context: Calendar pane: why an iCloud appointment could not be deleted.
