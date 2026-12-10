---
paths:
  - "docs/planning/**"
---

## Spec Writing Requirements

When AI generates a spec from a conceptual directive, the spec is not ready for implementation until it includes all three of these sections.

### Keyboard walkthrough

A numbered step-by-step sequence showing exactly what the user does and what they hear or see, for each distinct mode or path. Example:

1. User presses Enter on a message. Screen reader announces: "Opening message."
2. A window appears with focus on the message body. Screen reader announces: "Message body. [Subject]."
3. User presses F6. Focus moves to the toolbar. Screen reader announces: "Toolbar."
4. User presses Escape. Window closes. Focus returns to the originating message in the list.

This forces every interaction to be explicitly designed before any code is written. A gap in the walkthrough means a missing design decision — not something to be resolved during coding.

### Infrastructure changes

Explicitly list every change to shared infrastructure:
- Which panes are added to or removed from the F6 ring
- Which commands are added to `CommandRegistry`, with category and whether a default key is assigned
- Which `AutomationProperties.Name` values are introduced or changed
- Which `AccessibilityHelper.Announce` calls are added, with category (Hint/Status/Result). **Reminder**: announcements in each category are gated by user configuration (`AnnounceHints`, `AnnounceStatus`, `AnnounceResults`) — specs must explicitly choose the category so implementation respects user preferences.
- Whether VM state properties (e.g. `IsMessageOpen`) need updating to reflect the new feature

### Out of scope

Explicitly state what the feature does not do. This surfaces assumptions that need a design decision and prevents scope creep. If something is deferred, say so — do not leave it implicit.
