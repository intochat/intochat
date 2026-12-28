import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:intochat_os_flutter_shell/controls.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_inspector_drawer.dart';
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

    testWidgets('ChatInspectorDrawer renders tool calls and file artifacts', (
      tester,
    ) async {
      String? opened;
      await tester.pumpWidget(
        IcTheme(
          data: IcThemeData.warmPaper(),
          child: Directionality(
            textDirection: TextDirection.ltr,
            child: Overlay(
              initialEntries: [
                OverlayEntry(
                  builder: (_) => SizedBox(
                    width: 360,
                    height: 600,
                    child: ChatInspectorDrawer(
                      messages: const [
                        ChatMessageItem(
                          entryId: 'm1',
                          role: 'assistant',
                          authorName: 'Ino',
                          text: 'Opened workbook.',
                          toolCalls: [
                            ChatToolCallItem(
                              callId: 'c1',
                              toolName: 'window_open',
                              status: 'completed',
                              outputPreview: 'gridcraft',
                            ),
                          ],
                          hyperlinks: [
                            ChatHyperlinkItem(
                              key: 'h1',
                              label: '@Book1.xlsx',
                              brandAsset:
                                  'assets/brands/artcraft/gridcraft.png',
                              appIcon: 'gridcraft',
                              targetUri: 'C:/Downloads/Book1.xlsx',
                            ),
                          ],
                        ),
                      ],
                      streamTools: const [],
                      streamThinking: '',
                      onOpenApp: (t) => opened = t,
                      onClose: () {},
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      );

      expect(find.text('Agent Trace & Artifacts'), findsOneWidget);
      await tester.tap(find.text('@Book1.xlsx'));
      await tester.pump();
      expect(opened, contains('gridcraft?doc='));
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
