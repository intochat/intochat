import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/shell/surface_host.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  for (final entry in <String, IcThemeData>{
    'WarmPaper': IcThemeData.warmPaper(),
    'ObsidianInk': IcThemeData.obsidianInk(),
  }.entries) {
    group('SurfaceHost (${entry.key})', () {
      testWidgets('renders split-pane with Pop Out at desktop width', (
        tester,
      ) async {
        await tester.binding.setSurfaceSize(const Size(1400, 800));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        DockedSurface? poppedOut;
        var closed = false;
        final docked = DockedSurface(
          appId: 'notes',
          title: 'IntoChat · Notes',
          spec: WindowSpec.defaultsForRole(WindowRole.workspace),
        );

        await tester.pumpWidget(
          IcTheme(
            data: entry.value,
            child: Directionality(
              textDirection: TextDirection.ltr,
              child: SurfaceHost(
                primary: const Center(child: Text('Chat Primary')),
                docked: docked,
                buildSurface: (s, {onClose}) =>
                    Center(child: Text('Surface ${s.appId}')),
                onPopOutDocked: (s) => poppedOut = s,
                onCloseDocked: () => closed = true,
              ),
            ),
          ),
        );

        expect(find.text('Chat Primary'), findsOneWidget);
        expect(find.text('Surface notes'), findsOneWidget);
        expect(find.text('Pop Out'), findsOneWidget);

        await tester.tap(find.text('Pop Out'));
        await tester.pump();
        expect(poppedOut?.appId, 'notes');
        expect(closed, isFalse);
        expect(tester.takeException(), isNull);
      });

      testWidgets('renders adaptive full-pane + centered Sheet on mobile', (
        tester,
      ) async {
        await tester.binding.setSurfaceSize(const Size(393, 800));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        final docked = DockedSurface(
          appId: 'tasks',
          title: 'IntoChat · Tasks',
          spec: WindowSpec.defaultsForRole(WindowRole.workspace),
        );
        final sheet = DockedSurface(
          appId: 'vault-prompt',
          title: 'IntoChat PIN-Vault',
          spec: WindowSpec.defaultsForRole(WindowRole.sheet),
        );

        await tester.pumpWidget(
          IcTheme(
            data: entry.value,
            child: Directionality(
              textDirection: TextDirection.ltr,
              child: SurfaceHost(
                primary: const Center(child: Text('Chat Primary')),
                docked: docked,
                sheet: sheet,
                buildSurface: (s, {onClose}) =>
                    Center(child: Text('Surface ${s.appId}')),
              ),
            ),
          ),
        );

        expect(find.text('Chat Primary'), findsNothing);
        expect(find.text('Surface tasks'), findsOneWidget);
        expect(find.text('IntoChat PIN-Vault'), findsOneWidget);
        expect(find.text('Surface vault-prompt'), findsOneWidget);
        expect(tester.takeException(), isNull);
      });

      testWidgets(
        'modal sheet displays header title + Close button and dismisses on click, Escape, and backdrop tap',
        (tester) async {
          await tester.binding.setSurfaceSize(const Size(1280, 800));
          addTearDown(() => tester.binding.setSurfaceSize(null));

          var dismissCount = 0;
          final sheet = DockedSurface(
            appId: 'onboarding',
            title: 'Welcome to IntoChat',
            spec: WindowSpec.defaultsForRole(WindowRole.sheet),
          );

          await tester.pumpWidget(
            IcTheme(
              data: entry.value,
              child: Directionality(
                textDirection: TextDirection.ltr,
                child: SurfaceHost(
                  primary: const Center(child: Text('Chat Primary')),
                  sheet: sheet,
                  onCloseSheet: () => dismissCount++,
                  buildSurface: (s, {onClose}) =>
                      Center(child: Text('Surface ${s.appId}')),
                ),
              ),
            ),
          );

          expect(find.text('Welcome to IntoChat'), findsOneWidget);
          expect(
            find.byKey(const ValueKey('modal-surface:close')),
            findsOneWidget,
          );

          // Tapping inside the sheet body does not dismiss
          await tester.tap(find.text('Surface onboarding'));
          await tester.pump();
          expect(dismissCount, 0);

          // Clicking the visible Close (x) button dismisses
          await tester.tap(find.byKey(const ValueKey('modal-surface:close')));
          await tester.pump();
          expect(dismissCount, 1);

          // Pressing Escape dismisses
          await tester.sendKeyEvent(LogicalKeyboardKey.escape);
          await tester.pump();
          expect(dismissCount, 2);

          // Tapping the backdrop scrim outside the modal dismisses
          await tester.tapAt(const Offset(12, 12));
          await tester.pump();
          expect(dismissCount, 3);
          expect(tester.takeException(), isNull);
        },
      );
    });
  }

  group('Global chat shortcuts', () {
    testWidgets(
      'Ctrl+N on Linux/Windows triggers newChat; Ctrl+K, Cmd+K, Ctrl+/ toggle console',
      (tester) async {
        var newChatCount = 0;
        var consoleOpen = false;
        late StateSetter setHostState;

        await tester.pumpWidget(
          StatefulBuilder(
            builder: (_, setState) {
              setHostState = setState;
              return IcRootApp(
                themeOverride: IcThemeData.warmPaper(),
                shortcuts: buildChatShellShortcuts(
                  platform: TargetPlatform.linux,
                  onNewChat: () => newChatCount++,
                  onToggleConsole: () =>
                      setHostState(() => consoleOpen = !consoleOpen),
                ),
                home: SurfaceHost(
                  primary: Center(
                    child: IcChatComposer(
                      key: const ValueKey('composer:chat:main'),
                      onSubmit: (_) {},
                    ),
                  ),
                  consoleOpen: consoleOpen,
                  buildSurface: (s, {onClose}) => Text('Surface ${s.appId}'),
                  consoleBuilder: (_) =>
                      const Center(child: Text('Command Center')),
                  onCloseConsole: () => setHostState(() => consoleOpen = false),
                ),
              );
            },
          ),
        );
        await tester.pumpAndSettle();

        // Ctrl+N triggers newChat on Linux/Windows.
        await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
        await tester.sendKeyEvent(LogicalKeyboardKey.keyN);
        await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
        await tester.pump();
        expect(newChatCount, 1);

        // Ctrl+K opens Command Center.
        await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
        await tester.sendKeyEvent(LogicalKeyboardKey.keyK);
        await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
        await tester.pumpAndSettle();
        expect(consoleOpen, isTrue);
        expect(find.text('Command Center'), findsOneWidget);

        // Escape dismisses open console overlay without being swallowed by idle composer.
        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();
        expect(consoleOpen, isFalse);
        expect(find.text('Command Center'), findsNothing);

        // Ctrl+/ opens Command Center, and Cmd+K closes it.
        await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
        await tester.sendKeyEvent(LogicalKeyboardKey.slash);
        await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
        await tester.pumpAndSettle();
        expect(consoleOpen, isTrue);

        await tester.sendKeyDownEvent(LogicalKeyboardKey.metaLeft);
        await tester.sendKeyEvent(LogicalKeyboardKey.keyK);
        await tester.sendKeyUpEvent(LogicalKeyboardKey.metaLeft);
        await tester.pumpAndSettle();
        expect(consoleOpen, isFalse);
      },
    );

    testWidgets('Cmd+N on macOS triggers newChat while Ctrl+N does not', (
      tester,
    ) async {
      var newChatCount = 0;

      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.warmPaper(),
          shortcuts: buildChatShellShortcuts(
            platform: TargetPlatform.macOS,
            onNewChat: () => newChatCount++,
            onToggleConsole: () {},
          ),
          home: const Center(child: Text('Chat Primary')),
        ),
      );
      await tester.pumpAndSettle();

      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyN);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(newChatCount, 0);

      await tester.sendKeyDownEvent(LogicalKeyboardKey.metaLeft);
      await tester.sendKeyEvent(LogicalKeyboardKey.keyN);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.metaLeft);
      await tester.pump();
      expect(newChatCount, 1);
    });
  });
}
