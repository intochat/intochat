# Markdraw
Role: Default
Shipped: true
Operations: open, read-canvas, sync-scene, patch-elements, from-data, save, export

Excalidraw-inspired interactive diagram, architecture, and data-flow canvas studio powered by the control.canvas neuron.
Keeps the active .markdraw scene in its own state and saves and exports it as workspace files (/work/*, through
IWorkspaceFiles), and exposes co-drawing operations (read-canvas, patch-elements, from-data, sync-scene) so both the user and Ino can inspect
and mutate the exact same live canvas without overwriting hand-drawn strokes.
