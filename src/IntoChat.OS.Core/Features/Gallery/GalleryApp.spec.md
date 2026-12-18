# UI Kit
Role: Default
Shipped: true
Operations: open, append, showcaseCommand

The one showcase: working, clickable prototypes of every control.* control and every data node, one page per catalog kind and a page
per chat scenario. Control kinds are real children (child key = the kind); data node kinds are drawn inline from their [Showcase]
examples. The app follows every child's facts and keeps the last 50 in an event log shown on every page: the visible proof each control
signals. Controls are uncontrolled (they keep their own state) except the switch labelled as controlled, whose value the app owns, and
the kanban board, whose cards the app owns: a move the board signals lands in the app's state and the board is drawn again with the card
moved. The query table page shows a table read from a source and one with inline rows the person can select; the form page has a secret
field, which the client stores in the vault and submits only as a reference.
