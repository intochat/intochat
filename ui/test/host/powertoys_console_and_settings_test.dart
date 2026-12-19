import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/command_palette.dart';
import 'package:intochat_os_flutter_shell/host/companion/companion_settings_panel.dart';
import 'package:intochat_os_flutter_shell/host/companion/host_tray_and_orb_controller.dart';
import 'package:intochat_os_flutter_shell/host/console/standalone_console_app.dart';
import 'package:intochat_os_flutter_shell/host/windowing/host_window_manager.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/core/host_environment.dart';

void main() {
  const sampleApps = [
    SmartAppTileSpec(
      id: 'codebase',
      name: 'Codebase',
      category: 'Pinned',
      icon: LucideIcons.code2,
      color: Color(0xFF2563EB),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'files',
      name: 'Files',
      category: 'Pinned',
      icon: LucideIcons.folder,
      color: Color(0xFF0EA5E9),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'figcraft',
      name: 'FigCraft',
      category: 'Studios',
      icon: LucideIcons.palette,
      color: Color(0xFFEC4899),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'marketplace',
      name: 'Marketplace',
      category: 'Pinned',
      icon: LucideIcons.package,
      color: Color(0xFF8B5CF6),
      neuronUri: '',
    ),
    SmartAppTileSpec(
      id: 'settings',
      name: 'Settings',
      category: 'System',
      icon: LucideIcons.settings,
      color: Color(0xFF64748B),
      neuronUri: '',
    ),
  ];

  Widget wrapThemed(Widget child) => MaterialApp(
    theme: UiTheme.light('warm-paper'),
    home: Scaffold(body: child),
  );

  group('PowerToys Console (CommandPalette)', () {
    testWidgets(
      'strips noisy Open prefix and groups rows under section headers',
      (tester) async {
        await tester.pumpWidget(
          wrapThemed(CommandPalette(apps: sampleApps, onClose: () {})),
        );
        await tester.pump();

        expect(find.text('Codebase'), findsOneWidget);
        expect(find.text('Files'), findsOneWidget);
        expect(find.text('FigCraft & Creative Studios'), findsOneWidget);
        expect(find.text('Knowledge Packs'), findsOneWidget);
        expect(find.text('Open Codebase'), findsNothing);
        expect(find.text('Open Files'), findsNothing);
        expect(find.text('PINNED'), findsOneWidget);
        expect(find.text('STUDIOS'), findsOneWidget);
        expect(find.text('SYSTEM'), findsOneWidget);
      },
    );

    testWidgets('= inline calculator evaluates deterministically in 0ms', (
      tester,
    ) async {
      var closed = false;
      await tester.pumpWidget(
        wrapThemed(
          CommandPalette(apps: sampleApps, onClose: () => closed = true),
        ),
      );
      await tester.pump();

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        '= 125 * 4.5',
      );
      await tester.pump();
      expect(find.text('= 562.5'), findsOneWidget);

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        '= (100 + 25) / 5',
      );
      await tester.pump();
      expect(find.text('= 25'), findsOneWidget);

      await tester.testTextInput.receiveAction(TextInputAction.done);
      await tester.pump();
      expect(closed, isTrue);
    });

    testWidgets('> quick commands mode filters and invokes callbacks', (
      tester,
    ) async {
      String? switchedMascot;
      var recorded = false;
      await tester.pumpWidget(
        wrapThemed(
          CommandPalette(
            apps: sampleApps,
            onClose: () {},
            onStartVoiceRecord: () => recorded = true,
            onSwitchMascot: (m) => switchedMascot = m,
          ),
        ),
      );
      await tester.pump();

      await tester.enterText(
        find.byKey(const ValueKey('command-palette-input')),
        '>',
      );
      await tester.pump();
      expect(find.text('Record Meeting'), findsOneWidget);
      expect(find.text('Switch Mascot: Sizzy'), findsOneWidget);
      expect(find.text('Switch Mascot: Yasya'), findsOneWidget);
      expect(find.text('Toggle Floating Companion'), findsOneWidget);
      expect(find.text('Check for Updates'), findsOneWidget);

      await tester.tap(find.text('Switch Mascot: Sizzy'));
      await tester.pump();
      expect(switchedMascot, 'sizzy');
      expect(recorded, isFalse);
    });
  });

  group('StandaloneConsoleApp', () {
    testWidgets('hides console window on Esc and forwards app launch', (
      tester,
    ) async {
      final calls = <MethodCall>[];
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(kHostShellChannel, (call) async {
            calls.add(call);
            return null;
          });
      addTearDown(() {
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(kHostShellChannel, null);
      });

      IntoChatOSHostEnv.setCliArguments(['--into-window-kind=console']);
      expect(IntoChatOSHostEnv.isStandaloneConsoleWindow, isTrue);

      await tester.pumpWidget(const StandaloneConsoleApp());
      await tester.pump();

      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(calls.any((c) => c.method == 'hideConsoleWindow'), isTrue);

      await tester.tap(find.text('Codebase'));
      await tester.pump();
      expect(
        calls.any(
          (c) =>
              c.method == 'openNativeWindow' &&
              (c.arguments as Map)['appId'] == 'codebase',
        ),
        isTrue,
      );
    });
  });

  group('CompanionSettingsPanel', () {
    testWidgets('renders 3 mascot cards, toggles, and hotkey recorder', (
      tester,
    ) async {
      final calls = <MethodCall>[];
      TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
          .setMockMethodCallHandler(kHostShellChannel, (call) async {
            calls.add(call);
            return null;
          });
      addTearDown(() {
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(kHostShellChannel, null);
      });

      final controller = HostTrayAndOrbController();
      addTearDown(controller.dispose);

      await tester.pumpWidget(
        wrapThemed(
          SingleChildScrollView(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: CompanionSettingsPanel(controller: controller),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.byKey(const ValueKey('mascot-card-ino')), findsOneWidget);
      expect(find.byKey(const ValueKey('mascot-card-sizzy')), findsOneWidget);
      expect(find.byKey(const ValueKey('mascot-card-yasya')), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('mascot-card-yasya')));
      await tester.pump();
      expect(controller.mascotId, 'yasya');

      await tester.tap(find.byKey(const ValueKey('companion-toggle-floating')));
      await tester.pump();
      expect(controller.companionOrbEnabled, isTrue);

      await tester.tap(find.byKey(const ValueKey('companion-toggle-login')));
      await tester.pump();
      expect(
        calls.any(
          (c) =>
              c.method == 'setStartAtLogin' &&
              (c.arguments as Map)['enabled'] == true,
        ),
        isTrue,
      );

      await tester.ensureVisible(
        find.byKey(const ValueKey('companion-hotkey-recorder')),
      );
      await tester.pumpAndSettle();
      await tester.tap(find.byKey(const ValueKey('companion-hotkey-recorder')));
      await tester.pump();
      expect(find.text('Listening…'), findsOneWidget);

      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.space);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.space);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(controller.globalHotkey, 'Ctrl+Space');
    });
  });
}
