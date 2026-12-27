import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

final class _FakeChatRepo implements ChatRepository {
  final StreamController<NeuronSignal> signals = StreamController.broadcast();
  final List<String> posted = [];

  @override
  Future<List<ChatThreadSummary>> listHistory({
    bool includeArchived = false,
  }) async => const [ChatThreadSummary(id: 'main', title: 'Ino')];

  @override
  Future<ChatThreadSummary> createThread({String title = 'New chat'}) async =>
      ChatThreadSummary(id: 't-new', title: title);

  @override
  Future<ChatThreadPage> readThread(
    String threadId, {
    int sinceRevision = 0,
  }) async =>
      ChatThreadPage(threadId: threadId, title: 'Ino', messages: const []);

  @override
  Future<void> postMessage(
    String threadId,
    String text, {
    String? clientMessageId,
  }) async {
    posted.add(text);
  }

  @override
  Future<void> stopActiveTurn(String threadId) async {}

  @override
  Stream<NeuronSignal> watchThread(String threadId) => signals.stream;
}

void main() {
  testWidgets(
    'ChatWorkspaceScreen renders clean hero, live thinking/tool telemetry, and routes Auto Routing to Settings',
    (tester) async {
      final repo = _FakeChatRepo();
      final vm = ChatViewModel(repo);
      String? openedSettingsPane;

      await tester.pumpWidget(
        IcRootApp(
          themeOverride: IcThemeData.obsidianInk(),
          home: ChatWorkspaceScreen(
            viewModel: vm,
            onOpenSettings: (pane) => openedSettingsPane = pane,
            onOpenApp: (_) {},
            onToggleTheme: () {},
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('What do you need?'), findsOneWidget);
      expect(find.textContaining('PIN-Vault'), findsNothing);

      await tester.tap(find.text('Auto'));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Configure Providers…'));
      await tester.pump();
      expect(openedSettingsPane, 'ai');

      repo.signals.add(
        const NeuronSignal(
          source: 'chat.conversation/main',
          type: 'chat.turn.streamed',
          publisher: 'chat',
          sequence: 1,
          serverTimeMs: 0,
          payload: {'kind': 'ThinkingDelta', 'text': 'Inspecting CSV rows'},
        ),
      );
      repo.signals.add(
        const NeuronSignal(
          source: 'chat.conversation/main',
          type: 'chat.turn.streamed',
          publisher: 'chat',
          sequence: 2,
          serverTimeMs: 0,
          payload: {
            'kind': 'ToolCallCompleted',
            'callId': 'c1',
            'toolName': 'gridcraft_export_xlsx',
            'text': 'Saved q1.xlsx',
          },
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));

      expect(find.text('Thinking…'), findsOneWidget);
      expect(find.text('gridcraft_export_xlsx'), findsOneWidget);
      expect(find.text('Saved q1.xlsx'), findsOneWidget);

      vm.dispose();
      await repo.signals.close();
    },
  );
}
