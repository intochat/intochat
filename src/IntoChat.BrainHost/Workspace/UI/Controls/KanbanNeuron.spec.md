# Kanban

A control neuron: a board of columns holding cards. Its title, columns and cards are props its parent writes on the child node; the board never
stores a card. MoveCard only signals CardMoved, and the parent moves the card in the props it renders next, so the board shows a move
only once the parent took it. The parent refuses a move naming a card or a column its props do not hold (control.unknownCard,
control.unknownColumn), a position past the column's other cards (control.indexOutOfRange) and a move from another column into a full
column (control.columnFull); a refused move never reaches the board and the board stays drawn as it was.

The board owns the selected card: Select stores it and signals SelectionChanged, or, when the parent owns the selection (props
SelectedCardId), only signals it, every time. The parent refuses a Select naming no card of its props (control.unknownItem).
