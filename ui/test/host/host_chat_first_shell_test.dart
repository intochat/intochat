import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intochat_os_flutter_shell/desktop/launcher/command_palette.dart';
import 'package:intochat_os_flutter_shell/host/companion/host_tray_and_orb_controller.dart';
import 'package:intochat_os_flutter_shell/host/host_chat_first_shell.dart';
import 'package:intochat_os_flutter_shell/host/windowing/host_window_manager.dart';
import 'package:intochat_os_flutter_shell/intochat_os_flutter.dart';
import 'package:intochat_os_flutter_shell/intochat_os_ui.dart';
import 'package:intochat_os_flutter_shell/src/widgets/ino/ino_orb_v2.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_sidebar.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_client.dart';
import 'package:intochat_os_flutter_shell/workspace/chat/chat_workspace_controller.dart';
import 'package:intochat_os_flutter_shell/workspace/shell_activation_router.dart';

class _FakeHostWindowBackend implements HostWindowBackend {
  final List<({String appId, String title, String viewportUri})> opened = [];
  final List<String> focused = [];
  final List<String> closed = [];

  @override
  Future<bool> openNativeWindow({
    required String appId,
    required String title,
    required String viewportUri,
  }) async {
    opened.add((appId: appId, title: title, viewportUri: viewportUri));
    return true;
  }

  @override
  Future<bool> focusNativeWindow(String appId) async {
    focused.add(appId);
    return true;
  }

  @override
  Future<void> closeNativeWindow(String appId) async {
    closed.add(appId);
  }
}

class _FakeChatClient extends Fake implements ChatWorkspaceClient {
  _FakeChatClient(this.shelf);

  final ChatShelfDto shelf;
  int createSessionCalls = 0;

  @override
  Future<ChatShelfDto> getShelf({bool includeArchived = false}) async => shelf;

  @override
  Stream<Map<String, dynamic>> watchShelfChanges() => const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchConversationChanged(String threadId) =>
      const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchTyping(String threadId) =>
      const Stream.empty();

  @override
  Stream<Map<String, dynamic>> watchTextDelta(String threadId) =>
      const Stream.empty();

  Stream<Map<String, dynamic>> watchRunState(String threadId) =>
      const Stream.empty();

  @override
  Future<void> markRead(String threadId, int revision) async {}

  @override
  Future<void> heartbeatPresence(String threadId) async {}

  @override
  Future<ChatThreadPageDto> getThread(
    String threadId, {
    int sinceRevision = 0,
  }) async => ChatThreadPageDto(
    thread: ChatShelfThreadDto(
      threadId: threadId,
      title: 'Chat',
      kind: ChatThreadKind.ino,
    ),
    entries: const [],
    revision: 1,
  );

  @override
  Future<ChatShelfThreadDto> createInoSession({
    String? title,
    String? model,
  }) async {
    createSessionCalls++;
    return ChatShelfThreadDto(
      threadId: 'session-$createSessionCalls',
      title: title ?? 'New Session',
      kind: ChatThreadKind.ino,
    );
  }
}

