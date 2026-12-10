# IntoChat OS Flutter shell

The Flutter client for IntoChat OS. It draws the kernel's state; it never calls
Orleans or MCP directly.

## What is on screen

- `lib/desktop/empty_home.dart` — the home: wallpaper, dock and open windows,
  with one line to Ino. It is empty on purpose; the desktop is the surface.
- `lib/desktop/` — the desktop shell, window manager, OS bar and the compact
  destinations (`Today`, `Chat`, `Active`, `Apps`, `You` in `compact_places.dart`).
- `lib/workspace/` — the chat, files and friends workspaces.
- `lib/src/` — the design kit, SDUI renderers, transport and theme.

The graph is an Explore surface (`lib/desktop/desktop_brain_topology.dart` and
`lib/src/brain_viz/`), not the home.

## Preview harness

```bash
flutter run -t tool/home_preview.dart
```

Open `?frame=home-desktop` or `?frame=home-mobile` for a single exact-size frame
used by review screenshots.

## Checks

Before a pull request:

```bash
dart format --output=none --set-exit-if-changed lib test
dart analyze --fatal-infos
flutter test --exclude-tags golden
flutter build web --release
```