import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

void main() {
  testWidgets(
    'SplitStageCanvas renders 40/60 split with @agent chip and Pop-Out',
    (tester) async {
      var poppedOut = false;
      await tester.pumpWidget(
        MaterialApp(
          home: Scaffold(
            body: SizedBox(
              width: 1200,
              height: 700,
              child: SplitStageCanvas(
                chatPane: const Text('Chat Thread'),
                stagePane: const Text('DeckCraft Slide 1'),
                documentTitle: 'Q3 Roadmap.pptx',
                activeAgentHandle: '@deckcraft',
                onPopOut: () => poppedOut = true,
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Chat Thread'), findsOneWidget);
      expect(find.text('DeckCraft Slide 1'), findsOneWidget);
      expect(find.text('Q3 Roadmap.pptx'), findsOneWidget);
      expect(find.text('@deckcraft editing'), findsOneWidget);

      await tester.tap(find.byKey(const ValueKey('split-stage-popout')));
      expect(poppedOut, isTrue);
    },
  );
}