void main() {
  group('IntoChatOSHostEnv.resolveShellMode', () {
    test('defaults to hostOs on desktop when no sovereign flag is set', () {
      IntoChatOSHostEnv.setCliArguments(const []);
      expect(
        IntoChatOSHostEnv.resolveShellMode(
          isWebOverride: false,
          fromDefine: '',
          processEnvironment: const {},
        ),
        ShellMode.hostOs,
      );
    });

    test('resolves sovereignBareMetal on web, DRM, or explicit flag', () {
      expect(
        IntoChatOSHostEnv.resolveShellMode(
          isWebOverride: true,
          fromDefine: '',
          processEnvironment: const {},
        ),
        ShellMode.sovereignBareMetal,
      );
      expect(
        IntoChatOSHostEnv.resolveShellMode(
          isWebOverride: false,
          fromDefine: '',
          processEnvironment: const {'INTOCHAT_SOVEREIGN_DRM': '1'},
        ),
        ShellMode.sovereignBareMetal,
      );
      expect(
        IntoChatOSHostEnv.resolveShellMode(
          isWebOverride: false,
          fromDefine: '',
          processEnvironment: const {'INTOCHATOS_SHELL': 'sovereign'},
        ),
        ShellMode.sovereignBareMetal,
      );
      IntoChatOSHostEnv.setCliArguments(const ['--shell-mode=sovereign']);
      expect(
        IntoChatOSHostEnv.resolveShellMode(
          isWebOverride: false,
          fromDefine: '',
          processEnvironment: const {},
        ),
        ShellMode.sovereignBareMetal,
      );
      IntoChatOSHostEnv.setCliArguments(const []);
    });
  });

  group('HostWindowManager', () {
    test(
      'spawns native windows for figcraft and splits screen.dynamic/*',
      () async {
        final backend = _FakeHostWindowBackend();
        final manager = HostWindowManager(backend: backend, brainId: 'local');

        await manager.openOrFocusApp(appId: 'figcraft');
        expect(backend.opened.length, 1);
        expect(backend.opened.single.appId, 'figcraft');
        expect(backend.opened.single.title, 'FigCraft');

        await manager.openOrFocusApp(
          appId: 'screen.dynamic/calc',
          preferSplitPane: true,
        );
        expect(manager.hasSplitPane, isTrue);
        expect(manager.splitPaneWindow?.appId, 'screen.dynamic/calc');
        expect(backend.opened.length, 1);

        await manager.popOutSplitPane();
        expect(manager.hasSplitPane, isFalse);
        expect(backend.opened.length, 2);
        expect(backend.opened.last.appId, 'screen.dynamic/calc');
      },
    );

    test('syncFromProjection skips old windows on default startup and spawns newly opened windows', () async {
      final backend = _FakeHostWindowBackend();
      final manager = HostWindowManager(backend: backend, brainId: 'local');
      expect(manager.restorePreviousWindowsOnStartup, isFalse);

      // Initial startup projection with previously persisted windows:
      // must NOT spawn native OS windows by default (Chat-only startup).
      await manager.syncFromProjection(
        const DesktopShellProjection(
          windows: [
            DesktopWindowProjection(
              id: 'w-chat',
              appId: 'ino',
              title: 'Ino',
              viewportUri: 'local/apps/ino',
              activeTabId: 'w-chat',
            ),
            DesktopWindowProjection(
              id: 'w-old-files',
              appId: 'files',
              title: 'Files',
              viewportUri: 'local/apps/files',
              activeTabId: 'w-old-files',
            ),
          ],
        ),
      );
      expect(backend.opened, isEmpty);

      // Subsequent projection adding a newly opened window spawns it.
      await manager.syncFromProjection(
        const DesktopShellProjection(
          windows: [
            DesktopWindowProjection(
              id: 'w-chat',
              appId: 'ino',
              title: 'Ino',
              viewportUri: 'local/apps/ino',
              activeTabId: 'w-chat',
            ),
            DesktopWindowProjection(
              id: 'w-old-files',
              appId: 'files',
              title: 'Files',
              viewportUri: 'local/apps/files',
              activeTabId: 'w-old-files',
            ),
            DesktopWindowProjection(
              id: 'w-fig',
              appId: 'figcraft',
              title: 'FigCraft',
              viewportUri: 'local/apps/figcraft',
              activeTabId: 'w-fig',
            ),
          ],
        ),
      );

      expect(backend.opened.length, 1);
      expect(backend.opened.single.appId, 'figcraft');
    });

    test('syncFromProjection restores previous windows when restorePreviousWindowsOnStartup is true', () async {
      final backend = _FakeHostWindowBackend();
      final manager = HostWindowManager(
        backend: backend,
        brainId: 'local',
        restorePreviousWindowsOnStartup: true,
      );

      await manager.syncFromProjection(
        const DesktopShellProjection(
          windows: [
            DesktopWindowProjection(
              id: 'w-chat',
              appId: 'ino',
              title: 'Ino',
              viewportUri: 'local/apps/ino',
              activeTabId: 'w-chat',
            ),
            DesktopWindowProjection(
              id: 'w-fig',
              appId: 'figcraft',
              title: 'FigCraft',
              viewportUri: 'local/apps/figcraft',
              activeTabId: 'w-fig',
            ),
          ],
        ),
      );

      expect(backend.opened.length, 1);
      expect(backend.opened.single.appId, 'figcraft');
    });
  });

  group('HostChatFirstShell & shortcuts', () {
    testWidgets('mounts ChatWorkspaceWindow directly and handles shortcuts', (
      tester,
    ) async {
      final backend = _FakeHostWindowBackend();
      final windowManager = HostWindowManager(backend: backend);
      final session = BrainSessionController(brainId: 'local');
      final router = ShellActivationRouter(
        readState: () =>
            const ShellRoutingState(currentBrain: 'local', isDesktopRoot: true),
        sendAct: (_, _) async => null,
      );
      var paletteToggles = 0;
      var newSessionCalls = 0;
      final chatController = ChatWorkspaceController(
        client: _FakeChatClient(const ChatShelfDto()),
      );

      await tester.pumpWidget(
        MaterialApp(
          home: UiSeedThemeScope(
            seeds: UiThemeSeeds.warmPaper,
            child: BrainSessionScope(
              controller: session,
              child: Scaffold(
                body: HostChatFirstShell(
                  activationRouter: router,
                  onTogglePalette: () => paletteToggles++,
                  windowManager: windowManager,
                  chatController: chatController,
                  onNewChatSession: () => newSessionCalls++,
                ),
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(
        find.byKey(const ValueKey('host-chat-first-shell')),
        findsOneWidget,
      );
      expect(find.byKey(const ValueKey('host-primary-chat')), findsOneWidget);

      // Ctrl+N -> new session
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.keyN);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.keyN);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(newSessionCalls, 1);

      // Ctrl+K -> Console
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.keyK);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.keyK);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(paletteToggles, 1);

      // Ctrl+, -> Settings native window
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.comma);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.comma);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(backend.opened.any((w) => w.appId == 'settings'), isTrue);

      // Ctrl+Shift+N -> New native Chat window
      await tester.sendKeyDownEvent(LogicalKeyboardKey.controlLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyDownEvent(LogicalKeyboardKey.keyN);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.keyN);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.shiftLeft);
      await tester.sendKeyUpEvent(LogicalKeyboardKey.controlLeft);
      await tester.pump();
      expect(backend.opened.any((w) => w.appId == 'chat'), isTrue);

      chatController.dispose();
      session.dispose();
    });
  });

  group('ChatSidebar newest-to-oldest sorting', () {
    testWidgets('orders today sessions newest-to-oldest under New Session', (
      tester,
    ) async {
      final older = ChatShelfThreadDto(
        threadId: 't-old',
        title: 'Older Session',
        kind: ChatThreadKind.ino,
        updatedAt: DateTime.utc(2026, 12, 18, 10, 0),
      );
      final newer = ChatShelfThreadDto(
        threadId: 't-new',
        title: 'Newest Session',
        kind: ChatThreadKind.ino,
        updatedAt: DateTime.utc(2026, 12, 18, 16, 30),
      );
      final ctrl = ChatWorkspaceController(
        client: _FakeChatClient(ChatShelfDto(threads: [older, newer])),
      );
      await ctrl.initialize();

      await tester.pumpWidget(
        MaterialApp(
          home: UiSeedThemeScope(
            seeds: UiThemeSeeds.warmPaper,
            child: Scaffold(
              body: ChatSidebar(
                controller: ctrl,
                onHideSidebar: () {},
                onAddFriend: () {},
                onCreateRoom: () {},
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      final newSessionPos = tester.getTopLeft(
        find.byKey(const ValueKey('sidebar-new-session-btn')),
      );
      final newerPos = tester.getTopLeft(find.text('Newest Session'));
      final olderPos = tester.getTopLeft(find.text('Older Session'));

      expect(newSessionPos.dy, lessThan(newerPos.dy));
      expect(newerPos.dy, lessThan(olderPos.dy));
      ctrl.dispose();
    });
  });

  group('CommandPalette Console & InoCompanionOrbApp', () {
    testWidgets('hides neuron:// URIs and pins Hero tools with plain names', (
      tester,
    ) async {
      await tester.pumpWidget(
        MaterialApp(
          home: UiSeedThemeScope(
            seeds: UiThemeSeeds.warmPaper,
            child: Scaffold(
              body: CommandPalette(
                onClose: () {},
                apps: const [
                  SmartAppTileSpec(
                    id: 'marketplace',
                    name: 'Marketplace',
                    category: 'Store',
                    neuronUri: 'neuron://local/apps/marketplace',
                    icon: LucideIcons.store,
                    color: Color(0xFF0066CC),
                  ),
                  SmartAppTileSpec(
                    id: 'vault',
                    name: 'Vault',
                    category: 'Security',
                    neuronUri: 'neuron://local/apps/vault',
                    icon: LucideIcons.lock,
                    color: Color(0xFF0066CC),
                  ),
                  SmartAppTileSpec(
                    id: 'creator',
                    name: 'Creator',
                    category: 'Studio',
                    neuronUri: 'neuron://local/apps/creator',
                    icon: LucideIcons.sparkles,
                    color: Color(0xFF0066CC),
                  ),
                ],
              ),
            ),
          ),
        ),
      );
      await tester.pump();

      expect(find.textContaining('neuron://'), findsNothing);
      expect(find.text('Knowledge Packs'), findsOneWidget);
      expect(find.text('Secret Vault'), findsOneWidget);
      expect(find.text('Skill Builder'), findsOneWidget);
    });

    testWidgets('InoCompanionOrbApp renders 88x88 circular orb', (
      tester,
    ) async {
      var tapped = false;
      await tester.pumpWidget(
        InoCompanionOrbApp(
          state: InoPersonaState.idle,
          onTap: () => tapped = true,
        ),
      );
      await tester.pump();

      final orb = find.byKey(const ValueKey('ino-companion-orb-button'));
      expect(orb, findsOneWidget);
      expect(tester.getSize(orb), const Size(88, 88));
      await tester.tap(orb);
      expect(tapped, isTrue);
    });
  });
}
