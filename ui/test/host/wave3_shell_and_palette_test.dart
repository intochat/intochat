import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/host/console/command_palette.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: UiThemeSeeds.warmPaper.toThemeData(),
  home: UiSeedThemeScope(
    seeds: UiThemeSeeds.warmPaper,
    wrapTheme: false,
    child: Scaffold(body: child),
  ),
);

const _sampleApps = [
  SmartAppTileSpec(
    id: 'codebase',
    name: 'Codebase',
    category: 'Workspace',
    icon: LucideIcons.code,
    color: Colors.indigo,
    neuronUri: 'os://window/open?app=codebase',
  ),
  SmartAppTileSpec(
    id: 'photocraft',
    name: 'PhotoCraft',
    category: 'Studio',
    icon: LucideIcons.image,
    color: Colors.teal,
    neuronUri: 'os://window/open?app=photocraft',
  ),
];

void main() {
  group('IntoChatOSHostEnv.cliWindowUri', () {
    tearDown(() => IntoChatOSHostEnv.setCliArguments(const []));

    test('parses --into-window-uri=value and --into-window-uri value', () {
      IntoChatOSHostEnv.setCliArguments([
        '--into-window-app=codebase',
        '--into-window-uri=os://window/open?app=codebase',
      ]);
      expect(IntoChatOSHostEnv.cliWindowApp, 'codebase');
      expect(IntoChatOSHostEnv.cliWindowUri, 'os://window/open?app=codebase');

      IntoChatOSHostEnv.setCliArguments([
        '--into-window-uri',
        'https://intochat.io/a/intochat/files',
      ]);
      expect(
        IntoChatOSHostEnv.cliWindowUri,
        'https://intochat.io/a/intochat/files',
      );
    });
  });

  group('parsePaletteInstallTarget', () {
    test('recognizes owner/app slugs and intochat.io share URLs', () {
      final slug = parsePaletteInstallTarget('acme/widgets');
      expect(slug, isNotNull);
      expect(slug!.owner, 'acme');
      expect(slug.app, 'widgets');

      final url = parsePaletteInstallTarget(
        'https://intochat.io/a/intochat/photocraft',
      );
      expect(url, isNotNull);
      expect(url!.slug, 'intochat/photocraft');

      expect(parsePaletteInstallTarget('just a sentence'), isNull);
      expect(parsePaletteInstallTarget('https://example.com/a/b/c'), isNull);
    });
  });

  group('CommandPalette Wave 3 features', () {
    testWidgets('renders live apps, sessions, files, and Shift+Enter attach', (
      tester,
    ) async {
      String? attachedPath;
      String? openedSession;
      await tester.pumpWidget(
        _wrap(
          CommandPalette(
            standalone: true,
            apps: _sampleApps,
            sessions: const [
              CommandPaletteSessionRef(
                id: 'sess-1',
                title: 'Architecture Review',
                preview: 'Orleans grain notes',
              ),
            ],
            files: const [
              CommandPaletteFileRef(
                path: '/docs/spec.md',
                name: 'spec.md',
                sizeLabel: '12 KB',
              ),
            ],
            onClose: () {},
            onOpenSession: (id) => openedSession = id,
            onAttachFileToChat: (path) => attachedPath = path,
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Codebase'), findsOneWidget);
      expect(find.text('Architecture Review'), findsOneWidget);
      expect(find.text('spec.md'), findsOneWidget);

      await tester.tap(find.text('Architecture Review'));
      await tester.pump();
      expect(openedSession, 'sess-1');

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        'spec.md',
      );
      await tester.pump();
      // Index 0 is "Ask Ino", index 1 is spec.md.
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
      await tester.pump();
      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.enter);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.pump();
      expect(attachedPath, '/docs/spec.md');
    });

    testWidgets('opens inline Cmd+. actions menu on app entries', (
      tester,
    ) async {
      String? newWindowApp;
      String? pinnedApp;
      await tester.pumpWidget(
        _wrap(
          CommandPalette(
            standalone: true,
            apps: _sampleApps,
            onClose: () {},
            onOpenInNewWindow: (id) => newWindowApp = id,
            onTogglePinApp: (id) => pinnedApp = id,
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.period);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.period);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();

      expect(
        find.byKey(const ValueKey('command-palette-actions-menu')),
        findsOneWidget,
      );
      expect(find.text('Open in New Native Window'), findsOneWidget);
      expect(find.text('Copy Share Link'), findsOneWidget);

      await tester.tap(
        find.byKey(const ValueKey('command-palette-action:new-window')),
      );
      await tester.pump();
      expect(newWindowApp, 'codebase');
      expect(pinnedApp, isNull);
    });

    testWidgets('supports in-place dark/motion toggles and paste-to-install', (
      tester,
    ) async {
      var darkToggled = false;
      var motionToggled = false;
      CommandPaletteInstallTarget? installed;
      await tester.pumpWidget(
        _wrap(
          CommandPalette(
            standalone: true,
            apps: _sampleApps,
            onClose: () {},
            onToggleDarkMode: () => darkToggled = true,
            onToggleReducedMotion: () => motionToggled = true,
            onInstallPackage: (target) => installed = target,
          ),
        ),
      );
      await tester.pumpAndSettle();

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        'dark',
      );
      await tester.pump();
      await tester.tap(find.text('Switch to Dark Mode'));
      await tester.pump();
      expect(darkToggled, isTrue);

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        'motion',
      );
      await tester.pump();
      await tester.tap(find.text('Enable Reduced Motion'));
      await tester.pump();
      expect(motionToggled, isTrue);

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        'https://intochat.io/a/intochat/filmcraft',
      );
      await tester.pump();
      expect(find.text('Install intochat/filmcraft'), findsOneWidget);
      await tester.tap(find.text('Install intochat/filmcraft'));
      await tester.pump();
      expect(installed?.slug, 'intochat/filmcraft');
    });
  });
}
