# Codebase
Role: Engineering
Shipped: true
Operations: open, select, expand, search, refresh, trash, cancel-task, complete-task, select-task

Self-hosting codebase workbench (`app.codebase`): a repository tree, the selected file/diff view, a search box and the read-only
task panel projected from `IOrchestrator`. The screen is a thin view over the one `CodebaseSession` aggregate: every handler calls the
session (`ICodebaseSession`), reads back its state and stores a snapshot in `CodebaseScreenState`; Render is pure over that snapshot.
