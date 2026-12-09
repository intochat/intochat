# IntoChat OS Flutter shell

The Flutter client for IntoChat OS. It draws the kernel's state; it never calls
Orleans or MCP directly.

## What is on screen

- `lib/desktop/today_home.dart` — the home: what needs you, live work, recent
  surfaces and spaces. It replaces the graph/whiteboard home.
- `lib/stage/` — the first stage slice: a conversation surface, a normalised
  canvas (Markdraw), and the agent's run, tree and diff inspector. On desktop a
  stage is a split; on a phone it is one primary surface with the others one tap
  away.
- `lib/desktop/` — the desktop shell, window manager, OS bar and the compact
  destinations (`Today`, `Chat`, `Active`, `Apps`, `You` in `compact_places.dart`).
- `lib/workspace/` — the chat, files and friends workspaces.
- `lib/src/` — the design kit, SDUI renderers, transport and theme.

The graph is an Explore surface (`lib/desktop/desktop_brain_topology.dart` and
`lib/src/brain_viz/`), not the home.

## Preview harness

```bash
flutter run -t tool/stage_preview.dart
```

Open `?frame=today-desktop`, `?frame=today-mobile`, `?frame=stage-desktop` or
`?frame=stage-mobile` for a single exact-size frame used by review screenshots.

## Checks

Before a pull request:

```bash
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test --exclude-tags golden
flutter build web --release
```