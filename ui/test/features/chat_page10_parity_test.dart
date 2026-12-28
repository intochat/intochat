import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';

final class _FakePage10ChatRepo implements ChatRepository {
  final StreamController<NeuronSignal> _signals = StreamController.broadcast();
  String _selectedModel = 'auto';

  @override
  Future<List<ChatThreadSummary>> listHistory({
    bool includeArchived = false,
  }) async => const [ChatThreadSummary(id: 't1', title: 'IntoChat OS v8.1')];

  @override
  Future<ChatThreadSummary> createThread({String title = 'New chat'}) async =>
      ChatThreadSummary(id: 't2', title: title);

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
  }) async => const ChatThreadPage(
    threadId: 't1',
    title: 'IntoChat OS v8.1',
    messages: [
      ChatMessageItem(
        entryId: 'm1',
        role: 'assistant',
        authorName: 'IntoChat',
        text: 'Synced v8.1 Frosted Vellum tokens.',
      ),
    ],
  );

  @override
  Future<void> postMessage(
    String threadId,
    String text, {
    String? clientMessageId,
    List<String> attachmentPaths = const [],
  }) async {}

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
  }) async {}

  @override
  Future<ChatProviderRouterSnapshot> readProviderRouter() async =>
      ChatProviderRouterSnapshot(selectedModelId: _selectedModel);

  @override
  Future<ChatProviderRouterSnapshot> selectRouterModel(String modelId) async {
    _selectedModel = modelId;
    return ChatProviderRouterSnapshot(selectedModelId: modelId);
  }

  @override
  Stream<NeuronSignal> watchThread(String threadId) => _signals.stream;
}

void main() {
  testWidgets(
    'Page 10 & Page 20 ChatWorkspaceScreen renders WarmPaper/WarmInk at desktop and mobile sizes with IcProviderTilePopover',
    (tester) async {
      for (final theme in [
        IcThemeData.warmPaper(),
        IcThemeData.obsidianInk(),
      ]) {
        final vm = ChatViewModel(_FakePage10ChatRepo());

        // Desktop 1280x820
        tester.view.physicalSize = const Size(1280, 820);
        tester.view.devicePixelRatio = 1.0;
        addTearDown(tester.view.resetPhysicalSize);

        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: ChatWorkspaceScreen(
              key: ValueKey('desktop_${theme.brightness.name}'),
              viewModel: vm,
              onOpenSettings: (_) {},
              onOpenApp: (_) {},
              onToggleTheme: () {},
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(find.byType(IcMobilePillDock), findsNothing);
        await tester.tap(find.text('IntoChat Auto').first);
        await tester.pumpAndSettle();
        expect(find.byType(IcProviderTilePopover), findsOneWidget);
        expect(tester.takeException(), isNull);

        // Mobile 393x800
        tester.view.physicalSize = const Size(393, 800);
        await tester.pumpWidget(
          IcRootApp(
            themeOverride: theme,
            home: ChatWorkspaceScreen(
              viewModel: vm,
              onOpenSettings: (_) {},
              onOpenApp: (_) {},
              onToggleTheme: () {},
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(find.byType(IcMobilePillDock), findsOneWidget);
        expect(tester.takeException(), isNull);
      }
    },
  );
}
