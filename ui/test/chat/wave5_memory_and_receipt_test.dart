import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/src/chat/patterns/patterns.dart';
import 'package:intochat_os_flutter_shell/src/chat/widgets/remember_this_card.dart';

Widget _wrap(Widget child) => MaterialApp(
  theme: ThemeData.dark(),
  home: Scaffold(body: child),
);

void main() {
  group('Wave 5.4 RememberThisCard & System-1 Receipt Badge', () {
    testWidgets('RememberThisCard renders metadata and submits on tap', (
      tester,
    ) async {
      String? savedSubject;
      String? savedText;
      String? savedKind;
      String? savedScope;

      await tester.pumpWidget(
        _wrap(
          RememberThisCard(
            subject: 'Deploy window',
            text: 'Never deploy to production on Fridays.',
            kind: 'rule',
            scope: 'workspace',
            onRemember: (subject, text, kind, scope) {
              savedSubject = subject;
              savedText = text;
              savedKind = kind;
              savedScope = scope;
            },
            onDismiss: () {},
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(
        find.byKey(const ValueKey('chat-remember-this-card')),
        findsOneWidget,
      );
      expect(find.text('Deploy window'), findsOneWidget);
      expect(find.text('rule'), findsOneWidget);
      expect(find.text('workspace'), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('remember-this-submit')));
      await tester.pumpAndSettle();

      expect(savedSubject, 'Deploy window');
      expect(savedText, 'Never deploy to production on Fridays.');
      expect(savedKind, 'rule');
      expect(savedScope, 'workspace');
    });

    testWidgets(
      'RememberThisCard supports inline edit and keyboard shortcuts',
      (tester) async {
        String? savedSubject;
        var dismissed = false;

        await tester.pumpWidget(
          _wrap(
            RememberThisCard(
              subject: 'Preferred shell',
              text: 'Use PowerShell on Windows.',
              onRemember: (subject, _, _, _) => savedSubject = subject,
              onDismiss: () => dismissed = true,
            ),
          ),
        );
        await tester.pumpAndSettle();

        await tester.sendKeyEvent(LogicalKeyboardKey.keyE);
        await tester.pumpAndSettle();
        expect(
          find.byKey(const ValueKey('remember-this-subject-field')),
          findsOneWidget,
        );

        await tester.enterText(
          find.byKey(const ValueKey('remember-this-subject-field')),
          'Windows shell',
        );
        await tester.tap(find.byKey(const ValueKey('remember-this-edit')));
        await tester.pumpAndSettle();

        await tester.sendKeyEvent(LogicalKeyboardKey.enter);
        await tester.pumpAndSettle();
        expect(savedSubject, 'Windows shell');

        await tester.sendKeyEvent(LogicalKeyboardKey.escape);
        await tester.pumpAndSettle();
        expect(dismissed, isTrue);
      },
    );

    testWidgets(
      'GiReceipt renders System-1 inline badge only on System-1 fast path',
      (tester) async {
        const s1Receipt = UiGiTurnReceipt(
          turnId: 'turn-s1',
          usedSystemOneFastPath: true,
          gateLatencyMs: 0.4,
          outcomeStatus: 'Positive',
        );

        await tester.pumpWidget(
          _wrap(
            const UiAssistantMessage(
              body: Text('Cached reflex answer.'),
              model: 'Local Reflex',
              giReceipt: s1Receipt,
              keepActionsVisible: true,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const ValueKey('gi-receipt-system1-badge')),
          findsOneWidget,
        );
        expect(find.text('⚡ System-1 · 0 tokens · <1ms'), findsOneWidget);

        const s2Receipt = UiGiTurnReceipt(
          turnId: 'turn-s2',
          usedSystemOneFastPath: false,
          gateLatencyMs: 12.0,
          outcomeStatus: 'Positive',
        );

        await tester.pumpWidget(
          _wrap(
            const UiAssistantMessage(
              body: Text('Full model answer.'),
              model: 'Qwen 14B',
              giReceipt: s2Receipt,
              keepActionsVisible: true,
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const ValueKey('gi-receipt-system1-badge')),
          findsNothing,
        );
      },
    );
  });
}
