import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/chat_thread_entry_tile.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/chat_tools_summary.dart';
import 'package:intochat_os_flutter_shell/src/theme/mix/ui_theme.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: UiTheme.light('warm-paper'),
  home: Scaffold(body: Center(child: child)),
);

void main() {
  testWidgets(
    'ChatToolsSummary shows human-readable live step and expands on tap',
    (tester) async {
      await tester.pumpWidget(
        _wrap(
          const ChatToolsSummary(
            activities: [
              ActivityNode(
                id: 'a1',
                title: 'tools_search',
                status: 'running',
                detail: '42 ms',
                icon: null,
                category: null,
              ),
            ],
          ),
        ),
      );

      expect(find.text('Searching tools…'), findsOneWidget);
      expect(find.text('tools_search'), findsNothing);

      await tester.tap(find.byKey(const ValueKey('msg-tools-toggle')));
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 200));

      expect(find.text('tools_search'), findsOneWidget);
      expect(find.text('· 42 ms'), findsOneWidget);
    },
  );

  testWidgets('ChatThreadAssistantTile folds toolNames into collapsible pill', (
    tester,
  ) async {
    await tester.pumpWidget(
      _wrap(
        const ChatThreadAssistantTile(
          text: 'All set.',
          toolNames: ['screen_compose', 'tools_search'],
        ),
      ),
    );

    expect(find.text('Used 2 tools'), findsOneWidget);
    expect(find.text('screen_compose'), findsNothing);

    await tester.tap(find.byKey(const ValueKey('msg-tools-toggle')));
    await tester.pumpAndSettle();

    expect(find.text('Composed screen'), findsOneWidget);
    expect(find.text('screen_compose'), findsOneWidget);
    expect(find.text('Searched tools'), findsOneWidget);
    expect(find.text('tools_search'), findsOneWidget);
  });
}
