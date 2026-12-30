import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls/overlays/ic_shortcuts_overlay.dart';
import 'package:intochat_os_flutter_shell/runtime/window/window_spec.dart';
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

      testWidgets('opens shortcuts modal overlay and dismisses on Escape', (
        tester,
      ) async {
        await tester.binding.setSurfaceSize(const Size(1280, 800));
        addTearDown(() => tester.binding.setSurfaceSize(null));

        var shortcutsOpen = true;
        late StateSetter rebuildHost;

        await tester.pumpWidget(
          IcTheme(
            data: entry.value,
            child: Directionality(
              textDirection: TextDirection.ltr,
              child: StatefulBuilder(
                builder: (ctx, setState) {
                  rebuildHost = setState;
                  return SurfaceHost(
                    primary: const Center(child: Text('Chat Primary')),
                    shortcutsOpen: shortcutsOpen,
                    buildSurface: (s, {onClose}) =>
                        Center(child: Text('Surface ${s.appId}')),
                    shortcutsBuilder: (_) => IcShortcutsOverlay(
                      onClose: () => rebuildHost(() => shortcutsOpen = false),
                    ),
                    onCloseShortcuts: () =>
                        rebuildHost(() => shortcutsOpen = false),
                  );
                },
              ),
            ),
          ),
        );

        expect(find.text('Keyboard Shortcuts'), findsNWidgets(2));
        expect(find.text('Command Center'), findsOneWidget);

        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pump();

        expect(shortcutsOpen, isFalse);
        expect(find.text('Command Center'), findsNothing);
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
}
