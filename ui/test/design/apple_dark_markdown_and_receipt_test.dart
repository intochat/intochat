import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/design/patterns/ui_markdown.dart';

Widget _darkApp(Widget child) => MaterialApp(
  theme: UiTheme.intochat(Brightness.dark),
  home: Scaffold(body: Center(child: child)),
);

void main() {
  group('W1-E Apple Dark User Bubble', () {
    testWidgets(
      'dark UiUserBubble uses Apple dark graphite #2A2A2C + 1px hairline + #FFFFFF text',
      (tester) async {
        await tester.pumpWidget(
          _darkApp(const UiUserBubble(child: Text('Hello dark mode'))),
        );
        await tester.pumpAndSettle();

        final container = tester.widget<Container>(
          find.descendant(
            of: find.byType(UiUserBubble),
            matching: find.byType(Container),
          ),
        );
        final decoration = container.decoration! as BoxDecoration;
        expect(decoration.color, const Color(0xFF2A2A2C));
        expect(decoration.color, isNot(const Color(0xFFFFFFFF)));
        expect(decoration.border, isNotNull);

        final defaultText = tester.widget<DefaultTextStyle>(
          find.descendant(
            of: find.byType(UiUserBubble),
            matching: find.byType(DefaultTextStyle),
          ).first,
        );
        expect(defaultText.style.color, const Color(0xFFFFFFFF));
      },
    );
  });

  group('W1-E UiMarkdown dark code block & links', () {
    testWidgets(
      'renders dark #1C1C1E code block with 11px radius, language header, and 1-click Copy',
      (tester) async {
        String? copiedText;
        tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
          SystemChannels.platform,
          (call) async {
            if (call.method == 'Clipboard.setData') {
              copiedText = (call.arguments as Map)['text'] as String?;
            }
            return null;
          },
        );
        addTearDown(
          () => tester.binding.defaultBinaryMessenger.setMockMethodCallHandler(
            SystemChannels.platform,
            null,
          ),
        );

        await tester.pumpWidget(
          _darkApp(
            const SizedBox(
              width: 520,
              child: UiMarkdown('```dart\nfinal x = 42;\n```'),
            ),
          ),
        );
        await tester.pumpAndSettle();

        expect(find.text('dart'), findsOneWidget);
        expect(find.text('Copy'), findsOneWidget);
        expect(find.textContaining('final x = 42;'), findsOneWidget);

        final codeContainer = tester
            .widgetList<Container>(find.byType(Container))
            .firstWhere((w) {
              final d = w.decoration;
              return d is BoxDecoration &&
                  d.color == const Color(0xFF1C1C1E) &&
                  d.borderRadius == BorderRadius.circular(11);
            });
        expect(codeContainer, isNotNull);

        await tester.tap(find.text('Copy'));
        await tester.pump();
        expect(copiedText, contains('final x = 42;'));
        expect(find.text('Copied'), findsOneWidget);

        await tester.pump(const Duration(seconds: 3));
      },
    );
  });

  group('W1-E GI Receipt micro-pill & popover', () {
    testWidgets(
      'hides System-2 receipt card by default and opens full receipt in popover on demand',
      (tester) async {
        const receipt = UiGiTurnReceipt(
          turnId: 'turn-99',
          usedSystemOneFastPath: false,
          executionPath: 'system-2-assisted',
          decisionGateMode: 'Abstain',
          selectedRoute: 'none',
          gateLatencyMs: 2188.8,
          wokenZettelCount: 4,
          wokenZettelIds: ['z-1', 'z-2', 'z-3', 'z-4'],
          outcomeStatus: 'Pending',
        );

        await tester.pumpWidget(
          _darkApp(
            const SizedBox(
              width: 600,
              child: UiAssistantMessage(
                body: Text('Here is your answer.'),
                model: 'Qwen 14B',
                giReceipt: receipt,
                keepActionsVisible: true,
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();

        // Always-expanded card details are NOT shown in default chat.
        expect(find.text('4 Zettels'), findsNothing);
        expect(find.text('2188.8 ms'), findsNothing);
        expect(find.text('Pending'), findsNothing);
        expect(
          find.byKey(const ValueKey('gi-receipt-details:turn-99')),
          findsNothing,
        );

        // Whisper-quiet micro-pill is present in the footer.
        expect(find.text('S2'), findsOneWidget);
        expect(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-99')),
          findsOneWidget,
        );

        // Tapping the micro-pill opens the full receipt popover on demand.
        await tester.tap(
          find.byKey(const ValueKey('gi-receipt-toggle:turn-99')),
        );
        await tester.pumpAndSettle();

        expect(
          find.byKey(const ValueKey('gi-receipt-details:turn-99')),
          findsOneWidget,
        );
        expect(find.text('System-2'), findsOneWidget);
        expect(find.text('4 Zettels'), findsOneWidget);
        expect(find.text('2188.8 ms'), findsOneWidget);
        expect(find.text('Pending'), findsOneWidget);
      },
    );
  });
}
