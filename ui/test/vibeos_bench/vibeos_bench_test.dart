import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/command_palette.dart';
import 'package:intochat_os_flutter_shell/host/companion/host_tray_and_orb_controller.dart';
import 'package:intochat_os_flutter_shell/host/windowing/host_window_manager.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/workspace/known_apps.dart';

class _BenchWindowBackend implements HostWindowBackend {
  final List<({String appId, String title, String viewportUri})> opened = [];
  final List<String> focused = [];
  final List<String> closed = [];

  @override
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  }) async {
    opened.add((appId: appId, title: title, viewportUri: viewportUri));
    return true;
  }

  @override
  Future<bool> focusNativeWindow(String appId) async {
    focused.add(appId);
    return true;
  }

  @override
  Future<void> closeNativeWindow(String appId) async {
    closed.add(appId);
  }
}

void main() {
  group('VibeOS Bench — FigCraft Native Window & Forked Dynamic Screen', () {
    test(
      'requesting figcraft spawns a native OS window and focuses on repeat',
      () async {
        final backend = _BenchWindowBackend();
        final manager = HostWindowManager(backend: backend);

        final first = await manager.openOrFocusApp(appId: 'figcraft');
        expect(first.appId, 'figcraft');
        expect(first.title, 'FigCraft');
        expect(backend.opened, hasLength(1));
        expect(backend.opened.single.appId, 'figcraft');
        expect(manager.openNativeWindows.keys, contains('figcraft'));

        final second = await manager.openOrFocusApp(appId: 'figcraft');
        expect(second.appId, 'figcraft');
        expect(backend.opened, hasLength(1));
        expect(backend.focused, contains('figcraft'));
      },
    );

    test('1-prompt forked dynamic screen opens in split-pane and pops out to native window', () async {
      final backend = _BenchWindowBackend();
      final manager = HostWindowManager(backend: backend);

      final split = await manager.openOrFocusApp(
        appId: 'screen.dynamic/jeffs-notes',
        title: "Jeff's Notes",
        preferSplitPane: true,
      );
      expect(split.isSplitPane, isTrue);
      expect(manager.hasSplitPane, isTrue);
      expect(backend.opened, isEmpty);

      final nativeWin = await manager.openOrFocusApp(
        appId: 'screen.dynamic/jeffs-notes',
        title: "Jeff's Notes",
        forceNativeWindow: true,
      );
      expect(nativeWin.isSplitPane, isFalse);
      expect(backend.opened, hasLength(1));
      expect(backend.opened.single.appId, 'screen.dynamic/jeffs-notes');
      expect(backend.opened.single.title, "Jeff's Notes");
    });

    test(
      'figcraft is registered in compiledOsAppIds and craftStudioAppIds',
      () {
        expect(compiledOsAppIds, contains('figcraft'));
        expect(craftStudioAppIds, contains('figcraft'));
      },
    );
  });

  group('VibeOS Bench — Responsive Breakpoints (480 / 834 / 1440px)', () {
    for (final width in const [480.0, 834.0, 1440.0]) {
      testWidgets(
        'CommandPalette Console renders with 0 overflows and 0 neuron:// URIs at ${width.toInt()}px',
        (tester) async {
          tester.view.physicalSize = Size(width, 900);
          tester.view.devicePixelRatio = 1.0;
          addTearDown(tester.view.resetPhysicalSize);
          addTearDown(tester.view.resetDevicePixelRatio);

          await tester.pumpWidget(
            MaterialApp(
              home: UiSeedThemeScope(
                seeds: UiThemeSeeds.warmPaper,
                child: Scaffold(
                  body: CommandPalette(onClose: () {}, onLaunchApp: (_) {}),
                ),
              ),
            ),
          );
          await tester.pumpAndSettle();

          expect(tester.takeException(), isNull);
          expect(find.textContaining('neuron://'), findsNothing);
        },
      );
    }

    testWidgets(
      'InoCompanionOrbApp renders cleanly at 88x88 with reduced motion',
      (tester) async {
        tester.view.physicalSize = const Size(88, 88);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);

        await tester.pumpWidget(
          const MediaQuery(
            data: MediaQueryData(size: Size(88, 88), disableAnimations: true),
            child: InoCompanionOrbApp(),
          ),
        );
        await tester.pump();

        expect(tester.takeException(), isNull);
      },
    );
  });
}
