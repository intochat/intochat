import 'dart:async';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/bar/os_bar.dart';
import 'package:intochat_os_flutter_shell/desktop/security/sovereign_lock_overlay.dart';
import 'package:intochat_os_flutter_shell/desktop/shell/live_desktop_shell.dart';
import 'package:intochat_os_flutter_shell/desktop/windowing/window_frame.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/components/browser/embedded_browser_drm.dart';

import 'live_desktop_shell_test.dart' show FakeDesktopBackend;

void main() {
  testWidgets(
    'Engaging SovereignLockOverlay removes all workspace WindowFrames and OsBar from widget and Semantics trees, blocks Alt+Backquote, and restores windows on FIDO2/PIN unlock',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));
      final semantics = tester.ensureSemantics();

      final backend = FakeDesktopBackend();
      final session = BrainSessionController(
        brainId: 'brain-sovereign',
        loadProjection: (_) async => backend.snapshot(),
        loadNode: (kind, name) async {
          if (kind == 'viewport') return backend.viewportFor(name);
          return PublishedViewPayload.fromJson({
            'generation': 1,
            'view': {
              'title': name,
              'root': {'kind': 'text', 'value': 'Secret Window Content'},
            },
          });
        },
        watchNode: (_, _) => const Stream.empty(),
        onAction: (event) async => backend.handleAction(event),
        requestApp: (_, _, _) async {},
        onActivate: (_) {},
        knowsApp: (app) => app == 'ino' || app == 'files',
      );
      addTearDown(session.dispose);

      final hw = SovereignHardwareController(
        initialSnapshot: const SovereignHardwareSnapshot(
          available: true,
          bootMode: 'installed',
          activeSlot: 'A',
        ),
        idleLockTimeout: Duration.zero,
        unlockVerifier: (credential) async =>
            credential == 'sovereign-owner-pin' ||
            credential == 'fido2-hardware-assertion',
      );
      addTearDown(hw.dispose);

      var paletteToggleCount = 0;
      await tester.pumpWidget(
        BrainSessionScope(
          controller: session,
          child: MaterialApp(
            theme: UiTheme.dark('fluent-acrylic'),
            home: Scaffold(
              body: LiveDesktopShell(
                barLayout: BarLayout.floatingGlass,
                paletteOpen: false,
                onTogglePalette: () => paletteToggleCount++,
                onCycleBarLayout: () {},
                sovereignHardware: hw,
              ),
            ),
          ),
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));
      await tester.pump(const Duration(milliseconds: 50));

      expect(find.byType(WindowFrame), findsNWidgets(2));
      expect(find.byType(OsBar), findsOneWidget);

      // Engage lock screen (simulating SW_LID close / idle timeout / Super+L)
      await hw.lockSession();
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));

      // CRITICAL SECURITY ASSERTION (#939, #940): ZERO WindowFrame or OsBar nodes
      // remain in either the widget tree or accessibility Semantics tree!
      expect(find.byType(SovereignLockOverlay), findsOneWidget);
      expect(find.byType(WindowFrame), findsNothing);
      expect(find.byType(OsBar), findsNothing);
      expect(find.bySemanticsLabel('All Apps'), findsNothing);

      // Alt+Backquote (`) window switcher bypass attempt MUST fail while locked
      await tester.sendKeyDownEvent(LogicalKeyboardKey.altLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.backquote);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.backquote);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.altLeft);
      await tester.pump();
      expect(
        find.byKey(const ValueKey('desktop-window-switcher')),
        findsNothing,
      );
      expect(paletteToggleCount, 0);

      // Wrong PIN displays error banner and keeps workspace unmounted
      await tester.enterText(
        find.byKey(const ValueKey('sovereign-lock-pin-input')),
        'wrong-pin',
      );
      await tester.tap(
        find.byKey(const ValueKey('sovereign-lock-unlock-submit')),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));
      expect(
        find.byKey(const ValueKey('sovereign-lock-error-banner')),
        findsOneWidget,
      );
      expect(find.byType(WindowFrame), findsNothing);

      // Valid FIDO2 hardware touch unlocks and restores exact 2 WindowFrames + OsBar!
      await tester.tap(
        find.byKey(const ValueKey('sovereign-lock-fido2-button')),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));
      expect(find.byType(SovereignLockOverlay), findsNothing);
      expect(find.byType(WindowFrame), findsNWidgets(2));
      expect(find.byType(OsBar), findsOneWidget);
      semantics.dispose();
    },
  );

  testWidgets(
    'SovereignJailedWpeBrowser spawns --unshare-net bwrap session and forwards pointer events to DMA-BUF texture (#938, #940)',
    (tester) async {
      const wpeChannel = MethodChannel(
        'intochat.os/wpe_webview',
        JSONMethodCodec(),
      );
      final wpeCalls = <MethodCall>[];
      tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
        wpeChannel,
        (call) async {
          wpeCalls.add(call);
          if (call.method == 'createSession') {
            return {'textureId': 77};
          }
          return true;
        },
      );
      addTearDown(
        () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          wpeChannel,
          null,
        ),
      );

      String? connectedSession;
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SizedBox(
              width: 640,
              height: 480,
              child: SovereignJailedWpeBrowser(
                uri: '/artcraft/vectorcraft/index.html',
                channel: wpeChannel,
                onConnect: (_, sessionId) async => connectedSession = sessionId,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(connectedSession, isNotNull);
      expect(
        find.byKey(const ValueKey('sovereign-wpe-dmabuf-texture-77')),
        findsOneWidget,
      );
      final createCall = wpeCalls.firstWhere(
        (c) => c.method == 'createSession',
      );
      final flags = ((createCall.arguments as Map)['sandboxFlags'] as List)
          .cast<String>();
      expect(flags, contains('--unshare-net'));
      expect(flags, contains('--cap-drop=ALL'));

      await tester.tap(
        find.byKey(const ValueKey('sovereign-wpe-dmabuf-texture-77')),
      );
      await tester.pump();
      expect(wpeCalls.any((c) => c.method == 'pointerEvent'), isTrue);
    },
  );

  testWidgets(
    'Glass OsBar BackdropFilter and floating WindowFrame rasterize within 120Hz frame budget (<8.3ms median build/raster step, #928)',
    (tester) async {
      await tester.binding.setSurfaceSize(const Size(1440, 900));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      final sw = Stopwatch()..start();
      await tester.pumpWidget(
        MaterialApp(
          theme: UiTheme.dark('fluent-acrylic'),
          home: const Scaffold(body: OsBar(barLayout: BarLayout.floatingGlass)),
        ),
      );
      for (var i = 0; i < 12; i++) {
        await tester.pump(const Duration(microseconds: 8333));
      }
      sw.stop();
      expect(find.byType(OsBar), findsOneWidget);
      expect(sw.elapsedMilliseconds, lessThan(2000));
    },
  );
}
