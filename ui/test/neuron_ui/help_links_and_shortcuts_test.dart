import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls/overlays/ic_shortcuts_overlay.dart';
import 'package:intochat_os_flutter_shell/controls/overlays/ic_system_tray_flyout.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/runtime/host/screen_view_model.dart';
import 'package:intochat_os_flutter_shell/runtime/window/desktop_window_service.dart';
import 'package:intochat_os_flutter_shell/runtime/window/external_url_launcher.dart';
import 'package:intochat_os_flutter_shell/shell/neuron_window_screen.dart';
import 'package:intochat_os_flutter_shell/shell/shortcuts_hotkey_scope.dart';
import 'package:intochat_os_flutter_shell/shell/surface_host.dart';
import 'package:intochat_os_flutter_shell/theme/ic_palette.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  group('External URL validation & fallback', () {
    test('isSafeHttpsUrl accepts https:// and rejects unsafe schemes', () {
      expect(isSafeHttpsUrl('https://intochat.ai/docs'), isTrue);
      expect(
        isSafeHttpsUrl('https://github.com/intochat/intochat/issues'),
        isTrue,
      );
      expect(isSafeHttpsUrl('http://intochat.ai/docs'), isFalse);
      expect(isSafeHttpsUrl('file:///etc/passwd'), isFalse);
      expect(isSafeHttpsUrl('javascript:alert(1)'), isFalse);
      expect(isSafeHttpsUrl('https://'), isFalse);
      expect(isSafeHttpsUrl('   '), isFalse);
    });

    test(
      'openExternalUrlWithFallback invokes window service for https://',
      () async {
        TestWidgetsFlutterBinding.ensureInitialized();
        final openedUrls = <String>[];
        const channel = MethodChannel('intochat.os/host_shell');
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(channel, (call) async {
              if (call.method == 'openExternalUrl') {
                final args = Map<String, dynamic>.from(call.arguments as Map);
                openedUrls.add(args['url'] as String);
                return true;
              }
              return null;
            });
        addTearDown(
          () => TestDefaultBinaryMessengerBinding
              .instance
              .defaultBinaryMessenger
              .setMockMethodCallHandler(channel, null),
        );

        String? copied;
        final ok = await openExternalUrlWithFallback(
          kIntoChatDocsUrl,
          DesktopWindowService(),
          copyFallback: (text) async => copied = text,
        );
        expect(ok, isTrue);
        expect(openedUrls, [kIntoChatDocsUrl]);
        expect(copied, isNull);
      },
    );

    test(
      'openExternalUrlWithFallback copies valid https URL on launch failure',
      () async {
        TestWidgetsFlutterBinding.ensureInitialized();
        final openedUrls = <String>[];
        const channel = MethodChannel('intochat.os/host_shell');
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(channel, (call) async {
              if (call.method == 'openExternalUrl') {
                final args = Map<String, dynamic>.from(call.arguments as Map);
                openedUrls.add(args['url'] as String);
                return false;
              }
              return null;
            });
        addTearDown(
          () => TestDefaultBinaryMessengerBinding
              .instance
              .defaultBinaryMessenger
              .setMockMethodCallHandler(channel, null),
        );

        String? copied;
        final ok = await openExternalUrlWithFallback(
          kIntoChatIssuesUrl,
          DesktopWindowService(),
          copyFallback: (text) async => copied = text,
        );
        expect(ok, isFalse);
        expect(openedUrls, [kIntoChatIssuesUrl]);
        expect(copied, kIntoChatIssuesUrl);
      },
    );

    test(
      'openExternalUrlWithFallback rejects non-https without copying',
      () async {
        TestWidgetsFlutterBinding.ensureInitialized();
        final openedUrls = <String>[];
        const channel = MethodChannel('intochat.os/host_shell');
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger
            .setMockMethodCallHandler(channel, (call) async {
              if (call.method == 'openExternalUrl') {
                final args = Map<String, dynamic>.from(call.arguments as Map);
                openedUrls.add(args['url'] as String);
                return true;
              }
              return null;
            });
        addTearDown(
          () => TestDefaultBinaryMessengerBinding
              .instance
              .defaultBinaryMessenger
              .setMockMethodCallHandler(channel, null),
        );

        String? copied;
        final ok = await openExternalUrlWithFallback(
          'file:///etc/passwd',
          DesktopWindowService(),
          copyFallback: (text) async => copied = text,
        );
        expect(ok, isFalse);
        expect(openedUrls, isEmpty);
        expect(copied, isNull);
      },
    );
  });

  group('SDUI OpenUrl intent & error banner rendering', () {
    testWidgets('IcViewHost dispatches OpenUrl intent from Banner actions', (
      tester,
    ) async {
      UiIntent? receivedIntent;
      UiCommand? receivedCommand;
      final banner = UiNode.parse({
        'kind': 'banner',
        'key': 'banner:chat-error',
        'title': 'Message not sent',
        'message': 'Upstream timeout',
        'tone': 'error',
        'action': {
          'kind': 'button',
          'key': 'btn:banner-retry',
          'label': 'Retry',
          'command': {'target': '.', 'signal': 'chat.screen.retry-message'},
        },
        'secondaryAction': {
          'kind': 'button',
          'key': 'btn:banner-report-issue',
          'label': 'Report Issue',
          'intent': {'intentKind': 'OpenUrl', 'arg': kIntoChatIssuesUrl},
        },
      });

      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.warmPaper(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: IcViewHost(
              node: banner,
              onDispatch: (c) => receivedCommand = c,
              onIntent: (i) => receivedIntent = i,
            ),
          ),
        ),
      );

      expect(find.text('Retry'), findsOneWidget);
      expect(find.text('Report Issue'), findsOneWidget);

      await tester.tap(find.text('Report Issue'));
      await tester.pump();

      expect(receivedCommand, isNull);
      expect(receivedIntent?.kind, 'OpenUrl');
      expect(receivedIntent?.arg, kIntoChatIssuesUrl);
    });

    testWidgets(
      'NeuronWindowScreen renders Docs and Report Issue on load error',
      (tester) async {
        final intents = <UiIntent>[];
        await tester.pumpWidget(
          IcTheme(
            data: IcThemeData.warmPaper(),
            child: Directionality(
              textDirection: TextDirection.ltr,
              child: NeuronWindowScreen(
                appId: 'ino',
                repository: _FailingLoadRepo(),
                onIntent: intents.add,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('Try again'), findsOneWidget);
        expect(find.text('Docs'), findsOneWidget);
        expect(find.text('Report Issue'), findsOneWidget);

        await tester.tap(find.text('Docs'));
        await tester.pump();
        await tester.tap(find.text('Report Issue'));
        await tester.pump();

        expect(intents.map((i) => '${i.kind}:${i.arg}').toList(), [
          'openUrl:$kIntoChatDocsUrl',
          'openUrl:$kIntoChatIssuesUrl',
        ]);
      },
    );

    testWidgets(
      'NeuronWindowScreen renders Docs and Report Issue on action error',
      (tester) async {
        final intents = <UiIntent>[];
        await tester.pumpWidget(
          IcTheme(
            data: IcThemeData.warmPaper(),
            child: Directionality(
              textDirection: TextDirection.ltr,
              child: NeuronWindowScreen(
                appId: 'ino',
                repository: _FailingActionRepo(),
                onIntent: intents.add,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.tap(find.text('Trigger Action'));
        await tester.pumpAndSettle();

        expect(find.text('Action failed'), findsOneWidget);
        expect(find.text('Docs'), findsOneWidget);
        expect(find.text('Report Issue'), findsOneWidget);

        await tester.tap(find.text('Report Issue'));
        await tester.pump();
        expect(intents.single.kind, 'openUrl');
        expect(intents.single.arg, kIntoChatIssuesUrl);
      },
    );
  });

  group('Shortcuts hotkey scope & system tray flyout', () {
    testWidgets('Ctrl+Shift+/ opens shortcuts modal and Escape closes it', (
      tester,
    ) async {
      await tester.binding.setSurfaceSize(const Size(1280, 800));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      var shortcutsOpen = false;
      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.warmPaper(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: StatefulBuilder(
              builder: (ctx, setState) => ShortcutsHotkeyScope(
                onToggleShortcuts: () =>
                    setState(() => shortcutsOpen = !shortcutsOpen),
                child: Focus(
                  autofocus: true,
                  child: SurfaceHost(
                    primary: const Center(child: Text('Primary Chat')),
                    shortcutsOpen: shortcutsOpen,
                    buildSurface: (s, {onClose}) => const SizedBox.shrink(),
                    shortcutsBuilder: (_) => IcShortcutsOverlay(
                      onClose: () => setState(() => shortcutsOpen = false),
                    ),
                    onCloseShortcuts: () =>
                        setState(() => shortcutsOpen = false),
                  ),
                ),
              ),
            ),
          ),
        ),
      );

      // Plain Ctrl+/ must NOT open the shortcuts modal (reserved for Command Center).
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(shortcutsOpen, isFalse);

      // Ctrl+Shift+/ opens the shortcuts modal.
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.slash);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(shortcutsOpen, isTrue);
      expect(find.text('Command Center'), findsOneWidget);

      // Escape dismisses the shortcuts modal.
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(shortcutsOpen, isFalse);
      expect(find.text('Command Center'), findsNothing);
    });

    testWidgets('IcSystemTrayFlyout renders Help link and triggers callback', (
      tester,
    ) async {
      var helpTapped = false;
      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.obsidianInk(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: Center(
              child: IcSystemTrayFlyout(
                tiles: const [
                  IcQuickLaunchTile(id: '/open ino', label: 'Chat'),
                ],
                onOpenHelp: () => helpTapped = true,
                onOpenSettings: () {},
                onQuit: () {},
              ),
            ),
          ),
        ),
      );

      expect(find.text('Help'), findsOneWidget);
      await tester.tap(find.text('Help'));
      await tester.pump();
      expect(helpTapped, isTrue);
    });
  });
}

final class _FailingLoadRepo implements ScreenRepository {
  @override
  Future<PublishedScreenView> readScreen(String appId) async =>
      throw StateError('Kernel unreachable');

  @override
  Future<PublishedScreenView> readChildScreen(String appId, String childPath) =>
      readScreen(appId);

  @override
  Future<void> dispatch(String appId, UiCommand command) async {}
}

final class _FailingActionRepo implements ScreenRepository {
  @override
  Future<PublishedScreenView> readScreen(String appId) async =>
      const PublishedScreenView(
        title: 'Chat',
        generation: 1,
        root: ButtonUiNode(
          key: 'btn:trigger',
          label: 'Trigger Action',
          tone: IcButtonTone.primary,
          enabled: true,
          loading: false,
          command: UiCommand(target: '.', signal: 'chat.screen.send'),
        ),
      );

  @override
  Future<PublishedScreenView> readChildScreen(String appId, String childPath) =>
      readScreen(appId);

  @override
  Future<void> dispatch(String appId, UiCommand command) async =>
      throw StateError('Action failed on server');
}
