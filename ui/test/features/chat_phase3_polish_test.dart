import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_provider_router_popover.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_voice_call_sheet.dart';
import 'package:intochat_os_flutter_shell/theme.dart';

void main() {
  group('Chat Phase 3–5 Polish Parity', () {
    testWidgets('IcToolCallCard expands JSON args and triggers onInspect', (
      tester,
    ) async {
      var inspected = false;
      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.obsidianInk(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: IcToolCallCard(
              toolName: 'window_open',
              status: 'completed',
              argumentsJson: '{"documentPath":"C:/Downloads/Book1.xlsx"}',
              outputPreview: '{"kind":"window_open","appId":"gridcraft"}',
              onInspect: () => inspected = true,
            ),
          ),
        ),
      );

      expect(find.text('window_open'), findsOneWidget);
      await tester.tap(find.text('window_open'));
      await tester.pump();
      expect(find.textContaining('Book1.xlsx'), findsOneWidget);

      await tester.tap(find.text('Trace →'));
      await tester.pump();
      expect(inspected, isTrue);
    });

    testWidgets('IcTurnActivity renders collapsed summary and expands steps', (
      tester,
    ) async {
      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.warmPaper(),
          child: const Directionality(
            textDirection: TextDirection.ltr,
            child: IcTurnActivity(
              thinkingText: 'Checking active model via DigitalBrain.',
              thinkingDurationMs: 1200,
              steps: [
                IcTurnActivityStep(
                  label: 'brain_models',
                  status: 'completed',
                  outputPreview: 'ollama/qwen3:14b',
                ),
              ],
            ),
          ),
        ),
      );

      expect(find.textContaining('Thought for 1.2s'), findsOneWidget);
      expect(find.textContaining('Used 1 tool'), findsOneWidget);
      await tester.tap(find.textContaining('Thought for 1.2s'));
      await tester.pump();
      expect(
        find.text('Checking active model via DigitalBrain.'),
        findsOneWidget,
      );
      expect(find.text('brain_models'), findsOneWidget);
    });

    testWidgets('ChatVoiceCallSheet never shows Live when disconnected', (
      tester,
    ) async {
      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.obsidianInk(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: ChatVoiceCallSheet(
              talkUri: null,
              isAssistantSpeaking: false,
              lastReplyPreview: '',
              onSendUtterance: (_) {},
              onInterrupt: () {},
              onEndCall: () {},
            ),
          ),
        ),
      );

      expect(find.text('Live'), findsNothing);
      expect(find.text('Connecting'), findsWidgets);
    });

    testWidgets('ChatProviderRouterPopover renders cleanly at 540px width', (
      tester,
    ) async {
      await tester.binding.setSurfaceSize(const Size(800, 600));
      addTearDown(() => tester.binding.setSurfaceSize(null));

      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.obsidianInk(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: Center(
              child: ChatProviderRouterPopover(
                router: const ChatProviderRouterSnapshot(),
                onSelectModel: (_) {},
                onConfigureProviders: () {},
                onClose: () {},
              ),
            ),
          ),
        ),
      );

      expect(find.text('IntoChat Auto'), findsOneWidget);
      expect(tester.takeException(), isNull);
    });
  });
}
