import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/runtime/host/ic_view_host.dart';
import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';
import 'package:intochat_os_flutter_shell/theme/ic_theme.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/ui_node.dart';

void main() {
  testWidgets(
    'IcCommandPalette autofocuses search, navigates with ArrowDown, and opens FigCraft on Enter',
    (tester) async {
      UiIntent? firedIntent;
      UiCommand? firedCommand;

      final node = UiNode.parse({
        'kind': 'commandPalette',
        'key': 'palette:command-center',
        'title': 'Command Center',
        'query': 'fig',
        'shortcutHint': 'Ctrl + /',
        'autoFocus': true,
        'tabIndex': 0,
        'onQueryChanged': {'target': '.', 'signal': 'console.search'},
        'items': [
          {
            'kind': 'listItem',
            'key': 'row:app-figcraft',
            'title': 'FigCraft',
            'subtitle': 'Studio',
            'trailingBadge': 'Enter',
            'selected': true,
            'intent': {'kind': 'openWindow', 'arg': 'figcraft'},
          },
          {
            'kind': 'listItem',
            'key': 'row:app-gridcraft',
            'title': 'GridCraft',
            'subtitle': 'Studio',
            'trailingBadge': 'Enter',
            'intent': {'kind': 'openWindow', 'arg': 'gridcraft'},
          },
        ],
      });

      final theme = IcThemeController()..setMode(IcThemeMode.dark);
      await tester.pumpWidget(
        IcRootApp(
          themeController: theme,
          home: FocusTraversalGroup(
            policy: OrderedTraversalPolicy(),
            child: IcViewHost(
              node: node,
              onDispatch: (cmd) => firedCommand = cmd,
              onIntent: (intent) => firedIntent = intent,
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Verify FocusTraversalOrder is applied for tabIndex: 0
      expect(find.byType(FocusTraversalOrder), findsOneWidget);
      expect(find.text('FigCraft'), findsOneWidget);
      expect(find.text('GridCraft'), findsOneWidget);

      // Press Enter -> should immediately open FigCraft (index 0)
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(firedIntent?.kind, 'openWindow');
      expect(firedIntent?.arg, 'figcraft');

      // Press ArrowDown -> highlights GridCraft (index 1), then Enter opens GridCraft
      firedIntent = null;
      await tester.sendKeyEvent(LogicalKeyboardKey.arrowDown);
      await tester.pump();
      await tester.sendKeyEvent(LogicalKeyboardKey.enter);
      await tester.pump();
      expect(firedIntent?.kind, 'openWindow');
      expect(firedIntent?.arg, 'gridcraft');

      // Press Escape -> dismisses Command Center
      firedIntent = null;
      await tester.sendKeyEvent(LogicalKeyboardKey.escape);
      await tester.pump();
      expect(firedIntent?.arg, 'console:close');
      expect(firedCommand, isNull);
    },
  );
}
