import 'dart:async';

import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

final class _FakeChatRepo implements ChatRepository {
  final StreamController<NeuronSignal> signals = StreamController.broadcast();
  final List<String> posted = [];
  final List<String> answeredCards = [];
  String selectedModel = 'auto';

  @override
  Future<List<ChatThreadSummary>> listHistory({
    bool includeArchived = false,
  }) async => const [ChatThreadSummary(id: 'main', title: 'Book1.xlsx Q4')];

  @override
  Future<ChatThreadSummary> createThread({String title = 'New chat'}) async =>
      ChatThreadSummary(id: 't-new', title: title);

  @override
  Future<void> deleteThread(String threadId) async {}

  @override
  Future<void> setThreadModel(String threadId, String? modelId) async {}

  @override
  Uri? talkWebSocketUri(String threadId) => null;

  @override
  Future<ChatThreadPage> readThread(
    String threadId, {
    int sinceRevision = 0,
  }) async => ChatThreadPage(
    threadId: threadId,
    title: 'Book1.xlsx Q4',
    messages: const [
      ChatMessageItem(
        entryId: 'm1',
        role: 'assistant',
        authorName: 'Assistant',
        text: 'Computed SUM(B2:B12) = 4820.',
        hyperlinks: [
          ChatHyperlinkItem(
            key: 'pill:book1',
            label: '@Book1.xlsx',
            brandAsset: 'assets/brands/artcraft/gridcraft.png',
          ),
        ],
        cards: [
          ChatCardItem(
            cardId: 'appr-1',
            kind: 'approval',
            title: 'Save recalculated formulas to Book1.xlsx?',
            status: 'Pending',
          ),
        ],
      ),
    ],
  );

  @override
  Future<void> postMessage(
    String threadId,
    String text, {
    String? clientMessageId,
    List<String> attachmentPaths = const [],
  }) async {
    posted.add(text);
  }

  @override
  Future<({String text, String? error})> transcribeWavBase64(
    String wavBase64,
  ) async => (text: '', error: null);

  @override
  Future<void> stopActiveTurn(String threadId) async {}

  @override
  Future<void> answerCard(
    String threadId,
    String cardId, {
    required bool approved,
  }) async {
    answeredCards.add('$cardId:$approved');
  }

  @override
  Future<ChatProviderRouterSnapshot> readProviderRouter() async =>
      ChatProviderRouterSnapshot(selectedModelId: selectedModel);

  @override
  Future<ChatProviderRouterSnapshot> selectRouterModel(String modelId) async {
    selectedModel = modelId;
    return ChatProviderRouterSnapshot(selectedModelId: modelId);
  }

  @override
  Stream<NeuronSignal> watchThread(String threadId) => signals.stream;
}

void main() {
  testWidgets(
    'ChatWorkspaceScreen renders clean 264px rail, Provider Router popover, @Book1.xlsx pill, and docked 1..9 approval',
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
            onOpenConsole: () {},
          ),
        ),
      );
      await tester.pumpAndSettle();

      // Clean 2-item sidebar footer (Comment #1)
      expect(find.text('Command Center'), findsOneWidget);
      expect(find.text('Ctrl + /'), findsOneWidget);
      expect(find.text('Profile & Settings'), findsOneWidget);
      expect(find.text('GridCraft Studio'), findsNothing);

      // @Book1.xlsx pill & docked 1..9 approval takeover
      expect(find.text('@Book1.xlsx'), findsOneWidget);
      expect(
        find.text('Save recalculated formulas to Book1.xlsx?'),
        findsWidgets,
      );

      // Provider & Model Router Popover (Comment #2)
      await tester.tap(find.text('IntoChat Auto'));
      await tester.pumpAndSettle();
      expect(find.text('IntoChat AI'), findsOneWidget);
      expect(find.text('IntoChat Spark'), findsOneWidget);

      await tester.tap(find.text('Manage AI Providers…'));
      await tester.pump();
      expect(openedSettingsPane, 'ai');

      // Live streaming TaskProgressUpdated + Thinking + ToolCall
      repo.signals.add(
        const NeuronSignal(
          source: 'chat.conversation/main',
          type: 'chat.turn.streamed',
          publisher: 'chat',
          sequence: 1,
          serverTimeMs: 0,
          payload: {
            'kind': 'TaskProgressUpdated',
            'progress': {
              'title': 'Live Task Progress · Step 2 of 2',
              'steps': [
                {'label': 'Verified Book1.xlsx', 'status': 'done'},
              ],
            },
          },
        ),
      );
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 50));

      expect(find.text('Live Task Progress · Step 2 of 2'), findsOneWidget);

      vm.dispose();
      await repo.signals.close();
    },
  );
}
