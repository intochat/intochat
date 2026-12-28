import 'package:intochat_os_flutter_shell/shell/ic_root_app.dart';

import 'dart:async';

import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_panel.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_select.dart';
import 'package:intochat_os_flutter_shell/controls/layout/ic_setting_row.dart';
import 'package:intochat_os_flutter_shell/controls/inputs/ic_toggle.dart';
import 'package:intochat_os_flutter_shell/controls/navigation/ic_navigation_view.dart';
import 'package:intochat_os_flutter_shell/wire/nodes/layout_nodes.dart';
import 'package:intochat_os_flutter_shell/runtime/transport/neuron_channel.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_models.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_repository.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_view_model.dart';
import 'package:intochat_os_flutter_shell/features/chat/chat_workspace_screen.dart';
import 'package:intochat_os_flutter_shell/shell/standalone_console_screen.dart';

final class _FakeChatRepo implements ChatRepository {
  @override
  Future<List<ChatThreadSummary>> listHistory({
    bool includeArchived = false,
  }) async => const [];

  @override
  Future<ChatThreadSummary> createThread({String title = 'New chat'}) async =>
      ChatThreadSummary(id: 't1', title: title);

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
  }) async =>
      ChatThreadPage(threadId: threadId, title: 'IntoChat', messages: const []);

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
      const ChatProviderRouterSnapshot(
        selectedModelId: 'auto',
        providers: [
          ChatProviderStatus(
            providerId: 'intochat',
            displayName: 'IntoChat',
            brandAsset: 'assets/icons/svg/intochat.svg',
            isConfigured: true,
            isLocal: false,
            models: [
              ChatModelOption(
                modelId: 'intochat/auto',
                displayName: 'IntoChat Auto',
                subtitle: 'Automatic fast & deep routing',
              ),
              ChatModelOption(
                modelId: 'intochat/spark',
                displayName: 'IntoChat Spark',
                subtitle: 'Fast everyday chat & voice',
              ),
            ],
          ),
        ],
      );

  @override
  Future<ChatProviderRouterSnapshot> selectRouterModel(String modelId) async =>
      ChatProviderRouterSnapshot(selectedModelId: modelId);

  @override
  Stream<NeuronSignal> watchThread(String threadId) => const Stream.empty();
}

void main() {
  testWidgets(
    'Settings NavigationView + SettingRow(Toggle + Select) renders with 0px overflow',
    (tester) async {
      tester.view.physicalSize = const Size(960, 640);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      await tester.pumpWidget(
        IcRootApp(
          home: IcNavigationView(
            items: const [
              NavItemUiModel(
                id: 'general',
                label: 'General',
                icon: 'settings',
                selected: true,
              ),
              NavItemUiModel(
                id: 'ai',
                label: 'AI & Providers',
                icon: 'sparkles',
              ),
            ],
            content: IcPanel(
              title: 'System & Startup',
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  IcSettingRow(
                    title: 'Launch IntoChat OS on Startup',
                    description: 'Starts background Kernel automatically.',
                    control: IcToggle(
                      label: 'Launch on Startup',
                      value: true,
                      showLabel: false,
                      onChanged: (_) {},
                    ),
                  ),
                  IcSettingRow(
                    title: 'Display Language',
                    description: 'Applies to Chat, Settings, and all apps.',
                    control: IcSelect(
                      label: 'Language',
                      selectedId: 'en-US',
                      showLabel: false,
                      options: const [
                        IcSelectOption(id: 'en-US', label: 'English — US'),
                        IcSelectOption(id: 'uk-UA', label: 'Ukrainian'),
                      ],
                      onChanged: (_) {},
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('Launch IntoChat OS on Startup'), findsOneWidget);
      expect(find.text('Display Language'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets(
    'ChatWorkspaceScreen renders IntoChat Auto, Call Ino, and Voice Sheet with 0px overflow',
    (tester) async {
      tester.view.physicalSize = const Size(1280, 800);
      tester.view.devicePixelRatio = 1.0;
      addTearDown(tester.view.reset);

      final vm = ChatViewModel(_FakeChatRepo());
      addTearDown(vm.dispose);

      await tester.pumpWidget(
        IcRootApp(
          home: ChatWorkspaceScreen(
            viewModel: vm,
            onOpenSettings: (_) {},
            onOpenApp: (_) {},
            onToggleTheme: () {},
          ),
        ),
      );
      await tester.pumpAndSettle();

      expect(find.text('IntoChat Auto'), findsOneWidget);
      expect(find.text('Call Assistant'), findsOneWidget);
      expect(find.text('Private · Local'), findsNothing);

      await tester.tap(find.text('Call Assistant'));
      await tester.pumpAndSettle();
      expect(find.text('Voice Call · Assistant'), findsOneWidget);
      expect(tester.takeException(), isNull);
    },
  );

  testWidgets('Command Center searches all IntoChat apps and AI Settings', (
    tester,
  ) async {
    tester.view.physicalSize = const Size(640, 480);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    await tester.pumpWidget(
      IcRootApp(
        home: StandaloneConsoleScreen(onSubmit: (_) {}, onDismiss: () {}),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Settings · AI & Providers'), findsOneWidget);
    await tester.enterText(find.byType(EditableText), 'data');
    await tester.pumpAndSettle();
    expect(find.text('Data Studio'), findsOneWidget);
    await tester.enterText(find.byType(EditableText), 'notes');
    await tester.pumpAndSettle();
    expect(find.text('Notes'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
