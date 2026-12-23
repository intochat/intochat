import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

MessageNode _msg(String id, String role, String text) => MessageNode(
  id: id,
  role: role,
  text: text,
  cards: null,
  activities: null,
  status: 'completed',
  model: null,
  retry: null,
  modelLabel: null,
  providerIcon: null,
  error: null,
  sender: null,
  attachments: null,
);

void main() {
  group('ConversationView hygiene', () {
    test('deduplicates duplicate voice transcripts within 2s window', () {
      final t0 = DateTime(2026, 12, 18, 10, 0, 0);
      final seenAt = <String, DateTime>{
        'voice:1': t0,
        'said:1': t0.add(const Duration(milliseconds: 800)),
        'said:2': t0.add(const Duration(seconds: 5)),
      };

      final result = ConversationView.deduplicateTimelineMessages(
        [
          _msg('voice:1', 'user', 'Hello   Jarvis'),
          _msg('said:1', 'user', 'hello jarvis '),
          _msg('said:2', 'user', 'hello jarvis'),
        ],
        seenAt: seenAt,
        now: t0,
      );

      expect(result.length, 2);
      expect(result[0].id, 'said:1');
      expect(result[1].id, 'said:2');
    });

    testWidgets(
      'renders dark-mode user bubble with Apple surface-tile-2 tokens',
      (tester) async {
        await tester.pumpWidget(
          MaterialApp(
            theme: UiTheme.dark('intochat'),
            home: Scaffold(
              body: ViewHost(
                kind: 'view',
                name: 'local/apps/ino/view',
                overrides: ViewHostOverrides(
                  knowsApp: (_) => false,
                  onAction: (_) async => null,
                  load: (_, _) async => PublishedViewPayload.fromJson({
                    'generation': 1,
                    'view': {
                      'title': 'Ino',
                      'root': {
                        'kind': 'conversation',
                        'key': 'conv',
                        'messages': [
                          {
                            'id': 'u1',
                            'role': 'user',
                            'text': 'Dark mode check',
                            'status': 'completed',
                          },
                        ],
                        'composer': {
                          'key': 'composer',
                          'onSubmit': {'target': '.', 'signal': 'ino.send'},
                          'placeholder': 'Message...',
                          'enabled': true,
                        },
                        'status': 'ready',
                      },
                    },
                  }),
                ),
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        final bubbleFinder = find.byKey(const ValueKey('msg-user-bubble:u1'));
        expect(bubbleFinder, findsOneWidget);

        final container = tester.widget<Container>(bubbleFinder);
        final decoration = container.decoration! as BoxDecoration;
        expect(decoration.color, UiColors.intochatDark.surface);

        final text = tester.widget<Text>(find.text('Dark mode check'));
        expect(text.style?.color, const Color(0xFFFFFFFF));
        expect(text.style?.fontSize, 17);
        expect(text.style?.fontFamily, 'SF Pro Text');
        expect(text.style?.height, 1.47);
      },
    );
  });
}
